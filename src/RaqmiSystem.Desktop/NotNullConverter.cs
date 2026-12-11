using System.Globalization;
using System.Windows.Data;

namespace RaqmiSystem.Desktop;

/// <summary>
/// « Cette valeur est-elle renseignee ? », pour un declencheur XAML.
///
/// WPF n'a pas de declencheur « non nul » : un <c>DataTrigger</c> compare a une valeur, et le
/// comparer a <c>{x:Null}</c> ne donne que le cas inverse. Ce convertisseur rend un booleen, ce
/// qui permet d'ecrire la condition dans le sens ou on la lit - « il y a un extrait, donc on
/// montre le bloc ».
///
/// Instance partagee : il n'a aucun etat, et en creer une par usage encombrerait les ressources
/// de chaque ecran.
/// </summary>
public sealed class NotNullConverter : IValueConverter
{
    public static NotNullConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not null && (value is not string text || !string.IsNullOrWhiteSpace(text));

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
