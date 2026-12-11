namespace RaqmiSystem.Desktop.Controls;

/// <summary>Teinte d'une jauge : atteinte, a surveiller, en retard, ou sans valeur.</summary>
public enum HalfGaugeTone
{
    None = 0,
    Good = 1,
    Warning = 2,
    Bad = 3
}

/// <summary>Un point du plan de la jauge (pixels, origine en haut a gauche).</summary>
public readonly record struct GaugePoint(double X, double Y);

/// <summary>
/// La geometrie et la teinte d'une jauge demi-cercle, sans WPF (testees par la suite de tests) :
///
/// - l'arc va de 180 degres (a gauche) a 0 degre (a droite), centre en bas de la zone de dessin ;
///   l'extremite de l'arc de valeur, pour une fraction f, est a l'angle phi = pi x (1 - f) :
///   (cx + r cos phi, cy - r sin phi) ;
/// - la fraction est valeur / maximum, bornee a [0 ; 1] (un depassement remplit la jauge, la
///   valeur exacte reste ecrite au centre) ;
/// - la teinte suit deux seuils exprimes dans l'unite de la valeur : au-dessus de la cible
///   (100 % par defaut) atteinte, au-dessus du seuil d'alerte (70 % par defaut) a surveiller,
///   en dessous en retard. Sans valeur : aucune teinte, aucun arc.
/// </summary>
public static class HalfGaugeGeometry
{
    public static double Fraction(double? value, double maximum)
    {
        if (value is not { } actual || double.IsNaN(actual) || maximum <= 0d)
        {
            return 0d;
        }

        return Math.Clamp(actual / maximum, 0d, 1d);
    }

    /// <summary>Le point de l'arc a la fraction donnee, sur un cercle de centre (cx, cy) et de rayon r.</summary>
    public static GaugePoint PointAt(double fraction, double centerX, double centerY, double radius)
    {
        var angle = Math.PI * (1d - Math.Clamp(fraction, 0d, 1d));
        return new GaugePoint(centerX + (radius * Math.Cos(angle)), centerY - (radius * Math.Sin(angle)));
    }

    /// <summary>
    /// Centre et rayon de la jauge pour une zone de dessin : le demi-cercle (trait compris) tient
    /// dans la largeur et dans la hauteur, centre en bas.
    /// </summary>
    public static (double CenterX, double CenterY, double Radius) Layout(double width, double height, double thickness)
    {
        var half = thickness / 2d;
        var radius = Math.Max(0d, Math.Min((width / 2d) - half, height - half));
        return (width / 2d, half + radius, radius);
    }

    public static HalfGaugeTone ToneFor(double? value, double target, double warning)
    {
        if (value is not { } actual || double.IsNaN(actual))
        {
            return HalfGaugeTone.None;
        }

        if (actual >= target)
        {
            return HalfGaugeTone.Good;
        }

        return actual >= warning ? HalfGaugeTone.Warning : HalfGaugeTone.Bad;
    }

    /// <summary>La ressource de theme de chaque teinte (memes couleurs que les statuts).</summary>
    public static string BrushKeyFor(HalfGaugeTone tone) => tone switch
    {
        HalfGaugeTone.Good => "StatusValidatedForegroundBrush",
        HalfGaugeTone.Warning => "StatusSubmittedForegroundBrush",
        HalfGaugeTone.Bad => "StatusRejectedForegroundBrush",
        _ => "TextMutedBrush"
    };
}
