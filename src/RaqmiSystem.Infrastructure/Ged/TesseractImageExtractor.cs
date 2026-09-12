using Microsoft.Extensions.Logging;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Domain.Ged;
using Tesseract;

namespace RaqmiSystem.Infrastructure.Ged;

/// <summary>
/// OCR des images deposees : photo d'un contrat, page scannee, capture d'un courriel.
///
/// LE SEUL MOTEUR DU PRODUIT QUI DEPENDE DE BINAIRES NATIFS, et il est ecrit pour qu'on puisse
/// l'installer a moitie sans rien casser. Trois choses peuvent manquer sur un poste donne :
///
///   1. les bibliotheques natives (leptonica, tesseract) - absentes de l'image Docker Linux tant
///      qu'on n'a pas fait un <c>apt-get install</c> ;
///   2. les fichiers de langue <c>.traineddata</c>, qui ne voyagent pas dans le paquet NuGet ;
///   3. la memoire : l'OCR d'une photo de 50 Mo est couteux.
///
/// Dans les trois cas le moteur rend <see cref="TextExtractionOutcome.Unsupported"/> ou
/// <see cref="TextExtractionOutcome.Failed"/> AVEC un message qui dit quoi installer - il ne leve
/// jamais. Une GED dont le depot echoue parce que l'OCR n'est pas installe serait inutilisable
/// pour la seule chose qui compte : garder le fichier.
///
/// LE MOTEUR EST CONSTRUIT UNE FOIS ET REUTILISE. <c>TesseractEngine</c> charge les donnees de
/// langue a la construction - plusieurs dizaines de megaoctets - et le reconstruire a chaque page
/// rendrait l'OCR plus lent que la lecture. Il n'est PAS sur pour les acces concurrents : un verrou
/// serialise les analyses, ce qui est le bon compromis pour un hotel ou deux OCR simultanes sont
/// deja un cas rare.
/// </summary>
public sealed class TesseractImageExtractor : IDocumentTextExtractor, IDisposable
{
    /// <summary>
    /// Francais ET arabe : les deux langues des pieces qu'un hotel algerien recoit. L'ordre compte
    /// peu, Tesseract essaie les deux sur chaque zone.
    /// </summary>
    public const string Languages = "fra+ara";

    private readonly ILogger<TesseractImageExtractor> logger;

    private readonly string tessdataPath;

    private readonly Lock gate = new();

    private TesseractEngine? engine;

    private bool engineAttempted;

    private string? unavailableReason;

    private bool disposed;

    public TesseractImageExtractor(ILogger<TesseractImageExtractor> logger, string? tessdataPath = null)
    {
        this.logger = logger;

        // A cote du binaire par defaut : c'est ou un deploiement sur site posera le dossier, et
        // c'est le seul chemin qui vaille aussi bien sous Windows que dans l'image Docker.
        this.tessdataPath = tessdataPath
            ?? Path.Combine(AppContext.BaseDirectory, "tessdata");
    }

    /// <summary>Apres la couche texte PDF : l'OCR est le dernier recours, pas le premier.</summary>
    public int Order => 90;

    public bool CanHandle(string contentType) => contentType.ToLowerInvariant() switch
    {
        FileSignatures.Jpeg or FileSignatures.Png or FileSignatures.Tiff
            or FileSignatures.Bmp or FileSignatures.Webp => true,
        _ => false
    };

    public Task<ExtractedText> ExtractAsync(byte[] content, string contentType, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        lock (gate)
        {
            var current = ResolveEngine();

            if (current is null)
            {
                return Task.FromResult(new ExtractedText(
                    TextExtractionOutcome.Unsupported, null, "OCR indisponible : " + unavailableReason));
            }

            try
            {
                using var image = Pix.LoadFromMemory(content);
                using var page = current.Process(image);

                var text = PlainTextExtractor.Normalise(page.GetText() ?? string.Empty);
                var confidence = page.GetMeanConfidence();

                if (text.Length == 0)
                {
                    return Task.FromResult(new ExtractedText(
                        TextExtractionOutcome.NoTextFound,
                        null,
                        $"OCR {Languages} : aucun texte reconnu"));
                }

                // LA CONFIANCE EST DITE, PAS FILTREE. Un seuil qui jetterait silencieusement un
                // resultat mediocre ferait disparaitre de la recherche une piece que l'operateur
                // sait avoir deposee, sans qu'il comprenne pourquoi. L'arabe manuscrit descend
                // souvent tres bas : c'est a l'humain de juger.
                return Task.FromResult(new ExtractedText(
                    TextExtractionOutcome.Extracted,
                    text,
                    $"OCR {Languages} ({confidence:P0} de confiance)"));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "OCR en echec sur une image de {Size} octets.", content.Length);

                return Task.FromResult(new ExtractedText(
                    TextExtractionOutcome.Failed, null, "OCR en échec : " + exception.GetType().Name));
            }
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        engine?.Dispose();
        engine = null;
    }

    /// <summary>
    /// Construit le moteur au premier besoin, UNE SEULE FOIS - y compris quand ca echoue. Reessayer
    /// a chaque document ferait payer le chargement des donnees de langue a chaque depot sur une
    /// installation ou l'OCR n'est pas installe, c'est-a-dire precisement la ou ca coute le plus.
    /// </summary>
    private TesseractEngine? ResolveEngine()
    {
        if (engineAttempted)
        {
            return engine;
        }

        engineAttempted = true;

        if (!Directory.Exists(tessdataPath))
        {
            unavailableReason =
                $"dossier de langues absent ({tessdataPath}). Déposez-y fra.traineddata et ara.traineddata.";
            logger.LogInformation("OCR désactivé : {Reason}", unavailableReason);

            return null;
        }

        var missing = new[] { "fra", "ara" }
            .Where(language => !File.Exists(Path.Combine(tessdataPath, language + ".traineddata")))
            .ToList();

        if (missing.Count > 0)
        {
            unavailableReason =
                $"fichier(s) de langue manquant(s) : {string.Join(", ", missing.Select(l => l + ".traineddata"))}.";
            logger.LogInformation("OCR désactivé : {Reason}", unavailableReason);

            return null;
        }

        try
        {
            engine = new TesseractEngine(tessdataPath, Languages, EngineMode.Default);

            logger.LogInformation("OCR actif ({Languages}), données de langue : {Path}.", Languages, tessdataPath);

            return engine;
        }
        catch (Exception exception)
        {
            // Typiquement DllNotFoundException (natifs absents de l'image Linux) ou
            // TypeInitializationException. On le dit une fois, et le module continue sans OCR.
            unavailableReason = exception.GetType().Name + " au chargement du moteur : " + exception.Message;
            logger.LogWarning(exception, "OCR indisponible : le moteur Tesseract n'a pas pu être chargé.");

            return null;
        }
    }
}
