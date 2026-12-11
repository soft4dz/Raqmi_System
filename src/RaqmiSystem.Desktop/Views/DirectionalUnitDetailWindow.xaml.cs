using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Desktop.Controls;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Detail d'une unite du tableau directionnel (double-clic sur la ligne). Lecture pure : les
/// chiffres sont ceux de GET /pilotage/directional-dashboard/units/{code}. « Ouvrir dans
/// Recettes » ferme la fenetre avec <see cref="OpenRevenueRequested"/> a vrai ; c'est la vue
/// appelante qui demande la navigation.
/// </summary>
public partial class DirectionalUnitDetailWindow : Window
{
    public DirectionalUnitDetailWindow(DirectionalUnitDetailResponse detail)
    {
        ArgumentNullException.ThrowIfNull(detail);

        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        Apply(detail);
    }

    public bool OpenRevenueRequested { get; private set; }

    private void Apply(DirectionalUnitDetailResponse detail)
    {
        var culture = CultureInfo.CurrentCulture;
        var date = DirectionalDashboardView.ToDateTime(detail.BusinessDate);

        Title = $"{detail.HotelUnitCode} · {detail.HotelUnitName}";
        TitleText.Text = string.Format(culture, "{0} · {1} — {2:dddd dd/MM/yyyy}", detail.HotelUnitCode, detail.HotelUnitName, date);

        var (statusText, background, foreground) = detail.EntryState switch
        {
            DirectionalEntryState.Draft => ("Brouillon", "StatusDraftBackgroundBrush", "StatusDraftForegroundBrush"),
            DirectionalEntryState.Submitted => ("Soumise — à valider", "StatusSubmittedBackgroundBrush", "StatusSubmittedForegroundBrush"),
            DirectionalEntryState.Validated => ("Validée", "StatusValidatedBackgroundBrush", "StatusValidatedForegroundBrush"),
            DirectionalEntryState.Rejected => ("Rejetée", "StatusRejectedBackgroundBrush", "StatusRejectedForegroundBrush"),
            _ => ("Non saisie", "StatusRejectedBackgroundBrush", "StatusRejectedForegroundBrush")
        };

        StatusText.Text = statusText;
        StatusPill.SetResourceReference(Border.BackgroundProperty, background);
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, foreground);
        EntryTotalText.Text = detail.EntryTotal is null
            ? string.Empty
            : string.Format(culture, "Total saisi : {0:N2}", detail.EntryTotal.Value);

        if (!string.IsNullOrWhiteSpace(detail.RejectionReason))
        {
            RejectionText.Text = "Motif du rejet : " + detail.RejectionReason;
            RejectionText.Visibility = Visibility.Visible;
        }

        CategoriesItemsControl.ItemsSource = detail.Categories
            .Select(category => new CategoryDisplay(category.CategoryLabel, category.Amount.ToString("N2", culture)))
            .ToArray();
        NoCategoryText.Visibility = detail.Categories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        OccupancyText.Text = detail.OccupancyRatePercent is null ? "—" : string.Format(culture, "{0:N1} %", detail.OccupancyRatePercent.Value);
        AdrText.Text = DirectionalDashboardView.FormatAmount(detail.Adr);
        RevParText.Text = DirectionalDashboardView.FormatAmount(detail.RevPar);
        KpiPanel.ToolTip = detail.Notes.Count == 0 ? null : string.Join(Environment.NewLine, detail.Notes);

        var series = detail.Series.ToArray();
        var start = series.Length == 0 ? null : DirectionalDashboardView.ToDateTime(series[0].Date).ToString("dd/MM", culture);
        var end = series.Length == 0 ? null : DirectionalDashboardView.ToDateTime(series[^1].Date).ToString("dd/MM", culture);

        RevenueChart.Series =
        [
            new TrendChartSeries("CA validé", series.Select(point => DirectionalDashboardView.ToDouble(point.ValidatedRevenue)).ToArray(), "AccentActionBrush", 2.5d)
        ];
        RevenueChart.PointTooltips = series
            .Select(point => string.Format(culture, "{0:dd/MM/yyyy} : {1}", DirectionalDashboardView.ToDateTime(point.Date), DirectionalDashboardView.FormatAmount(point.ValidatedRevenue)))
            .ToArray();
        RevenueChart.StartLabel = start;
        RevenueChart.EndLabel = end;

        OccupancyChart.Series =
        [
            new TrendChartSeries("Occupation", series.Select(point => DirectionalDashboardView.ToDouble(point.OccupancyRatePercent)).ToArray(), "StatusValidatedForegroundBrush", 2d)
        ];
        OccupancyChart.PointTooltips = series
            .Select(point => string.Format(
                culture,
                "{0:dd/MM/yyyy} : {1}",
                DirectionalDashboardView.ToDateTime(point.Date),
                point.OccupancyRatePercent is null ? "—" : string.Format(culture, "{0:N1} %", point.OccupancyRatePercent.Value)))
            .ToArray();
        OccupancyChart.StartLabel = start;
        OccupancyChart.EndLabel = end;
    }

    private void OpenRevenueButton_Click(object sender, RoutedEventArgs e)
    {
        OpenRevenueRequested = true;
        DialogResult = true;
    }

    private sealed record CategoryDisplay(string Label, string AmountText);
}
