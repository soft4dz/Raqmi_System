using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Les préférences du compte connecté (« Mes préférences »), telles que ce poste les applique.
///
/// CE QUI S'APPLIQUE OU, ET POURQUOI :
///   - le FORMAT DES NOMBRES change la culture du processus (code) ET la langue WPF de la fenêtre
///     et des écrans (liaisons XAML) : les deux chemins de formatage doivent dire la même chose,
///     sinon un écran afficherait deux formats ;
///   - l'APPARENCE et la DENSITE ne s'appliquent que si le poste ne les force pas (Paramétrage
///     global, « Selon mon compte ») ; elles sont mémorisées pour le prochain démarrage, parce que
///     le thème se pose avant la première fenêtre, donc avant toute connexion (voir ThemeManager) ;
///   - l'UNITE PAR DEFAUT et l'ECRAN D'ACCUEIL sont lus par la fenêtre et l'accueil.
///
/// À la déconnexion, la culture de démarrage revient : le compte suivant ne doit pas hériter du
/// format du précédent.
/// </summary>
internal static class AccountPreferenceSession
{
    private static CultureInfo? startupCulture;

    /// <summary>Les préférences du compte connecté, ou null (pas de session, ou lecture impossible).</summary>
    public static AccountPreferencesResponse? Current { get; private set; }

    /// <summary>Unité présélectionnée pour le compte connecté, ou null.</summary>
    public static string? DefaultUnitCode => Current?.EffectiveDefaultUnitCode;

    /// <summary>Relève la culture de Windows, une fois, avant toute préférence de compte.</summary>
    public static void CaptureStartupCulture() => startupCulture ??= CultureInfo.CurrentCulture;

    /// <summary>
    /// Applique les préférences lues après la connexion (ou après leur enregistrement) et rend le
    /// message à afficher, ou null quand rien n'est à signaler.
    /// </summary>
    public static string? Apply(AccountPreferencesResponse preferences, Window window, IEnumerable<FrameworkElement> views)
    {
        Current = preferences;
        var redemarrageDejaConseille = ThemeManager.RedemarrageConseille;

        ApplyNumberFormat(preferences.NumberFormat, window, views);

        var apparence = ToApparence(preferences.Appearance);
        var densite = ToDensite(preferences.Density);

        DesktopSettings.SaveCompteApparence(apparence, densite);

        var ressources = System.Windows.Application.Current.Resources;

        if (DesktopSettings.LoadStationDensite() is null)
        {
            ThemeManager.AppliquerDensite(ressources, densite ?? ApparenceDensite.Confortable);
        }

        if (DesktopSettings.LoadStationApparence() is null)
        {
            var mode = apparence ?? ApparenceMode.Systeme;

            if (mode != ThemeManager.ModeApplique)
            {
                ThemeManager.Appliquer(ressources, mode);
            }
        }

        return ThemeManager.RedemarrageConseille && !redemarrageDejaConseille
            ? "L'apparence de votre compte sera appliquée partout au prochain démarrage de l'application."
            : null;
    }

    /// <summary>Oublie le compte et rend au poste le format de nombres de Windows.</summary>
    public static void Reset(Window window, IEnumerable<FrameworkElement> views)
    {
        Current = null;
        ApplyNumberFormat(NumberFormatPreference.Windows, window, views);
    }

    private static void ApplyNumberFormat(NumberFormatPreference format, Window window, IEnumerable<FrameworkElement> views)
    {
        CaptureStartupCulture();

        // « Standard » : la culture française SANS les personnalisations de Windows. C'est aussi
        // celle que WPF utilise pour la langue fr-FR - WPF ignore toute personnalisation - donc le
        // code et le XAML formatent enfin de la même façon, sur tous les postes.
        var culture = format == NumberFormatPreference.Standard
            ? CultureInfo.GetCultureInfo("fr-FR")
            : startupCulture!;

        if (ReferenceEquals(CultureInfo.CurrentCulture, culture) && ReferenceEquals(CultureInfo.DefaultThreadCurrentCulture, culture))
        {
            return;
        }

        CultureInfo.CurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;

        var language = XmlLanguage.GetLanguage(culture.IetfLanguageTag);

        window.Language = language;

        // Plusieurs écrans posent leur propre langue à la construction : la leur masquerait celle
        // de la fenêtre, d'où la mise à jour écran par écran.
        foreach (var view in views)
        {
            view.Language = language;
        }
    }

    private static ApparenceMode? ToApparence(AppearancePreference? appearance) => appearance switch
    {
        AppearancePreference.System => ApparenceMode.Systeme,
        AppearancePreference.Light => ApparenceMode.Clair,
        AppearancePreference.Dark => ApparenceMode.Sombre,
        _ => null
    };

    private static ApparenceDensite? ToDensite(DensityPreference? density) => density switch
    {
        DensityPreference.Comfortable => ApparenceDensite.Confortable,
        DensityPreference.Compact => ApparenceDensite.Compact,
        _ => null
    };
}
