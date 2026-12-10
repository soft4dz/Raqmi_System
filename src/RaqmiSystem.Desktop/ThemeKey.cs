using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Shapes;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Couleur du theme choisie par une LIAISON de donnees, et qui suit malgre tout la bascule
/// clair / sombre.
///
/// Le probleme. Une ligne d'affichage qui porte un <c>Brush</c> (couleur d'un indicateur,
/// d'une legende) le porte tel qu'il etait au moment du chargement : la liaison
/// <c>Foreground="{Binding HealthBrush}"</c> pose une VALEUR, et cette valeur ne change
/// pas quand <see cref="ThemeManager"/> remplace l'entree du dictionnaire. L'ecran garde
/// alors les couleurs claires sur un fond devenu sombre.
///
/// La reponse. La ligne porte le NOM de la couleur du theme, jamais la couleur ; cette
/// propriete attachee le recoit et pose sur l'element une reference de ressource
/// (<c>SetResourceReference</c>), qui est exactement ce que fait <c>{DynamicResource}</c>
/// en XAML. Usage :
/// <code>&lt;TextBlock local:ThemeKey.Foreground="{Binding HealthBrushKey}" /&gt;</code>
/// ou, dans un style : <c>&lt;Setter Property="local:ThemeKey.Foreground" Value="{Binding …}" /&gt;</c>.
///
/// Une clef vide efface la couleur posee : l'element retombe sur son style.
/// </summary>
public static class ThemeKey
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.RegisterAttached(
        "Background",
        typeof(string),
        typeof(ThemeKey),
        new PropertyMetadata(null, (element, change) => Apply(element, BackgroundTarget(element), change.NewValue as string)));

    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.RegisterAttached(
        "Foreground",
        typeof(string),
        typeof(ThemeKey),
        new PropertyMetadata(null, (element, change) => Apply(element, ForegroundTarget(element), change.NewValue as string)));

    public static string? GetBackground(DependencyObject element) => (string?)element.GetValue(BackgroundProperty);

    public static void SetBackground(DependencyObject element, string? value) => element.SetValue(BackgroundProperty, value);

    public static string? GetForeground(DependencyObject element) => (string?)element.GetValue(ForegroundProperty);

    public static void SetForeground(DependencyObject element, string? value) => element.SetValue(ForegroundProperty, value);

    private static DependencyProperty? BackgroundTarget(DependencyObject element) => element switch
    {
        Border => Border.BackgroundProperty,
        Panel => Panel.BackgroundProperty,
        Control => Control.BackgroundProperty,
        TextBlock => TextBlock.BackgroundProperty,
        Shape => Shape.FillProperty,
        _ => null
    };

    private static DependencyProperty? ForegroundTarget(DependencyObject element) => element switch
    {
        TextBlock => TextBlock.ForegroundProperty,
        Control => Control.ForegroundProperty,
        TextElement => TextElement.ForegroundProperty,
        _ => null
    };

    private static void Apply(DependencyObject element, DependencyProperty? property, string? key)
    {
        if (property is null)
        {
            return;
        }

        if (string.IsNullOrEmpty(key))
        {
            element.ClearValue(property);
            return;
        }

        switch (element)
        {
            case FrameworkElement frameworkElement:
                frameworkElement.SetResourceReference(property, key);
                break;
            case FrameworkContentElement contentElement:
                contentElement.SetResourceReference(property, key);
                break;
        }
    }
}
