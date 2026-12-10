using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Applique la palette claire ou sombre au dictionnaire de ressources, A CHAUD : tous les
/// ecrans, ouverts ou non, se repeignent sans redemarrage.
///
/// COMMENT, et pourquoi pas autrement.
///
/// Une premiere approche consistait a changer la propriete <c>Color</c> des brushes deja
/// resolus. Elle ne marche pas, et l'echec est net : <c>InvalidOperationException —
/// impossible de definir une propriete pour l'objet '#FF073B78', car il est en lecture
/// seule</c>. WPF SCELLE les Freezable places dans un <see cref="ResourceDictionary"/>
/// rattache a l'<see cref="System.Windows.Application"/>, pour les rendre partageables
/// entre threads ; le gel frappe aussi les copies qu'on tenterait de reinjecter.
///
/// La methode retenue REMPLACE la palette : un dictionnaire de brushes neufs, fusionne apres
/// le theme et echange d'un seul geste (voir <see cref="Installer"/>). WPF previent alors
/// toutes les references DYNAMIQUES a ces clefs, qui relisent la nouvelle valeur :
///   - en XAML, les couleurs du theme sont lues en <c>{DynamicResource …}</c>, jamais en
///     <c>{StaticResource …}</c> (une reference statique capture l'objet une fois pour
///     toutes et garderait l'ancienne couleur jusqu'au redemarrage - c'etait le cas des
///     1 026 references du client avant la conversion) ;
///   - en code, une couleur se pose par <c>SetResourceReference(propriete, clef)</c>,
///     jamais par <c>propriete = (Brush)FindResource(clef)</c>, qui copierait la valeur ;
///   - dans un modele de donnees, la ligne porte le NOM de la couleur et l'ecran la pose
///     par <see cref="ThemeKey"/>.
/// Un test de garde (ThemeDynamicReferenceGuardTests) refuse toute regression vers une
/// reference statique ou une valeur copiee.
///
/// Deux ressources restent hors de portee, sans consequence :
///   - <c>StructureShadowColor</c> est une <c>Color</c>, une valeur et non un objet. Elle
///     vaut #071525, une ombre presque noire, juste sur fond sombre - ou les ombres
///     s'effacent de toute facon devant les bordures ;
///   - <c>LoginBackdropBrush</c> habille l'ecran de connexion, deja sombre dans les deux
///     themes : c'est la scene de marque, elle ne change pas.
/// </summary>
internal static class ThemeManager
{
    private const string PersonalisationKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    // Palette claire relevee au demarrage, avant toute bascule : revenir au clair consiste
    // a la reposer. La relever plutot que de la reecrire a la main garantit qu'elle ne
    // derive jamais de ce que le theme contient vraiment.
    private static readonly Dictionary<string, Color> Couleurs = new(StringComparer.Ordinal);

    // Les dictionnaires de SURCHARGE poses en dernier dans les fusions de l'application :
    // un pour la palette, un pour la densite. Le dernier dictionnaire fusionne l'emporte sur
    // les precedents, donc sur le theme.
    //
    // POURQUOI UN DICTIONNAIRE ENTIER, ET NON DES ENTREES UNE A UNE. Chaque ecriture d'une
    // entree de ressource d'application fait parcourir a WPF l'arbre COMPLET des fenetres,
    // pour prevenir les references a cette clef ; les 57 ecrans etant crees au demarrage,
    // l'arbre est enorme. La premiere version ecrivait les 105 couleurs une a une, et deux
    // fois (la racine « contient » aussi les clefs de ses fusions) : 210 parcours, une demi-
    // seconde de gel a chaque bascule, une seconde la premiere fois. Un dictionnaire rempli
    // HORS de l'application puis echange d'un seul geste ne coute qu'un parcours.
    private static ResourceDictionary? paletteInstallee;
    private static ResourceDictionary? densiteInstallee;

    private static bool prete;

    /// <summary>Theme effectivement applique.</summary>
    public static ApparenceMode ModeApplique { get; private set; } = ApparenceMode.Clair;

    /// <summary>Densite effectivement appliquee.</summary>
    public static ApparenceDensite DensiteAppliquee { get; private set; } = ApparenceDensite.Confortable;

    /// <summary>
    /// Releve la palette claire. A appeler une fois, au demarrage, avant l'affichage de la
    /// premiere fenetre.
    /// </summary>
    public static void Prepare(ResourceDictionary ressources)
    {
        if (prete)
        {
            return;
        }

        // On n'interroge que les clefs de la palette sombre, jamais tout le dictionnaire :
        // lire une clef force la realisation de la ressource, et realiser les styles dans
        // un ordre arbitraire pendant le demarrage n'a aucune raison d'etre sain. La racine
        // repond pour ses fusions : le theme y est charge par fusion (App.xaml).
        foreach (var clef in ThemePalette.Sombre.Keys)
        {
            if (ressources.Contains(clef) && ressources[clef] is SolidColorBrush brush)
            {
                Couleurs[clef] = brush.Color;
            }
        }

        VerifierCouverture();
        prete = true;
    }

    /// <summary>Applique un mode. <see cref="ApparenceMode.Systeme"/> suit le reglage Windows.</summary>
    public static void Appliquer(ResourceDictionary ressources, ApparenceMode mode)
    {
        Prepare(ressources);

        var sombre = mode switch
        {
            ApparenceMode.Sombre => true,
            ApparenceMode.Clair => false,
            _ => WindowsPrefereLeSombre(),
        };

        // Brushes neufs plutot que brushes modifies : voir l'en-tete de classe. Le dictionnaire
        // est rempli avant d'etre rattache : tant qu'il n'appartient a rien, ses ecritures ne
        // previennent personne.
        var palette = new ResourceDictionary();

        foreach (var (clef, couleurClaire) in Couleurs)
        {
            var couleur = sombre && ThemePalette.Sombre.TryGetValue(clef, out var hex)
                ? Lire(hex, couleurClaire)
                : couleurClaire;

            palette[clef] = new SolidColorBrush(couleur);
        }

        paletteInstallee = Installer(ressources, paletteInstallee, palette);
        ModeApplique = mode;
    }

    /// <summary>
    /// Applique une densite de grille. Les deux clefs sont lues en <c>{DynamicResource}</c>
    /// par les styles de <c>DataGrid</c> : les remplacer repeint les 759 grilles du produit,
    /// y compris celles deja affichees. C'est justement ce que StaticResource ne permet pas,
    /// et la raison pour laquelle ces deux-la sont dynamiques.
    /// </summary>
    public static void AppliquerDensite(ResourceDictionary ressources, ApparenceDensite densite)
    {
        var compact = densite == ApparenceDensite.Compact;

        // Un dictionnaire de surcharge echange d'un seul geste, comme la palette : six
        // ecritures une a une coutaient six parcours de l'arbre.
        var valeurs = new ResourceDictionary
        {
            ["GridRowHeight"] = compact ? 32d : 40d,
            ["GridHeaderHeight"] = compact ? 34d : 40d,

            // Cartes de file de travail de l'accueil : meme mecanique, memes raisons.
            // Compact retire de l'air autour du chiffre, jamais une taille de police.
            ["WorkCardPadding"] = compact ? new Thickness(12, 10, 12, 10) : new Thickness(16, 14, 16, 14),
            ["WorkCardMinHeight"] = compact ? 88d : 104d,

            // Rangees de la barre laterale : un domaine sur 36 px, un ecran sur 34 px, les
            // deux a 32 px en compact - jamais moins, c'est le minimum de cible de la charte.
            ["SidebarDomainRowHeight"] = compact ? 32d : 36d,
            ["SidebarScreenRowHeight"] = compact ? 32d : 34d,
        };

        densiteInstallee = Installer(ressources, densiteInstallee, valeurs);
        DensiteAppliquee = densite;
    }

    // Pose un dictionnaire de surcharge apres le theme, ou remplace le precedent A SA PLACE :
    // une seule operation sur les fusions, donc une seule notification de WPF et un seul
    // parcours de l'arbre, quel que soit le nombre de clefs qui changent.
    private static ResourceDictionary Installer(
        ResourceDictionary ressources,
        ResourceDictionary? precedent,
        ResourceDictionary nouveau)
    {
        var fusions = ressources.MergedDictionaries;
        var index = precedent is null ? -1 : fusions.IndexOf(precedent);

        if (index >= 0)
        {
            fusions[index] = nouveau;
        }
        else
        {
            fusions.Add(nouveau);
        }

        return nouveau;
    }

    /// <summary>
    /// Windows demande-t-il le theme sombre pour les applications ? La valeur absente vaut
    /// clair : c'est le defaut de Windows, et un poste sans cette clef n'a jamais choisi.
    /// </summary>
    public static bool WindowsPrefereLeSombre()
    {
        try
        {
            using var clef = Registry.CurrentUser.OpenSubKey(PersonalisationKey);
            return clef?.GetValue(AppsUseLightThemeValue) is int valeur && valeur == 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Poste verrouille par une strategie de groupe : le theme clair reste le defaut,
            // ce n'est pas une raison pour empecher l'application de demarrer.
            return false;
        }
    }

    // Une couleur illisible ne doit pas empecher l'application de demarrer : on retombe sur
    // la valeur claire, visible et coherente, plutot que sur du blanc arbitraire.
    private static Color Lire(string hex, Color repli)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException)
        {
            Debug.WriteLine($"[Theme] couleur illisible dans ThemePalette : « {hex} »");
            return repli;
        }
    }

    // Un brush oublie dans la palette sombre resterait clair sur fond sombre - une carte
    // blanche au milieu d'un ecran de nuit. L'oubli est trace en developpement, la ou il se
    // corrige.
    //
    // Une trace et non Debug.Assert : hors debogueur, une assertion .NET appelle FailFast et
    // l'application se fermerait au demarrage. Tuer le client pour signaler une couleur
    // manquante serait plus grave que la couleur manquante, qui se voit a l'ecran.
    [Conditional("DEBUG")]
    private static void VerifierCouverture()
    {
        var introuvables = ThemePalette.Sombre.Keys
            .Where(clef => !Couleurs.ContainsKey(clef))
            .OrderBy(clef => clef, StringComparer.Ordinal)
            .ToList();

        if (introuvables.Count > 0)
        {
            Debug.WriteLine("[Theme] clefs de ThemePalette absentes du dictionnaire : "
                + string.Join(", ", introuvables));
        }

        // Les alias de la barre laterale ne possedent aucune couleur : en clair, chacun doit
        // rendre exactement la couleur du jeton que ThemePalette lui assigne. Un alias qui
        // pointerait ailleurs dans le XAML que dans la table serait une divergence muette
        // entre les deux themes.
        var divergents = ThemePalette.AliasBarreLaterale
            .Where(alias => !Couleurs.TryGetValue(alias.Alias, out var couleurAlias)
                || !Couleurs.TryGetValue(alias.CibleClaire, out var couleurCible)
                || couleurAlias != couleurCible)
            .Select(alias => $"{alias.Alias} → {alias.CibleClaire}")
            .ToList();

        if (divergents.Count > 0)
        {
            Debug.WriteLine("[Theme] alias de la barre laterale qui ne suivent pas leur jeton clair : "
                + string.Join(", ", divergents));
        }
    }
}
