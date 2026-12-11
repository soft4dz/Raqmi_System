using System.Globalization;
using System.Text;

namespace RaqmiSystem.Tests;

/// <summary>
/// Fabrique un PDF d'une page portant un texte donne, avec une COUCHE TEXTE lisible.
///
/// POURQUOI A LA MAIN plutot qu'avec QuestPDF, qui est deja dans le depot : le rendu de QuestPDF
/// demande de declarer sa licence, embarque Skia, et produit des octets qui changent d'une version
/// a l'autre. Ici, le test a besoin d'UNE chose - un PDF dont on sait exactement quel mot il
/// contient - et de rien d'autre. Trente lignes deterministes valent mieux qu'un moteur de rendu.
///
/// La table de references croisees est calculee, pas ecrite a la main : un decalage faux donnerait
/// un PDF que certains lecteurs rattrapent et d'autres non, et le test deviendrait une loterie.
/// </summary>
internal static class MinimalPdf
{
    public static byte[] WithText(string text)
    {
        // Les parentheses et l'antislash delimitent les chaines PDF : sans echappement, un titre
        // qui en contient produirait un fichier invalide.
        var escaped = text
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

        var stream = $"BT /F1 14 Tf 40 120 Td ({escaped}) Tj ET";

        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 200] /Contents 4 0 R "
                + "/Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };

        var builder = new StringBuilder();
        builder.Append("%PDF-1.4\n");

        var offsets = new int[objects.Length];

        for (var index = 0; index < objects.Length; index++)
        {
            // Le decalage se mesure en OCTETS, et tout ce fichier est en ASCII : la longueur de la
            // chaine vaut donc le nombre d'octets. Le texte de l'utilisateur, lui, passe par
            // Latin-1 plus bas, pour la meme raison.
            offsets[index] = builder.Length;
            builder.Append(CultureInfo.InvariantCulture, $"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        var xref = builder.Length;

        builder.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n");
        builder.Append("0000000000 65535 f \n");

        foreach (var offset in offsets)
        {
            builder.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        builder.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");

        // Latin-1 : un octet par caractere, donc les decalages calches ci-dessus restent justes.
        // Un encodage UTF-8 decalerait la table des le premier accent du texte.
        return Encoding.Latin1.GetBytes(builder.ToString());
    }

    /// <summary>Une image PNG minuscule et valide : de quoi tester le chemin OCR sans OCR.</summary>
    public static byte[] TinyPng() =>
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00,
        0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];

    /// <summary>
    /// Les deux premiers octets d'un executable Windows, suivis de remplissage. Sert a verifier
    /// qu'un fichier depose sous le nom « contrat.pdf » est reconnu pour ce qu'il EST.
    /// </summary>
    public static byte[] FakeExecutable()
    {
        var bytes = new byte[256];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';

        for (var index = 2; index < bytes.Length; index++)
        {
            bytes[index] = (byte)(index % 251);
        }

        return bytes;
    }
}
