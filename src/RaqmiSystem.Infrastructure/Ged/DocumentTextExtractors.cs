using System.Text;
using RaqmiSystem.Application.Ged;
using RaqmiSystem.Domain.Ged;
using UglyToad.PdfPig;

namespace RaqmiSystem.Infrastructure.Ged;

/// <summary>
/// Les fichiers texte : le contenu EST le texte.
///
/// Premier de la file parce qu'il est le moins cher et le plus sur. Il decode en UTF-8 en
/// remplacant ce qu'il ne comprend pas, plutot que de lever : un fichier en encodage local
/// (windows-1256 pour l'arabe, latin-1 pour le francais) rendra du texte imparfait mais cherchable,
/// ce qui vaut mieux qu'un echec sec.
/// </summary>
public sealed class PlainTextExtractor : IDocumentTextExtractor
{
    public int Order => 10;

    public bool CanHandle(string contentType) =>
        contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase)
        || string.Equals(contentType, FileSignatures.Rtf, StringComparison.OrdinalIgnoreCase);

    public Task<ExtractedText> ExtractAsync(byte[] content, string contentType, CancellationToken ct)
    {
        try
        {
            var text = new UTF8Encoding(false, false).GetString(content);

            return Task.FromResult(string.IsNullOrWhiteSpace(text)
                ? new ExtractedText(TextExtractionOutcome.NoTextFound, null, "texte brut")
                : new ExtractedText(TextExtractionOutcome.Extracted, Normalise(text), "texte brut"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Task.FromResult(new ExtractedText(
                TextExtractionOutcome.Failed, null, "texte brut : " + exception.GetType().Name));
        }
    }

    /// <summary>
    /// Espaces et sauts de ligne ramenes a une forme unique. Sans cela, chercher « contrat de
    /// maintenance » ne trouverait pas un document ou ces mots sont separes par un saut de ligne -
    /// ce qui arrive a chaque retour a la ligne d'un PDF.
    /// </summary>
    internal static string Normalise(string text)
    {
        var builder = new StringBuilder(text.Length);
        var previousWasSpace = false;

        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!previousWasSpace)
                {
                    builder.Append(' ');
                    previousWasSpace = true;
                }

                continue;
            }

            builder.Append(character);
            previousWasSpace = false;
        }

        return builder.ToString().Trim();
    }
}

/// <summary>
/// La couche texte d'un PDF, lue par PdfPig.
///
/// CE MOTEUR NE FAIT PAS D'OCR, et la distinction est tout l'interet de son issue. Un PDF produit
/// par un traitement de texte ou une imprimante virtuelle porte son texte ; un PDF fait de pages
/// SCANNEES n'est qu'une suite d'images et n'en porte aucun. Le premier se lit ici, gratuitement et
/// exactement. Le second rend <see cref="TextExtractionOutcome.NoTextFound"/> avec une methode qui
/// dit pourquoi - et non un echec, qui laisserait croire a un fichier abime.
///
/// Rasteriser les pages d'un PDF pour les passer a l'OCR demanderait un second moteur natif ; ce
/// n'est pas livre, et c'est ecrit dans la fiche du module.
/// </summary>
public sealed class PdfTextLayerExtractor : IDocumentTextExtractor
{
    public int Order => 20;

    public bool CanHandle(string contentType) =>
        string.Equals(contentType, FileSignatures.Pdf, StringComparison.OrdinalIgnoreCase);

    public Task<ExtractedText> ExtractAsync(byte[] content, string contentType, CancellationToken ct)
    {
        try
        {
            using var document = PdfDocument.Open(content);
            var builder = new StringBuilder();
            var pages = 0;

            foreach (var page in document.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                pages++;

                var text = page.Text;

                if (!string.IsNullOrWhiteSpace(text))
                {
                    builder.Append(text).Append(' ');
                }

                // Plafond de lecture : un PDF de mille pages produirait plusieurs megaoctets de
                // texte pour un gain de recherche nul. L'objet, les parties et les dates d'un
                // contrat sont dans les premieres pages.
                if (builder.Length > 1_000_000)
                {
                    break;
                }
            }

            var extracted = PlainTextExtractor.Normalise(builder.ToString());

            if (extracted.Length > 0)
            {
                return Task.FromResult(new ExtractedText(
                    TextExtractionOutcome.Extracted, extracted, $"couche texte PDF ({pages} page(s))"));
            }

            return Task.FromResult(new ExtractedText(
                TextExtractionOutcome.NoTextFound,
                null,
                $"PDF de {pages} page(s) sans couche texte : pages scannées, OCR de PDF non livré"));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Un PDF chiffre ou tronque ne doit PAS empecher de servir le fichier : la piece reste
            // telechargeable, elle n'est simplement pas cherchable par son contenu.
            return Task.FromResult(new ExtractedText(
                TextExtractionOutcome.Failed, null, "PDF illisible : " + exception.GetType().Name));
        }
    }
}
