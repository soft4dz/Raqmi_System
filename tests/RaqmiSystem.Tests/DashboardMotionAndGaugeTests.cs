using System.Globalization;
using RaqmiSystem.Desktop;
using RaqmiSystem.Desktop.Controls;
using RaqmiSystem.Domain.Kpi;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les regles pures du client WPF reprises de Hotel Metrics (fichiers lies, sans WPF) : la
/// geometrie et les teintes de la jauge demi-cercle, le compteur des chiffres-cles (jamais de
/// tiret anime, texte final exact, memes formats que l'ecran) et la politique d'animation
/// (interrupteur statique prioritaire sur le reglage du systeme).
/// </summary>
public sealed class DashboardMotionAndGaugeTests
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    // ------------------------------------------------------------------ Jauge

    [Theory]
    [InlineData(null, 100d, 0d)]
    [InlineData(50d, 100d, 0.5d)]
    [InlineData(130d, 100d, 1d)]
    [InlineData(-10d, 100d, 0d)]
    [InlineData(40d, 0d, 0d)]
    public void Gauge_fraction_is_value_over_maximum_clamped(double? value, double maximum, double expected)
    {
        Assert.Equal(expected, HalfGaugeGeometry.Fraction(value, maximum), 6);
    }

    [Fact]
    public void Gauge_arc_runs_from_the_left_end_over_the_top_to_the_right_end()
    {
        var start = HalfGaugeGeometry.PointAt(0d, 100d, 100d, 80d);
        var middle = HalfGaugeGeometry.PointAt(0.5d, 100d, 100d, 80d);
        var end = HalfGaugeGeometry.PointAt(1d, 100d, 100d, 80d);

        Assert.Equal(20d, start.X, 6);
        Assert.Equal(100d, start.Y, 6);
        Assert.Equal(100d, middle.X, 6);
        Assert.Equal(20d, middle.Y, 6);
        Assert.Equal(180d, end.X, 6);
        Assert.Equal(100d, end.Y, 6);
    }

    [Fact]
    public void Gauge_layout_keeps_the_half_circle_and_its_stroke_inside_the_area()
    {
        var (cx, cy, radius) = HalfGaugeGeometry.Layout(200d, 80d, 12d);

        Assert.Equal(100d, cx);
        Assert.Equal(74d, radius);
        Assert.Equal(80d, cy);

        var wide = HalfGaugeGeometry.Layout(100d, 300d, 10d);
        Assert.Equal(45d, wide.Radius);
    }

    [Theory]
    [InlineData(null, HalfGaugeTone.None)]
    [InlineData(100d, HalfGaugeTone.Good)]
    [InlineData(124d, HalfGaugeTone.Good)]
    [InlineData(99.9d, HalfGaugeTone.Warning)]
    [InlineData(70d, HalfGaugeTone.Warning)]
    [InlineData(69.9d, HalfGaugeTone.Bad)]
    public void Gauge_tone_follows_target_and_warning_thresholds(double? value, HalfGaugeTone expected)
    {
        Assert.Equal(expected, HalfGaugeGeometry.ToneFor(value, 100d, 70d));
    }

    [Fact]
    public void Gauge_thresholds_are_parameters_and_tones_map_to_status_brushes()
    {
        Assert.Equal(HalfGaugeTone.Good, HalfGaugeGeometry.ToneFor(92d, 90d, 75d));
        Assert.Equal(HalfGaugeTone.Bad, HalfGaugeGeometry.ToneFor(74d, 90d, 75d));
        Assert.Equal("StatusValidatedForegroundBrush", HalfGaugeGeometry.BrushKeyFor(HalfGaugeTone.Good));
        Assert.Equal("StatusSubmittedForegroundBrush", HalfGaugeGeometry.BrushKeyFor(HalfGaugeTone.Warning));
        Assert.Equal("StatusRejectedForegroundBrush", HalfGaugeGeometry.BrushKeyFor(HalfGaugeTone.Bad));
        Assert.Equal("TextMutedBrush", HalfGaugeGeometry.BrushKeyFor(HalfGaugeTone.None));
    }

    // ------------------------------------------------------------------ Compteur

    [Fact]
    public void Count_up_formats_each_frame_like_the_final_text_and_ends_on_it_exactly()
    {
        var value = new CountUpValue(
            1234567.89m,
            KpiDisplay.FormatValue(1234567.89m, KpiUnit.Currency, French) + " *",
            frame => KpiDisplay.FormatValue(frame, KpiUnit.Currency, French));

        Assert.Equal(KpiDisplay.FormatValue(0m, KpiUnit.Currency, French), CountUpFormatter.TextAt(value, 0d));
        Assert.Equal(KpiDisplay.FormatValue(1080246.90m, KpiUnit.Currency, French), CountUpFormatter.TextAt(value, 0.5d));
        Assert.Equal(value.FinalText, CountUpFormatter.TextAt(value, 1d));
        Assert.EndsWith(" *", CountUpFormatter.TextAt(value, 1d), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_value_is_never_animated()
    {
        var missing = CountUpValue.Static("—");

        Assert.Equal("—", CountUpFormatter.TextAt(missing, 0d));
        Assert.Equal("—", CountUpFormatter.TextAt(missing, 0.4d));
        Assert.Equal("—", KpiDisplay.FormatValue(null, KpiUnit.Percentage, French));
    }

    [Fact]
    public void Count_up_follows_the_ease_out_cubic_curve()
    {
        Assert.Equal(0d, MotionPolicy.EaseOut(0d));
        Assert.Equal(0.875d, MotionPolicy.EaseOut(0.5d), 6);
        Assert.Equal(1d, MotionPolicy.EaseOut(1d));
        Assert.Equal(1d, MotionPolicy.EaseOut(3d));
        Assert.Equal(87.5m, CountUpFormatter.ValueAt(100m, 0.5d));
        Assert.Equal(-87.5m, CountUpFormatter.ValueAt(-100m, 0.5d));
    }

    // ------------------------------------------------------------------ Politique

    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public void The_static_switch_overrides_the_system_setting(bool? overrideSwitch, bool system, bool expected)
    {
        Assert.Equal(expected, MotionPolicy.IsEnabled(overrideSwitch, system));
    }

    [Fact]
    public void Durations_and_stagger_match_the_specification()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(700), MotionPolicy.CountUpDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(500), MotionPolicy.BarGrowDuration);
        Assert.Equal(TimeSpan.FromMilliseconds(600), MotionPolicy.LineRevealDuration);
        Assert.Equal(TimeSpan.Zero, MotionPolicy.StaggerFor(0));
        Assert.Equal(TimeSpan.FromMilliseconds(75), MotionPolicy.StaggerFor(3));
        Assert.Equal(TimeSpan.FromMilliseconds(1000), MotionPolicy.StaggerFor(500));
    }
}
