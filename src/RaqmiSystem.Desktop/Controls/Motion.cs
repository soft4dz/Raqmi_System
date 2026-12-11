using System.Windows;
using System.Windows.Media.Animation;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Cote WPF des animations des tableaux de bord : le reglage du systeme (« Afficher les
/// animations dans Windows », <see cref="SystemParameters.ClientAreaAnimation"/>), un
/// interrupteur statique pour les tests et le rendu hors ecran, et la courbe commune.
/// Les regles elles-memes (durees, courbe) sont dans <see cref="MotionPolicy"/>.
/// </summary>
public static class Motion
{
    /// <summary>
    /// Null : suivre le systeme. Faux : aucune animation (tests, captures). Vrai : toujours animer.
    /// </summary>
    public static bool? Override { get; set; }

    public static bool IsEnabled => MotionPolicy.IsEnabled(Override, SystemParameters.ClientAreaAnimation);

    /// <summary>Cubique decelerante, figee (partageable entre threads d'animation).</summary>
    public static IEasingFunction EaseOut { get; } = CreateEaseOut();

    private static CubicEase CreateEaseOut()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    /// <summary>Une animation de 0 (ou <paramref name="from"/>) a <paramref name="to"/> sur la courbe commune.</summary>
    public static DoubleAnimation Animation(double from, double to, TimeSpan duration, TimeSpan? delay = null)
    {
        return new DoubleAnimation(from, to, new Duration(duration))
        {
            EasingFunction = EaseOut,
            BeginTime = delay ?? TimeSpan.Zero,
            FillBehavior = FillBehavior.Stop
        };
    }
}
