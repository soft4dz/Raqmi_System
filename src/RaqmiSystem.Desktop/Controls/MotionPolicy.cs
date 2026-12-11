namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Les regles des animations des tableaux de bord, sans WPF (testees par la suite de tests, qui
/// ne reference pas le client) : quand animer, combien de temps, quelle courbe.
///
/// - Une animation n'est jouee que si le systeme les autorise (parametre Windows « Afficher les
///   animations », lu par <see cref="Motion"/>) ou si un interrupteur statique l'impose (tests,
///   rendu hors ecran : <see cref="Motion.Override"/>).
/// - Toutes les entrees partagent la meme courbe : cubique decelerante (EaseOut), le mouvement
///   ralentit en arrivant sur la valeur vraie.
/// - Une animation ne se rejoue qu'a l'arrivee de nouvelles donnees, jamais sur un changement de
///   theme ni un redimensionnement (c'est aux controles de n'appeler l'entree que dans ce cas).
/// </summary>
public static class MotionPolicy
{
    /// <summary>Compteur des chiffres-cles : 0,7 s.</summary>
    public static readonly TimeSpan CountUpDuration = TimeSpan.FromMilliseconds(700);

    /// <summary>Croissance des barres d'histogramme : 0,5 s par barre.</summary>
    public static readonly TimeSpan BarGrowDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>Decalage entre deux barres successives : 25 ms.</summary>
    public static readonly TimeSpan BarStagger = TimeSpan.FromMilliseconds(25);

    /// <summary>Trace progressif de la courbe principale : 0,6 s.</summary>
    public static readonly TimeSpan LineRevealDuration = TimeSpan.FromMilliseconds(600);

    /// <summary>Remplissage des barres de progression et des jauges : 0,6 s.</summary>
    public static readonly TimeSpan FillDuration = TimeSpan.FromMilliseconds(600);

    /// <summary>Apparition en fondu (cellules de la carte des unites) : 0,4 s.</summary>
    public static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(400);

    /// <summary>Animer ? L'interrupteur l'emporte ; a defaut, le reglage du systeme.</summary>
    public static bool IsEnabled(bool? overrideSwitch, bool systemAllowsAnimations) =>
        overrideSwitch ?? systemAllowsAnimations;

    /// <summary>
    /// La courbe cubique decelerante, sur une progression bornee a [0 ; 1] : f(t) = 1 - (1 - t)^3.
    /// Meme formule que CubicEase en mode EaseOut.
    /// </summary>
    public static double EaseOut(double progress)
    {
        var t = Math.Clamp(progress, 0d, 1d);
        var rest = 1d - t;
        return 1d - (rest * rest * rest);
    }

    /// <summary>Le depart de la barre n (0, 25 ms, 50 ms...), plafonne pour une longue serie.</summary>
    public static TimeSpan StaggerFor(int index) =>
        TimeSpan.FromTicks(BarStagger.Ticks * Math.Clamp(index, 0, 40));
}
