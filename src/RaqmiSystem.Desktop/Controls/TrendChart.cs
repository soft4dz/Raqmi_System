using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Une serie du graphe : des valeurs (null = trou, jamais zero), le NOM de la couleur du theme
/// (posee par reference de ressource : elle suit la bascule clair / sombre), l'epaisseur et le
/// pointille eventuel.
/// </summary>
public sealed record TrendChartSeries(
    string Label,
    IReadOnlyList<double?> Values,
    string BrushKey,
    double Thickness = 2d,
    bool Dashed = false);

/// <summary>
/// Courbe(s) dessinee(s) avec les primitives WPF (Polyline), sans paquet de graphiques : la
/// sparkline d'une ligne du tableau directionnel, le graphe principal et ceux du detail d'unite.
///
/// - Les couleurs sont des REFERENCES de ressource (SetResourceReference) : aucune couleur en
///   dur, aucune copie de brush, la bascule de theme repeint les courbes a chaud.
/// - Une valeur null coupe la courbe (une journee sans recette validee n'est pas un zero).
/// - L'axe vertical part de zero ; <see cref="ShowAxis"/> ajoute la ligne de base, le maximum et
///   les dates extremes ; <see cref="PointTooltips"/> pose une info-bulle par abscisse.
/// Le controle ne calcule aucun chiffre metier : il met a l'echelle ce que le serveur a rendu.
/// </summary>
public sealed class TrendChart : Grid
{
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series),
        typeof(IReadOnlyList<TrendChartSeries>),
        typeof(TrendChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty PointTooltipsProperty = DependencyProperty.Register(
        nameof(PointTooltips),
        typeof(IReadOnlyList<string>),
        typeof(TrendChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty ShowAxisProperty = DependencyProperty.Register(
        nameof(ShowAxis),
        typeof(bool),
        typeof(TrendChart),
        new PropertyMetadata(false, OnChartChanged));

    public static readonly DependencyProperty StartLabelProperty = DependencyProperty.Register(
        nameof(StartLabel),
        typeof(string),
        typeof(TrendChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty EndLabelProperty = DependencyProperty.Register(
        nameof(EndLabel),
        typeof(string),
        typeof(TrendChart),
        new PropertyMetadata(null, OnChartChanged));

    public static readonly DependencyProperty ValueFormatProperty = DependencyProperty.Register(
        nameof(ValueFormat),
        typeof(string),
        typeof(TrendChart),
        new PropertyMetadata("N0", OnChartChanged));

    private readonly Canvas canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly TextBlock maxLabel = new();
    private readonly TextBlock startLabel = new();
    private readonly TextBlock endLabel = new();

    public TrendChart()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Children.Add(canvas);

        foreach (var label in new[] { maxLabel, startLabel, endLabel })
        {
            label.FontSize = 11;
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        }

        maxLabel.HorizontalAlignment = HorizontalAlignment.Left;
        maxLabel.VerticalAlignment = VerticalAlignment.Top;
        maxLabel.IsHitTestVisible = false;
        Children.Add(maxLabel);

        var axis = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        startLabel.HorizontalAlignment = HorizontalAlignment.Left;
        endLabel.HorizontalAlignment = HorizontalAlignment.Right;
        axis.Children.Add(startLabel);
        axis.Children.Add(endLabel);
        SetRow(axis, 1);
        Children.Add(axis);

        canvas.SizeChanged += (_, _) => Redraw();
    }

    private bool revealPending;

    public IReadOnlyList<TrendChartSeries>? Series
    {
        get => (IReadOnlyList<TrendChartSeries>?)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public IReadOnlyList<string>? PointTooltips
    {
        get => (IReadOnlyList<string>?)GetValue(PointTooltipsProperty);
        set => SetValue(PointTooltipsProperty, value);
    }

    public bool ShowAxis
    {
        get => (bool)GetValue(ShowAxisProperty);
        set => SetValue(ShowAxisProperty, value);
    }

    public string? StartLabel
    {
        get => (string?)GetValue(StartLabelProperty);
        set => SetValue(StartLabelProperty, value);
    }

    public string? EndLabel
    {
        get => (string?)GetValue(EndLabelProperty);
        set => SetValue(EndLabelProperty, value);
    }

    public string ValueFormat
    {
        get => (string)GetValue(ValueFormatProperty);
        set => SetValue(ValueFormatProperty, value);
    }

    private static void OnChartChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        var chart = (TrendChart)element;

        // Le trace progressif ne concerne que le graphe principal (axe affiche), pas les
        // sparklines des grilles ; il se joue a l'arrivee de nouvelles series seulement.
        if (args.Property == SeriesProperty)
        {
            chart.revealPending = Motion.IsEnabled;
        }

        chart.Redraw();
    }

    private void Redraw()
    {
        canvas.Children.Clear();

        var showAxis = ShowAxis;
        maxLabel.Visibility = showAxis ? Visibility.Visible : Visibility.Collapsed;
        startLabel.Text = showAxis ? StartLabel ?? string.Empty : string.Empty;
        endLabel.Text = showAxis ? EndLabel ?? string.Empty : string.Empty;
        startLabel.Visibility = endLabel.Visibility = showAxis ? Visibility.Visible : Visibility.Collapsed;

        var series = Series;
        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;

        if (series is null || series.Count == 0 || width <= 0 || height <= 0)
        {
            maxLabel.Text = string.Empty;
            return;
        }

        if (revealPending && showAxis)
        {
            Reveal(width, height);
        }

        revealPending = false;

        var count = series.Max(item => item.Values.Count);
        var max = series.SelectMany(item => item.Values).Where(value => value is not null).Select(value => value!.Value).DefaultIfEmpty(0d).Max();

        if (max <= 0d)
        {
            max = 1d;
        }

        var top = showAxis ? 16d : 2d;
        var bottom = 2d;
        var usable = Math.Max(1d, height - top - bottom);
        var step = count > 1 ? width / (count - 1) : 0d;

        double X(int index) => count > 1 ? index * step : width / 2d;
        double Y(double value) => top + usable - (value / max * usable);

        maxLabel.Text = showAxis ? max.ToString(ValueFormat, CultureInfo.CurrentCulture) : string.Empty;

        if (showAxis)
        {
            var baseline = new Line { X1 = 0, X2 = width, Y1 = top + usable, Y2 = top + usable, StrokeThickness = 1 };
            baseline.SetResourceReference(Shape.StrokeProperty, "PanelBorderBrush");
            canvas.Children.Add(baseline);

            var middle = new Line { X1 = 0, X2 = width, Y1 = top + usable / 2d, Y2 = top + usable / 2d, StrokeThickness = 1, StrokeDashArray = [2, 4] };
            middle.SetResourceReference(Shape.StrokeProperty, "PanelBorderBrush");
            canvas.Children.Add(middle);
        }

        foreach (var item in series)
        {
            var segment = new PointCollection();

            for (var index = 0; index < item.Values.Count; index++)
            {
                if (item.Values[index] is { } value)
                {
                    segment.Add(new Point(X(index), Y(value)));
                    continue;
                }

                AddSegment(item, segment);
                segment = new PointCollection();
            }

            AddSegment(item, segment);
        }

        // Info-bulles : une bande transparente par abscisse, toute la hauteur.
        if (PointTooltips is { Count: > 0 } tooltips)
        {
            var band = count > 1 ? step : width;

            for (var index = 0; index < Math.Min(count, tooltips.Count); index++)
            {
                var hit = new Rectangle
                {
                    Width = Math.Max(2d, band),
                    Height = height,
                    Fill = Brushes.Transparent,
                    ToolTip = tooltips[index]
                };

                Canvas.SetLeft(hit, X(index) - band / 2d);
                Canvas.SetTop(hit, 0);
                canvas.Children.Add(hit);
            }
        }
    }

    /// <summary>
    /// Trace progressif de gauche a droite : une decoupe rectangulaire du canevas s'elargit de 0 a
    /// toute la largeur (0,6 s, courbe commune), puis disparait (le canevas reste borne a sa zone).
    /// </summary>
    private void Reveal(double width, double height)
    {
        var clip = new RectangleGeometry(new Rect(0d, 0d, 0d, height));
        canvas.Clip = clip;

        var animation = new System.Windows.Media.Animation.RectAnimation(
            new Rect(0d, 0d, 0d, height),
            new Rect(0d, 0d, width, height),
            new Duration(MotionPolicy.LineRevealDuration))
        {
            EasingFunction = Motion.EaseOut,
            FillBehavior = System.Windows.Media.Animation.FillBehavior.HoldEnd
        };
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(canvas.Clip, clip))
            {
                canvas.Clip = null;
            }
        };

        clip.BeginAnimation(RectangleGeometry.RectProperty, animation);
    }

    private void AddSegment(TrendChartSeries item, PointCollection points)
    {
        if (points.Count == 0)
        {
            return;
        }

        if (points.Count == 1)
        {
            // Un point isole reste visible : un petit disque plutot qu'une ligne de longueur nulle.
            var dot = new Ellipse { Width = item.Thickness + 3, Height = item.Thickness + 3, IsHitTestVisible = false };
            dot.SetResourceReference(Shape.FillProperty, item.BrushKey);
            Canvas.SetLeft(dot, points[0].X - dot.Width / 2d);
            Canvas.SetTop(dot, points[0].Y - dot.Height / 2d);
            canvas.Children.Add(dot);
            return;
        }

        var line = new Polyline
        {
            Points = points,
            StrokeThickness = item.Thickness,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };

        if (item.Dashed)
        {
            line.StrokeDashArray = [3, 2];
        }

        line.SetResourceReference(Shape.StrokeProperty, item.BrushKey);
        canvas.Children.Add(line);
    }
}
