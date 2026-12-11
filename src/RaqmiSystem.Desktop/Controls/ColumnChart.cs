using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Une serie d'histogramme : une valeur par categorie (null = pas de barre, jamais zero) et le
/// NOM de la couleur du theme, posee par reference de ressource.
/// </summary>
public sealed record ColumnChartSeries(string Label, IReadOnlyList<double?> Values, string BrushKey);

/// <summary>
/// Histogramme groupe dessine avec les primitives WPF (Rectangle, Line), sans paquet de
/// graphiques : le CA validé de chaque mois face a N-1, l'objectif budgete en trait horizontal.
///
/// - <see cref="Series"/> : les barres, cote a cote dans chaque categorie ;
/// - <see cref="Markers"/> : un trait horizontal par categorie (l'objectif), en pointille ;
/// - <see cref="Categories"/> : les libelles sous l'axe ; <see cref="PointTooltips"/> une
///   info-bulle par categorie.
/// Couleurs par reference de ressource (la bascule de theme repeint a chaud). Le controle ne
/// calcule aucun chiffre metier : il met a l'echelle ce que le serveur a rendu, axe depuis zero.
/// </summary>
public sealed class ColumnChart : Grid
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series),
        typeof(IReadOnlyList<ColumnChartSeries>),
        typeof(ColumnChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty MarkersProperty = DependencyProperty.Register(
        nameof(Markers),
        typeof(ColumnChartSeries),
        typeof(ColumnChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty CategoriesProperty = DependencyProperty.Register(
        nameof(Categories),
        typeof(IReadOnlyList<string>),
        typeof(ColumnChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty PointTooltipsProperty = DependencyProperty.Register(
        nameof(PointTooltips),
        typeof(IReadOnlyList<string>),
        typeof(ColumnChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat),
        typeof(string),
        typeof(ColumnChart),
        new PropertyMetadata("N0", OnChartChanged));

    private readonly Canvas canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly TextBlock maxLabel = new();
    private readonly UniformGrid axis = new() { Rows = 1, Margin = new Thickness(0, 4, 0, 0) };

    // Les barres croissent a l'ARRIVEE de nouvelles donnees (Series), pas au redimensionnement
    // ni au changement de theme : le drapeau est pose par le changement de propriete et consomme
    // par le premier dessin effectif.
    private bool growPending;

    public ColumnChart()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Children.Add(canvas);

        maxLabel.FontSize = 11;
        maxLabel.HorizontalAlignment = HorizontalAlignment.Left;
        maxLabel.VerticalAlignment = VerticalAlignment.Top;
        maxLabel.IsHitTestVisible = false;
        maxLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Children.Add(maxLabel);

        SetRow(axis, 1);
        Children.Add(axis);

        canvas.SizeChanged += (_, _) => Redraw();
    }

    public IReadOnlyList<ColumnChartSeries>? Series
    {
        get => (IReadOnlyList<ColumnChartSeries>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public ColumnChartSeries? Markers
    {
        get => (ColumnChartSeries?)GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    public IReadOnlyList<string>? Categories
    {
        get => (IReadOnlyList<string>?)GetValue(CategoriesProperty);
        set => SetValue(CategoriesProperty, value);
    }

    public IReadOnlyList<string>? PointTooltips
    {
        get => (IReadOnlyList<string>?)GetValue(PointTooltipsProperty);
        set => SetValue(PointTooltipsProperty, value);
    }

    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    private static void OnChartChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        var chart = (ColumnChart)element;

        if (args.Property == SeriesProperty)
        {
            chart.growPending = Motion.IsEnabled;
        }

        chart.Redraw();
    }

    private void Redraw()
    {
        canvas.Children.Clear();
        axis.Children.Clear();

        var series = Series ?? [];
        var markers = Markers;
        var categories = Categories ?? [];
        var count = Math.Max(categories.Count, series.Select(item => item.Values.Count).DefaultIfEmpty(0).Max());

        foreach (var category in categories)
        {
            var label = new TextBlock
            {
                Text = category,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            axis.Children.Add(label);
        }

        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;

        if (count == 0 || width <= 0 || height <= 0)
        {
            maxLabel.Text = string.Empty;
            return;
        }

        var values = series.SelectMany(item => item.Values)
            .Concat(markers?.Values ?? [])
            .Where(value => value is not null)
            .Select(value => value!.Value);
        var max = values.DefaultIfEmpty(0d).Max();

        if (max <= 0d)
        {
            max = 1d;
        }

        const double top = 16d;
        var usable = Math.Max(1d, height - top - 1d);
        var band = width / count;
        var groupWidth = band * 0.72d;
        var barWidth = series.Count == 0 ? 0d : groupWidth / series.Count;

        double Y(double value) => top + usable - (value / max * usable);

        maxLabel.Text = max.ToString(ValueFormat, CultureInfo.CurrentCulture);

        var grow = growPending;
        growPending = false;

        var baseline = new Line { X1 = 0, X2 = width, Y1 = top + usable, Y2 = top + usable, StrokeThickness = 1 };
        baseline.SetResourceReference(Shape.StrokeProperty, "PanelBorderBrush");
        canvas.Children.Add(baseline);

        var middle = new Line { X1 = 0, X2 = width, Y1 = top + usable / 2d, Y2 = top + usable / 2d, StrokeThickness = 1, StrokeDashArray = [2, 4] };
        middle.SetResourceReference(Shape.StrokeProperty, "PanelBorderBrush");
        canvas.Children.Add(middle);

        for (var index = 0; index < count; index++)
        {
            var left = index * band + (band - groupWidth) / 2d;

            for (var serie = 0; serie < series.Count; serie++)
            {
                if (index >= series[serie].Values.Count || series[serie].Values[index] is not { } value || value <= 0d)
                {
                    continue;
                }

                var bar = new Rectangle
                {
                    Width = Math.Max(1d, barWidth - 1.5d),
                    Height = Math.Max(1d, top + usable - Y(value)),
                    RadiusX = 2,
                    RadiusY = 2,
                    IsHitTestVisible = false
                };
                bar.SetResourceReference(Shape.FillProperty, series[serie].BrushKey);

                if (grow)
                {
                    // Croissance depuis la ligne de base, 25 ms de decalage entre barres.
                    var scale = new ScaleTransform(1d, 0d);
                    bar.RenderTransformOrigin = new Point(0.5d, 1d);
                    bar.RenderTransform = scale;
                    var animation = Motion.Animation(0d, 1d, MotionPolicy.BarGrowDuration, MotionPolicy.StaggerFor(index));
                    animation.FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd;
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
                }

                Canvas.SetLeft(bar, left + serie * barWidth);
                Canvas.SetTop(bar, Y(value));
                canvas.Children.Add(bar);
            }

            if (markers is not null && index < markers.Values.Count && markers.Values[index] is { } target)
            {
                var marker = new Line
                {
                    X1 = left - 2d,
                    X2 = left + groupWidth + 2d,
                    Y1 = Y(target),
                    Y2 = Y(target),
                    StrokeThickness = 2,
                    StrokeDashArray = [2, 1],
                    IsHitTestVisible = false
                };
                marker.SetResourceReference(Shape.StrokeProperty, markers.BrushKey);
                canvas.Children.Add(marker);
            }

            if (PointTooltips is { } tooltips && index < tooltips.Count)
            {
                var hit = new Rectangle { Width = band, Height = height, Fill = Brushes.Transparent, ToolTip = tooltips[index] };
                Canvas.SetLeft(hit, index * band);
                Canvas.SetTop(hit, 0);
                canvas.Children.Add(hit);
            }
        }
    }
}
