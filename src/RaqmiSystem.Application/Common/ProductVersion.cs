using System.Reflection;

namespace RaqmiSystem.Application.Common;

/// <summary>
/// La version du produit, lue a l'execution dans les attributs d'assembly.
///
/// La seule source est <c>Directory.Build.props</c> (VersionPrefix / VersionSuffix) : le SDK en
/// tire <see cref="AssemblyInformationalVersionAttribute"/>, de la forme
/// <c>1.0.0-alpha+3f2c9e1…</c> — la version, puis le SHA du commit en metadonnee de build quand il
/// est connu. Rien n'est ecrit en dur dans le code : l'API (<c>/health</c>) et le client WPF
/// affichent ce que la compilation a grave, et deux binaires de versions differentes le disent.
///
/// Procedure de montee de version : <c>docs/versionnage.md</c>.
/// </summary>
public sealed record ProductVersion(string Version, string? Commit)
{
    /// <summary>Longueur du SHA affiche : assez pour le retrouver dans l'historique git.</summary>
    public const int ShortCommitLength = 12;

    /// <summary>Libelle rendu quand aucune version n'a pu etre lue.</summary>
    public const string UnknownVersion = "inconnue";

    /// <summary>Version de l'assembly applicative, donc du produit tel qu'il a ete compile.</summary>
    public static ProductVersion Current { get; } = Of(typeof(ProductVersion).Assembly);

    /// <summary>SHA court du commit, ou <c>null</c> quand la compilation ne l'a pas connu.</summary>
    public string? ShortCommit =>
        Commit is { Length: > ShortCommitLength } commit ? commit[..ShortCommitLength] : Commit;

    /// <summary>Forme affichee a l'ecran : <c>1.0.0-alpha (3f2c9e1a4b5c)</c>.</summary>
    public string Display => ShortCommit is null ? Version : $"{Version} ({ShortCommit})";

    /// <summary>Version gravee dans une assembly donnee.</summary>
    public static ProductVersion Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        return Parse(informational, assembly.GetName().Version?.ToString());
    }

    /// <summary>
    /// Decoupe une version informationnelle <c>version+metadonnees</c>. La metadonnee de build est
    /// le SHA du commit (SourceRevisionId) ; elle est absente d'une compilation hors depot git.
    /// </summary>
    public static ProductVersion Parse(string? informationalVersion, string? fallbackVersion = null)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return new ProductVersion(
                string.IsNullOrWhiteSpace(fallbackVersion) ? UnknownVersion : fallbackVersion.Trim(),
                null);
        }

        var value = informationalVersion.Trim();
        var plus = value.IndexOf('+', StringComparison.Ordinal);

        if (plus < 0)
        {
            return new ProductVersion(value, null);
        }

        var version = value[..plus];
        var metadata = value[(plus + 1)..];

        return new ProductVersion(
            version.Length == 0 ? UnknownVersion : version,
            metadata.Length == 0 ? null : metadata);
    }

    /// <summary>
    /// Deux versions sont-elles celles d'un meme livrable ? La comparaison porte sur la version
    /// seule (sans le SHA) et ignore la casse : un poste et un serveur compiles du meme numero
    /// de version sont reputes compatibles, un numero different merite un avertissement.
    /// Une version inconnue d'un cote ne declenche pas d'alerte : on ne peut rien en conclure.
    /// </summary>
    public static bool IsSameRelease(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return true;
        }

        var leftVersion = Parse(left).Version;
        var rightVersion = Parse(right).Version;

        if (leftVersion == UnknownVersion || rightVersion == UnknownVersion)
        {
            return true;
        }

        return string.Equals(leftVersion, rightVersion, StringComparison.OrdinalIgnoreCase);
    }
}
