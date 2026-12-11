namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Le compteur d'un chiffre-cle : la valeur cible, le texte final tel que l'ecran l'affiche
/// (avec son eventuel « * » de valeur partielle) et la mise en forme d'une valeur intermediaire
/// (celle de KpiDisplay ou du cockpit : memes separateurs, memes unites que le texte final).
/// Une valeur absente (<see cref="Value"/> null) n'est jamais animee : le tiret s'affiche tel quel.
/// </summary>
public sealed record CountUpValue(decimal? Value, string FinalText, Func<decimal, string> FormatFrame)
{
    /// <summary>Un texte fixe, sans animation (tiret, « Non communiqué »...).</summary>
    public static CountUpValue Static(string text) => new(null, text, _ => text);
}

/// <summary>
/// Le texte d'un compteur a une progression donnee, sans WPF : de zero a la valeur vraie selon
/// la courbe decelerante de <see cref="MotionPolicy.EaseOut"/>, chaque etape mise en forme comme
/// le texte final ; le texte final exact a la fin (aucun arrondi d'animation ne reste a l'ecran).
/// </summary>
public static class CountUpFormatter
{
    /// <summary>Le texte affiche a la progression <paramref name="progress"/> (0 a 1, lineaire).</summary>
    public static string TextAt(CountUpValue value, double progress)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (value.Value is not { } target || progress >= 1d)
        {
            return value.FinalText;
        }

        return value.FormatFrame(ValueAt(target, progress));
    }

    /// <summary>La valeur intermediaire : cible x f(progression), au centime.</summary>
    public static decimal ValueAt(decimal target, double progress)
    {
        var eased = (decimal)MotionPolicy.EaseOut(progress);
        return Math.Round(target * eased, 2, MidpointRounding.AwayFromZero);
    }
}
