using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Tests;

public sealed class DateRunsTests
{
    [Fact]
    public void Consecutive_days_collapse_into_one_run_across_a_month_end()
    {
        var days = Enumerable.Range(0, 10).Select(offset => new DateOnly(2026, 11, 29).AddDays(offset));

        var run = Assert.Single(DateRuns.Collapse(days));

        Assert.Equal(new DateOnly(2026, 11, 29), run.First);
        Assert.Equal(new DateOnly(2026, 12, 8), run.Last);
    }

    [Fact]
    public void A_gap_opens_a_new_run_and_the_input_order_does_not_matter()
    {
        var runs = DateRuns.Collapse(
        [
            new DateOnly(2026, 12, 5),
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 2),
            new DateOnly(2026, 12, 2),
            new DateOnly(2026, 12, 7)
        ]);

        Assert.Equal(
            [
                (new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2)),
                (new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 5)),
                (new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 7))
            ],
            runs);
    }

    [Fact]
    public void No_date_gives_no_run()
    {
        Assert.Empty(DateRuns.Collapse([]));
    }
}
