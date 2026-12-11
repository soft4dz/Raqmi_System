using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Jauge demi-cercle (portage des jauges de Hotel Metrics) : une piste grise de 180 degres, un
/// arc de valeur teinte selon deux seuils, la valeur ecrite au centre et le libelle dessous.
///
/// - <see cref="Value"/> null : piste seule, tiret au centre, aucune teinte (jamais un zero) ;
/// - <see cref="Maximum"/> : la valeur qui remplit la jauge (100 pour un pourcentage) ; un
///   depassement remplit l'arc, la valeur exacte reste ecrite ;
/// - <see cref="TargetThreshold"/> (100 par defaut) et <see cref="WarningThreshold"/> (70) :
///   vert au-dessus de la cible, ambre au-dessus du seuil d'alerte, rouge en dessous ;
/// - l'arc de valeur s'anime de 0 a sa fraction (0,6 s, meme courbe que les compteurs) a chaque
///   NOUVELLE valeur, pas au redimensionnement ni au changement de theme.
/// Geometrie et teintes : <see cref="HalfGaugeGeometry"/> ; couleurs par reference de ressource.
/// </summary>
public sealed class HalfGauge : Grid
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value),
        typeof(double?),
        typeof(HalfGauge),
        new PropertyMetadata(null, OnValueChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum),
        typeof(double),
        typeof(HalfGauge),
        new PropertyMetadata(100d, OnValueChanged));

    public static readonly DependencyProperty TargetThresholdProperty = DependencyProperty.Register(
        nameof(TargetThreshold),
        typeof(double),
        typeof(HalfGauge),
        new PropertyMetadata(100d, OnAppearanceChanged));

    public static readonly DependencyProperty WarningThresholdProperty = DependencyProperty.Register(
        nameof(WarningThreshold),
        typeof(double),
        typeof(HalfGauge),
        new PropertyMetadata(70d, OnAppearanceChanged));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label),
        typeof(string),
        typeof(HalfGauge),
        new PropertyMetadata(string.Empty, OnAppearanceChanged));

    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText),
        typeof(string),
        typeof(HalfGauge),
        new PropertyMetadata(null, OnAppearanceChanged));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness),
        typeof(double),
        typeof(HalfGauge),
        new PropertyMetadata(12d, OnAppearanceChanged));

    // Fraction affichee (0..fraction cible), animee ; l'arc est redessine a chaque etape.
    private static readonly DependencyProperty DisplayedFractionProperty = DependencyProperty.Register(
        "DisplayedFraction",
        typeof(double),
        typeof(HalfGauge),
        new PropertyMetadata(0d, OnAppearanceChanged));

    private readonly Canvas canvas = new() { Background = Brushes.Transparent };
    private readonly Path track = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly Path arc = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private readonly TextBlock valueBlock = new()
    {
        FontSize = 22,
        FontWeight = FontWeights.SemiBold,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        IsHitTestVisible = false
    };

    private readonly TextBlock labelBlock = new()
    {
        FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 0)
    };

    public HalfGauge()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        track.SetResourceReference(Shape.StrokeProperty, "AccentSelectionBrush");
        canvas.Children.Add(track);
        canvas.Children.Add(arc);
        Children.Add(canvas);

        valueBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        Children.Add(valueBlock);

        labelBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        SetRow(labelBlock, 1);
        Children.Add(labelBlock);

        MinHeight = 90;
        canvas.SizeChanged += (_, _) => Redraw();
    }

    public double? Value
    {
        get => (double?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double TargetThreshold
    {
        get => (double)GetValue(TargetThresholdProperty);
        set => SetValue(TargetThresholdProperty, value);
    }

    public double WarningThreshold
    {
        get => (double)GetValue(WarningThresholdProperty);
        set => SetValue(WarningThresholdProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Le texte central ; a defaut, la valeur en pour cent (un tiret sans valeur).</summary>
    public string? ValueText
    {
        get => (string?)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public double Thickness
    {
        get => (double)GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    /// <summary>La teinte courante (exposee pour l'accessibilite et les captures).</summary>
    public HalfGaugeTone Tone => HalfGaugeGeometry.ToneFor(Value, TargetThreshold, WarningThreshold);

    private static void OnValueChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        var gauge = (HalfGauge)element;
        var target = HalfGaugeGeometry.Fraction(gauge.Value, gauge.Maximum);

        gauge.BeginAnimation(DisplayedFractionProperty, null);

        if (Motion.IsEnabled && target > 0d)
        {
            var animation = Motion.Animation(0d, target, MotionPolicy.FillDuration);
            animation.FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd;
            gauge.BeginAnimation(DisplayedFractionProperty, animation);
        }
        else
        {
            gauge.SetValue(DisplayedFractionProperty, target);
        }

        gauge.Redraw();
    }

    private static void OnAppearanceChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        ((HalfGauge)element).Redraw();
    }

    private void Redraw()
    {
        var tone = Tone;
        var culture = CultureInfo.CurrentCulture;

        valueBlock.Text = ValueText ?? (Value is { } value ? value.ToString("N1", culture) + " %" : "—");
        labelBlock.Text = Label;
        arc.SetResourceReference(Shape.StrokeProperty, HalfGaugeGeometry.BrushKeyFor(tone));
        AutomationPropertiesHelper(valueBlock.Text);

        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;

        if (width <= 0d || height <= 0d)
        {
            return;
        }

        var thickness = Thickness;
        var (cx, cy, radius) = HalfGaugeGeometry.Layout(width, height, thickness);

        track.StrokeThickness = thickness;
        arc.StrokeThickness = thickness;
        track.Data = ArcGeometry(1d, cx, cy, radius);

        var fraction = (double)GetValue(DisplayedFractionProperty);
        arc.Data = Value is null || fraction <= 0d ? null : ArcGeometry(fraction, cx, cy, radius);

        // La valeur se lit au centre du demi-cercle, au-dessus de la ligne de base.
        valueBlock.Margin = new Thickness(0, 0, 0, Math.Max(0d, height - cy));
    }

    private void AutomationPropertiesHelper(string valueText)
    {
        System.Windows.Automation.AutomationProperties.SetName(this, Label + " : " + valueText);
    }

    private static PathGeometry ArcGeometry(double fraction, double cx, double cy, double radius)
    {
        var start = HalfGaugeGeometry.PointAt(0d, cx, cy, radius);
        var end = HalfGaugeGeometry.PointAt(fraction, cx, cy, radius);

        // Une fraction de 1 trace exactement le demi-cercle (ArcSegment de 180 degres).
        var figure = new PathFigure { StartPoint = new Point(start.X, start.Y), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new ArcSegment(
            new Point(end.X, end.Y),
            new Size(radius, radius),
            0d,
            isLargeArc: false,
            SweepDirection.Clockwise,
            isStroked: true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}
