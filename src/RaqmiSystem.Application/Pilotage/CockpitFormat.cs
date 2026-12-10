using System.Globalization;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Les ecritures courtes du cockpit (phrases des faits marquants, cases de la carte, note du
/// comite), en francais : montants en millions (« 42,1 M ») des le million, ecarts signes
/// (« +4 % », « −6 % »), points (« +7 pts »). Un seul endroit, partage par le serveur et le poste.
/// </summary>
public static class CockpitFormat
{
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Le signe moins typographique (U+2212), plus lisible qu'un tiret court.</summary>
    private const string Minus = "−";

    public static string Amount(decimal? value)
    {
        if (value is null)
        {
            return "—";
        }

        var abs = Math.Abs(value.Value);
        var sign = value.Value < 0m ? Minus : string.Empty;

        return abs >= 1_000_000m
            ? sign + (abs / 1_000_000m).ToString("N1", French) + " M"
            : sign + abs.ToString("N0", French);
    }

    public static string SignedPercent(decimal? value, int decimals = 0)
    {
        if (value is null)
        {
            return "—";
        }

        var rounded = Math.Round(value.Value, decimals, MidpointRounding.AwayFromZero);
        var text = Math.Abs(rounded).ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), French);
        return (rounded > 0m ? "+" : rounded < 0m ? Minus : string.Empty) + text + " %";
    }

    public static string Percent(decimal? value, int decimals = 0)
    {
        return value is null
            ? "—"
            : value.Value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), French) + " %";
    }

    public static string SignedPoints(decimal? value)
    {
        if (value is null)
        {
            return "—";
        }

        var rounded = Math.Round(value.Value, 1, MidpointRounding.AwayFromZero);
        var text = Math.Abs(rounded).ToString("0.#", French);
        return (rounded > 0m ? "+" : rounded < 0m ? Minus : string.Empty) + text + " pts";
    }

    public static string Days(decimal? value)
    {
        return value is null ? "—" : Math.Round(value.Value, 0, MidpointRounding.AwayFromZero).ToString("N0", French) + " j";
    }

    public static string Number(decimal? value, int decimals = 0)
    {
        return value is null
            ? "—"
            : value.Value.ToString("N" + decimals.ToString(CultureInfo.InvariantCulture), French);
    }

    public static string MonthTitle(CockpitPeriodKind period, DateOnly from)
    {
        return period switch
        {
            CockpitPeriodKind.Quarter => string.Format(French, "T{0} {1}", ((from.Month - 1) / 3) + 1, from.Year),
            CockpitPeriodKind.Year => from.Year.ToString(CultureInfo.InvariantCulture),
            _ => French.TextInfo.ToTitleCase(from.ToDateTime(TimeOnly.MinValue).ToString("MMMM yyyy", French))
        };
    }
}
