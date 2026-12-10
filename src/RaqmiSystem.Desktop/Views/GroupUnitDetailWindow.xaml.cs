using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using RaqmiSystem.Application.Pilotage;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Detail d'une unite du tableau du PDG (double-clic sur le classement). Lecture pure : les
/// chiffres sont ceux de GET /pilotage/group-dashboard/v2/units/{code}, avec les memes droits
/// (sections retenues) que l'onglet.
/// </summary>
public partial class GroupUnitDetailWindow : Window
{
    public GroupUnitDetailWindow(GroupOverviewResponse detail, string hotelUnitName)
    {
        ArgumentNullException.ThrowIfNull(detail);

        InitializeComponent();
        Language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        Apply(detail, hotelUnitName);
    }

    private void Apply(GroupOverviewResponse detail, string hotelUnitName)
    {
        var culture = CultureInfo.CurrentCulture;
        var code = detail.HotelUnitCode ?? string.Empty;

        Title = $"{code} · {hotelUnitName}";
        TitleText.Text = Title;
        PeriodText.Text = string.Format(
            culture,
            "Du {0:dd/MM/yyyy} au {1:dd/MM/yyyy}{2} · N-1 du {3:dd/MM/yyyy} au {4:dd/MM/yyyy}.",
            GroupDashboardView.ToDateTime(detail.From),
            GroupDashboardView.ToDateTime(detail.To),
            detail.InProgress ? string.Format(culture, ", lue jusqu'au {0:dd/MM/yyyy}", GroupDashboardView.ToDateTime(detail.AnalysisTo)) : string.Empty,
            GroupDashboardView.ToDateTime(detail.PreviousYearFrom),
            GroupDashboardView.ToDateTime(detail.PreviousYearTo));

        if (detail.Alerts.Count > 0)
        {
            AlertsText.Text = string.Join(
                Environment.NewLine,
                detail.Alerts.Select(alert => GroupAlertDisplay.ToFrench(alert.Type) + " — " + alert.Message));
            AlertsText.Visibility = Visibility.Visible;
        }

        GroupDashboardView.ApplyMonthlyCharts(detail, RevenueChart, OccupancyChart);
        RevenueChartTitle.Text = string.Format(culture, "CA validé par mois — {0}", detail.Charts.Year);
        OccupancyChartTitle.Text = string.Format(culture, "Taux d'occupation par mois — {0}", detail.Charts.Year);
        SectionsPanel.Apply(detail);
    }
}
