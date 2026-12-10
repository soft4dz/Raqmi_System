using System.Text.RegularExpressions;

namespace RaqmiSystem.Tests;

/// <summary>
/// La bascule clair / sombre du client WPF repeint TOUT, a chaud.
///
/// POURQUOI CE TEST EXISTE. ThemeManager change d'apparence en remplacant les brushes du
/// dictionnaire de ressources. Seules les references DYNAMIQUES voient ce remplacement : un
/// <c>{StaticResource}</c> garde l'objet capture au chargement, une affectation
/// <c>Foreground = (Brush)FindResource(...)</c> copie une valeur. Les 57 ecrans etant crees au
/// demarrage, une seule de ces formes suffit a laisser un morceau d'ecran en couleurs claires
/// sur un fond devenu sombre - c'etait le cas de tout le client avant la conversion
/// (1 026 references statiques, une soixantaine de valeurs copiees en code).
///
/// LA REGLE FIXEE. Pour chaque brush du theme :
///   - en XAML, <c>{DynamicResource}</c>, jamais <c>{StaticResource}</c> ;
///   - en code, <c>SetResourceReference(propriete, clef)</c>, jamais une valeur lue par
///     <c>FindResource</c> / <c>TryFindResource</c> puis affectee ;
///   - dans un modele de donnees, le NOM de la couleur, pose par <c>ThemeKey</c> - jamais une
///     propriete de couleur liee a un Brush porte par la ligne.
/// Le projet de tests ne reference pas le client WPF : la regle se verifie sur les sources.
/// </summary>
public sealed class ThemeDynamicReferenceGuardTests
{
    private static readonly string DesktopDirectory = LocateRepositoryPath("src/RaqmiSystem.Desktop");

    [Fact]
    public void Le_theme_declare_les_brushes_que_la_bascule_remplace()
    {
        var keys = ThemeBrushKeys();

        // Garde-fou du garde-fou : un theme deplace ou renomme rendrait les autres tests vides,
        // donc verts sans rien verifier.
        Assert.True(keys.Count >= 100, $"Seulement {keys.Count} brushes relevees dans RaqmiTheme.xaml.");
        Assert.Contains("SurfaceBrush", keys);
        Assert.Contains("TextPrimaryBrush", keys);
        Assert.Contains("PlanningBarForegroundBrush", keys);
    }

    [Fact]
    public void Aucun_xaml_ne_lit_une_couleur_du_theme_en_StaticResource()
    {
        var keys = ThemeBrushKeys();
        var reference = new Regex(@"\{StaticResource\s+([A-Za-z0-9_.]+)\s*\}", RegexOptions.CultureInvariant);
        var offenders = new List<string>();

        foreach (var file in SourceFiles("*.xaml"))
        {
            var lines = File.ReadAllLines(file);

            for (var index = 0; index < lines.Length; index++)
            {
                foreach (Match match in reference.Matches(lines[index]))
                {
                    if (keys.Contains(match.Groups[1].Value))
                    {
                        offenders.Add($"{Relative(file)}:{index + 1} {match.Value}");
                    }
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Couleur du theme lue en StaticResource (elle ne suivrait pas la bascule clair / sombre) ; "
            + "ecrire {DynamicResource ...} :" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Aucun_code_ne_copie_une_couleur_lue_dans_les_ressources()
    {
        // (Brush)FindResource(...), (SolidColorBrush)TryFindResource(...), TryFindResource(...) as Brush.
        // Une seule exception : la lecture d'une Color pour partir d'elle dans une animation
        // (MainWindow.FlashSessionStrip), relue a chaque appel - elle ne se garde pas.
        var copy = new Regex(
            @"\((?:System\.Windows\.Media\.)?(?:SolidColor)?Brush\)\s*(?:Try)?FindResource\(|(?:Try)?FindResource\([^;]*?\)\s+as\s+(?:System\.Windows\.Media\.)?(?:SolidColor)?Brush\b",
            RegexOptions.CultureInvariant);
        var offenders = new List<string>();

        foreach (var file in SourceFiles("*.cs"))
        {
            var lines = File.ReadAllLines(file);

            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];

                // Les commentaires citent la forme interdite pour l'expliquer.
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (copy.IsMatch(line) && !line.Contains(")).Color", StringComparison.Ordinal))
                {
                    offenders.Add($"{Relative(file)}:{index + 1} {line.Trim()}");
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Couleur du theme copiee en code (elle ne suivrait pas la bascule clair / sombre) ; "
            + "poser element.SetResourceReference(Propriete, clef) :" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void Aucune_couleur_n_est_liee_a_un_Brush_porte_par_les_donnees()
    {
        // Foreground="{Binding HealthBrush}" pose la valeur du chargement. Lier au Foreground d'un
        // ancetre (RelativeSource) reste permis : cet ancetre suit le theme, la liaison aussi.
        var attribute = new Regex(
            @"(?<=\s)(?:Foreground|Background|BorderBrush|Fill|Stroke)=""\{Binding(?![^""]*RelativeSource)[^""]*\}""",
            RegexOptions.CultureInvariant);
        var setter = new Regex(
            @"<Setter\s+Property=""(?:Foreground|Background|BorderBrush|Fill|Stroke)""\s+Value=""\{Binding(?![^""]*RelativeSource)[^""]*\}""",
            RegexOptions.CultureInvariant);
        var offenders = new List<string>();

        foreach (var file in SourceFiles("*.xaml"))
        {
            var lines = File.ReadAllLines(file);

            for (var index = 0; index < lines.Length; index++)
            {
                if (attribute.IsMatch(lines[index]) || setter.IsMatch(lines[index]))
                {
                    offenders.Add($"{Relative(file)}:{index + 1} {lines[index].Trim()}");
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Couleur liee a un Brush des donnees (figee au chargement) ; porter le NOM de la couleur "
            + "et le poser par local:ThemeKey.Foreground / local:ThemeKey.Background :" + Environment.NewLine
            + string.Join(Environment.NewLine, offenders));
    }

    private static HashSet<string> ThemeBrushKeys()
    {
        var theme = File.ReadAllText(Path.Combine(DesktopDirectory, "Themes", "RaqmiTheme.xaml"));

        return Regex.Matches(theme, @"<SolidColorBrush\s+x:Key=""([^""]+)""", RegexOptions.CultureInvariant)
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<string> SourceFiles(string pattern)
    {
        var separator = Path.DirectorySeparatorChar;

        return Directory.EnumerateFiles(DesktopDirectory, pattern, SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}obj{separator}", StringComparison.OrdinalIgnoreCase)
                && !path.Contains($"{separator}bin{separator}", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
    }

    private static string Relative(string path) => Path.GetRelativePath(DesktopDirectory, path);

    private static string LocateRepositoryPath(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RaqmiSystem.sln")))
            {
                return Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        throw new InvalidOperationException("Racine du depot (RaqmiSystem.sln) introuvable depuis " + AppContext.BaseDirectory);
    }
}
