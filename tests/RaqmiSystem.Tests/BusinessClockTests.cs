using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

/// <summary>
/// La date du jour d'exploitation est celle d'Alger (UTC+01:00, sans heure d'ete), pas la date UTC.
/// </summary>
public sealed class BusinessClockTests
{
    [Fact]
    public void Entre_minuit_et_une_heure_a_Alger_la_date_du_jour_est_deja_le_lendemain()
    {
        // 23 h 30 UTC le 31 decembre = 0 h 30 a Alger le 1er janvier.
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2027, 1, 1), BusinessClock.Today(clock));
    }

    [Fact]
    public void En_journee_la_date_d_Alger_et_la_date_UTC_coincident()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 12, 8), BusinessClock.Today(clock));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void Le_decalage_est_de_une_heure_toute_l_annee(int month)
    {
        // Ni heure d'ete ni heure d'hiver : janvier et juillet donnent le meme decalage.
        var instant = new DateTimeOffset(2026, month, 15, 12, 0, 0, TimeSpan.Zero);

        var local = BusinessClock.ToBusinessTime(instant);

        Assert.Equal(TimeSpan.FromHours(1), local.Offset);
        Assert.Equal(13, local.Hour);
    }

    [Fact]
    public void La_date_d_un_instant_est_lue_a_l_heure_d_Alger()
    {
        var instant = new DateTimeOffset(2026, 6, 30, 23, 15, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 7, 1), BusinessClock.DateOf(instant));
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
