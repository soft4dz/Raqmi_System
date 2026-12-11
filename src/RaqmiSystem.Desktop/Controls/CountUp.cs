using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace RaqmiSystem.Desktop.Controls;

/// <summary>
/// Comportement attache « compteur » d'un TextBlock de chiffre-cle : a chaque NOUVELLE valeur
/// liee (<see cref="ValueProperty"/>), le texte monte de zero a la valeur vraie en 0,7 s, chaque
/// etape mise en forme comme le texte final ; a la fin, le texte final exact. Un tiret ne s'anime
/// jamais ; sans animation (systeme ou <see cref="Motion.Override"/>), le texte final s'ecrit
/// directement. Le changement de theme et le redimensionnement ne touchent pas la valeur liee :
/// ils ne rejouent rien.
///
/// Utilisation : <c>controls:CountUp.Value="{Binding ValueCountUp}"</c> a la place de Text.
/// </summary>
public static class CountUp
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value",
        typeof(CountUpValue),
        typeof(CountUp),
        new PropertyMetadata(null, OnValueChanged));

    // Progression lineaire 0 -> 1 animee ; la courbe est appliquee par CountUpFormatter.
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.RegisterAttached(
        "Progress",
        typeof(double),
        typeof(CountUp),
        new PropertyMetadata(1d, OnProgressChanged));

    public static CountUpValue? GetValue(DependencyObject element) => (CountUpValue?)element.GetValue(ValueProperty);

    public static void SetValue(DependencyObject element, CountUpValue? value) => element.SetValue(ValueProperty, value);

    private static void OnValueChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is not TextBlock text)
        {
            return;
        }

        // Arrete l'animation precedente (nouvelle valeur pendant un compteur en cours).
        text.BeginAnimation(ProgressProperty, null);

        if (args.NewValue is not CountUpValue value)
        {
            text.Text = string.Empty;
            return;
        }

        if (value.Value is null || !Motion.IsEnabled)
        {
            text.SetValue(ProgressProperty, 1d);
            text.Text = value.FinalText;
            return;
        }

        text.Text = CountUpFormatter.TextAt(value, 0d);

        // Animation lineaire : la courbe est celle de MotionPolicy.EaseOut (meme formule que CubicEase).
        var animation = new DoubleAnimation(0d, 1d, new Duration(MotionPolicy.CountUpDuration))
        {
            FillBehavior = FillBehavior.Stop
        };
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(GetValue(text), value))
            {
                text.SetValue(ProgressProperty, 1d);
                text.Text = value.FinalText;
            }
        };

        text.BeginAnimation(ProgressProperty, animation);
    }

    private static void OnProgressChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is TextBlock text && GetValue(text) is { } value)
        {
            text.Text = CountUpFormatter.TextAt(value, (double)args.NewValue);
        }
    }
}

/// <summary>Le genre d'entree d'un element decoratif (barre de progression, cellule de carte).</summary>
public enum RevealMode
{
    None = 0,

    /// <summary>La largeur croit de 0 a sa valeur (barre de progression), depuis la gauche.</summary>
    GrowX = 1,

    /// <summary>Apparition en fondu.</summary>
    FadeIn = 2
}

/// <summary>
/// Comportement attache d'entree des elements decoratifs : joue UNE fois quand l'element est
/// charge (un element est cree a chaque nouvelle donnee : c'est l'arrivee des donnees qui le
/// declenche), jamais au changement de theme ni au redimensionnement. Sans animation, rien.
/// </summary>
public static class Reveal
{
    public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached(
        "Mode",
        typeof(RevealMode),
        typeof(Reveal),
        new PropertyMetadata(RevealMode.None, OnModeChanged));

    /// <summary>Decalage de depart, en millisecondes (cellules successives d'une carte).</summary>
    public static readonly DependencyProperty DelayProperty = DependencyProperty.RegisterAttached(
        "Delay",
        typeof(double),
        typeof(Reveal),
        new PropertyMetadata(0d));

    public static RevealMode GetMode(DependencyObject element) => (RevealMode)element.GetValue(ModeProperty);

    public static void SetMode(DependencyObject element, RevealMode value) => element.SetValue(ModeProperty, value);

    public static double GetDelay(DependencyObject element) => (double)element.GetValue(DelayProperty);

    public static void SetDelay(DependencyObject element, double value) => element.SetValue(DelayProperty, value);

    private static void OnModeChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element is FrameworkElement framework && (RevealMode)args.NewValue != RevealMode.None)
        {
            framework.Loaded -= OnLoaded;
            framework.Loaded += OnLoaded;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;

        // Une seule fois par element : un rechargement visuel (onglet, expandeur) ne rejoue rien.
        element.Loaded -= OnLoaded;

        if (!Motion.IsEnabled)
        {
            return;
        }

        var delay = TimeSpan.FromMilliseconds(Math.Max(0d, GetDelay(element)));

        switch (GetMode(element))
        {
            case RevealMode.GrowX:
                var scale = new System.Windows.Media.ScaleTransform(0d, 1d);
                element.RenderTransformOrigin = new Point(0d, 0.5d);
                element.RenderTransform = scale;
                var grow = Motion.Animation(0d, 1d, MotionPolicy.FillDuration, delay);
                grow.FillBehavior = FillBehavior.HoldEnd;
                grow.Completed += (_, _) => element.RenderTransform = System.Windows.Media.Transform.Identity;
                scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, grow);
                break;

            case RevealMode.FadeIn:
                // Invisible pendant le decalage, puis fondu ; l'opacite de base revient a 1 a la fin.
                var opacity = element.Opacity;
                element.Opacity = 0d;
                var fade = Motion.Animation(0d, opacity, MotionPolicy.FadeDuration, delay);
                fade.FillBehavior = FillBehavior.HoldEnd;
                fade.Completed += (_, _) =>
                {
                    element.Opacity = opacity;
                    element.BeginAnimation(UIElement.OpacityProperty, null);
                };
                element.BeginAnimation(UIElement.OpacityProperty, fade);
                break;
        }
    }
}
