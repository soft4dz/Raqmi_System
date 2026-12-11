namespace RaqmiSystem.Application.Common;

/// <summary>
/// La « date du jour » d'un hotel algerien : le calendrier d'Alger, pas celui de Greenwich.
///
/// <c>DateOnly.FromDateTime(DateTime.UtcNow)</c> rend la date UTC. Alger etant a UTC+01:00, cette
/// date retarde d'un jour entre minuit et une heure du matin : une cloture, un releve ou une
/// arrivee saisis a 0 h 30 tombaient sur la veille. Tout calcul de « jour courant » passe donc par
/// cette horloge.
///
/// Le fuseau est cherche sous son nom IANA (<c>Africa/Algiers</c>), que .NET resout aussi sous
/// Windows. Une image Linux minimale peut ne pas embarquer la base des fuseaux : on retombe alors
/// sur un decalage fixe de +01:00, qui est exact — l'Algerie n'applique plus d'heure d'ete depuis
/// 1981.
/// </summary>
public static class BusinessClock
{
    /// <summary>Le decalage legal de l'Algerie (heure normale d'Europe centrale, sans heure d'ete).</summary>
    public static readonly TimeSpan AlgiersOffset = TimeSpan.FromHours(1);

    /// <summary>Le fuseau horaire d'exploitation.</summary>
    public static TimeZoneInfo Zone { get; } = ResolveZone();

    /// <summary>L'instant courant exprime a l'heure d'Alger.</summary>
    public static DateTimeOffset Now(TimeProvider? clock = null) =>
        ToBusinessTime((clock ?? TimeProvider.System).GetUtcNow());

    /// <summary>La date du jour a Alger.</summary>
    public static DateOnly Today(TimeProvider? clock = null) =>
        DateOnly.FromDateTime(Now(clock).DateTime);

    /// <summary>Convertit un instant quelconque a l'heure d'Alger.</summary>
    public static DateTimeOffset ToBusinessTime(DateTimeOffset instant) =>
        TimeZoneInfo.ConvertTime(instant, Zone);

    /// <summary>La date d'Alger a laquelle appartient un instant.</summary>
    public static DateOnly DateOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(ToBusinessTime(instant).DateTime);

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Africa/Algiers");
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(
                "Africa/Algiers",
                AlgiersOffset,
                "Alger (UTC+01:00)",
                "Alger (UTC+01:00)");
        }
    }
}
