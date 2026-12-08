namespace RaqmiSystem.Application.Ged;

/// <summary>
/// Reconnait un fichier a ses PREMIERS OCTETS, jamais a son extension.
///
/// POURQUOI. L'exploitant a choisi d'accepter tous les formats. C'est son arbitrage, et il est
/// tenu : rien n'est refuse au depot. Mais l'extension est choisie par celui qui depose, donc un
/// <c>contrat.pdf</c> peut etre n'importe quoi - y compris un programme. Le produit enregistre
/// donc CE QUE LE FICHIER EST a cote de CE QU'IL PRETEND ETRE, et l'ecran montre la divergence.
///
/// Cette table ne sert pas a bloquer. Elle sert a deux choses :
///   1. decider si le poste a le droit d'OUVRIR le fichier (PDF et images seulement) plutot que de
///      seulement l'enregistrer - sans quoi la GED deviendrait un moyen de faire circuler un
///      executable entre postes ;
///   2. choisir le moteur d'extraction de texte.
///
/// Elle est volontairement courte : reconnaitre mal vaut mieux que pretendre reconnaitre tout.
/// Un format absent d'ici rend <c>null</c>, ce qui veut dire « je ne sais pas », pas « c'est sain ».
/// </summary>
public static class FileSignatures
{
    public const string Pdf = "application/pdf";

    public const string Jpeg = "image/jpeg";

    public const string Png = "image/png";

    public const string Gif = "image/gif";

    public const string Tiff = "image/tiff";

    public const string Bmp = "image/bmp";

    public const string Webp = "image/webp";

    public const string Zip = "application/zip";

    public const string PlainText = "text/plain";

    public const string Rtf = "application/rtf";

    public const string Executable = "application/vnd.microsoft.portable-executable";

    public const string Elf = "application/x-executable";

    /// <summary>
    /// Ce que le poste a le droit d'ouvrir et d'imprimer. TOUT LE RESTE est « Enregistrer sous »
    /// uniquement : le client remet le fichier au shell Windows (verbes <c>open</c> / <c>print</c>),
    /// et le shell EXECUTE ce qu'on lui donne quand c'est un programme.
    ///
    /// Les fichiers bureautiques n'y sont pas : une macro s'execute a l'ouverture, et le produit
    /// n'a aucun antivirus pour en juger. Ils se telechargent, l'utilisateur les ouvre lui-meme,
    /// avec les protections de son poste.
    /// </summary>
    private static readonly HashSet<string> Openable =
        new(StringComparer.OrdinalIgnoreCase) { Pdf, Jpeg, Png, Gif, Tiff, Bmp, Webp };

    /// <summary>Le type reel, ou null quand la signature n'est pas reconnue.</summary>
    public static string? Detect(ReadOnlySpan<byte> content)
    {
        if (content.Length < 4)
        {
            return null;
        }

        if (StartsWith(content, "%PDF-"u8))
        {
            return Pdf;
        }

        if (content is [0xFF, 0xD8, 0xFF, ..])
        {
            return Jpeg;
        }

        if (StartsWith(content, [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return Png;
        }

        if (StartsWith(content, "GIF87a"u8) || StartsWith(content, "GIF89a"u8))
        {
            return Gif;
        }

        // TIFF : petit-boutiste (II*\0) ou grand-boutiste (MM\0*).
        if (StartsWith(content, [0x49, 0x49, 0x2A, 0x00]) || StartsWith(content, [0x4D, 0x4D, 0x00, 0x2A]))
        {
            return Tiff;
        }

        if (StartsWith(content, "BM"u8))
        {
            return Bmp;
        }

        // WebP : « RIFF » … « WEBP », le type vivant aux octets 8 a 11.
        if (StartsWith(content, "RIFF"u8) && content.Length >= 12 && content[8..12].SequenceEqual("WEBP"u8))
        {
            return Webp;
        }

        // « MZ » : executable Windows. Reconnu EXPRESSEMENT, pour que l'ecran puisse le dire.
        if (StartsWith(content, "MZ"u8))
        {
            return Executable;
        }

        if (StartsWith(content, [0x7F, (byte)'E', (byte)'L', (byte)'F']))
        {
            return Elf;
        }

        // « PK\3\4 » : archive ZIP. Les formats bureautiques modernes (docx, xlsx, odt) en sont,
        // et les distinguer demanderait d'ouvrir l'archive - ce qui, sur un fichier hostile,
        // reviendrait a le traiter pour savoir s'il faut le traiter.
        if (StartsWith(content, [0x50, 0x4B, 0x03, 0x04]))
        {
            return Zip;
        }

        if (StartsWith(content, "{\\rtf"u8))
        {
            return Rtf;
        }

        return LooksLikeText(content) ? PlainText : null;
    }

    /// <summary>
    /// Le poste peut-il ouvrir ce type, ou seulement l'enregistrer ? Un type INCONNU n'est jamais
    /// ouvrable : ne pas savoir ce qu'est un fichier n'est pas une raison de le lancer.
    /// </summary>
    public static bool IsSafeToOpen(string? contentType) =>
        contentType is not null && Openable.Contains(contentType);

    /// <summary>Le type a servir en HTTP. Inconnu devient le type generique, jamais celui declare.</summary>
    public static string ServeAs(string? detected) => detected ?? "application/octet-stream";

    private static bool StartsWith(ReadOnlySpan<byte> content, ReadOnlySpan<byte> prefix) =>
        content.Length >= prefix.Length && content[..prefix.Length].SequenceEqual(prefix);

    /// <summary>
    /// Du texte : pas d'octet nul et rien d'ingerable sur le debut. Le nul est le marqueur le plus
    /// fiable d'un binaire, parce qu'aucun encodage texte courant n'en produit.
    /// </summary>
    private static bool LooksLikeText(ReadOnlySpan<byte> content)
    {
        var window = content[..Math.Min(content.Length, 512)];

        foreach (var octet in window)
        {
            if (octet == 0)
            {
                return false;
            }

            // Caracteres de controle, hors tabulation, saut de ligne, retour chariot et saut de page.
            if (octet < 0x09 || (octet > 0x0D && octet < 0x20 && octet != 0x1B))
            {
                return false;
            }
        }

        return true;
    }
}
