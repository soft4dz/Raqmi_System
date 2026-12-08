using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Compteur des rappels d'agenda dus (module 1.11) dans la barre latérale.
///
/// LES RAPPELS SONT CALCULÉS PAR LE SERVEUR À LA LECTURE : rien ne les « déclenche ». Un rappel
/// dû apparaît dans « Mes alertes » à la prochaine ouverture de la boîte et, ici, au prochain
/// relevé. C'est la même exception assumée à la règle « aucun minuteur » que la messagerie
/// (décision 2), avec les mêmes bornes : un DispatcherTimer de 60 s, une seule route
/// (<c>/workspace/agenda/reminders/due-count</c>, un entier), jamais pendant un appel de
/// l'opérateur, jamais deux relevés à la fois, un échec avalé sans message.
/// </summary>
public partial class MainWindow
{
    /// <summary>L'onglet de « Mon agenda ».</summary>
    private const int AgendaTabIndex = 59;

    private static readonly TimeSpan AgendaReminderInterval = TimeSpan.FromSeconds(60);

    private DispatcherTimer? agendaReminderTimer;

    private bool agendaReminderInFlight;

    private void StartAgendaReminderPolling()
    {
        StopAgendaReminderPolling();

        if (!apiClient.IsAuthenticated || !HasModulePermission(PermissionCatalog.AgendaUse))
        {
            return;
        }

        agendaReminderTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = AgendaReminderInterval
        };
        agendaReminderTimer.Tick += AgendaReminderTimer_Tick;
        agendaReminderTimer.Start();

        _ = RefreshAgendaRemindersAsync();
    }

    private void StopAgendaReminderPolling()
    {
        if (agendaReminderTimer is not null)
        {
            agendaReminderTimer.Stop();
            agendaReminderTimer.Tick -= AgendaReminderTimer_Tick;
            agendaReminderTimer = null;
        }

        ApplyAgendaReminders(0);
    }

    private async void AgendaReminderTimer_Tick(object? sender, EventArgs e) => await RefreshAgendaRemindersAsync();

    /// <summary>Un relevé hors minuteur : l'agenda l'appelle après chaque enregistrement.</summary>
    private void RequestAgendaReminderRefresh() => _ = RefreshAgendaRemindersAsync();

    private async Task RefreshAgendaRemindersAsync()
    {
        if (agendaReminderInFlight || !apiClient.IsAuthenticated || !HasModulePermission(PermissionCatalog.AgendaUse))
        {
            return;
        }

        agendaReminderInFlight = true;

        try
        {
            // Appelé aussi juste après un enregistrement de l'agenda : on attend alors que
            // l'opérateur ait la main, sans jamais chevaucher son appel.
            if (isBusy)
            {
                return;
            }

            var due = await apiClient.GetAgendaDueReminderCountAsync(ApiBaseUrlTextBox.Text);

            if (apiClient.IsAuthenticated)
            {
                ApplyAgendaReminders(due.DueReminders);
            }
        }
        catch
        {
            // Comme le compteur de la messagerie : le relevé suivant réessaiera.
        }
        finally
        {
            agendaReminderInFlight = false;
        }
    }

    private void ApplyAgendaReminders(int count)
    {
        if (count > 0)
        {
            var text = count == 1
                ? "Agenda : 1 rappel"
                : $"Agenda : {count.ToString(CultureInfo.CurrentCulture)} rappels";

            SidebarAgendaReminderButton.Content = text;
            SidebarAgendaReminderButton.ToolTip = "Ouvrir mon agenda (le détail est aussi dans « Mes alertes »)";
            System.Windows.Automation.AutomationProperties.SetName(SidebarAgendaReminderButton, text);
            SidebarAgendaReminderButton.Visibility = Visibility.Visible;
        }
        else
        {
            SidebarAgendaReminderButton.Content = null;
            SidebarAgendaReminderButton.Visibility = Visibility.Collapsed;
        }
    }

    private void SidebarAgendaReminderButton_Click(object sender, RoutedEventArgs e) =>
        NavigateToModule(AgendaTabIndex);
}
