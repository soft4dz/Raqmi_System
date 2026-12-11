using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using RaqmiSystem.Application.Messaging;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop;

/// <summary>
/// Compteur de la messagerie interne (module 1.10) dans la barre latérale et dans « Mon espace ».
///
/// EXCEPTION ASSUMÉE À LA RÈGLE « AUCUN MINUTEUR » (décision 2 du cahier des charges de Mon
/// espace, validée le 8 décembre 2026). Elle est bornée pour ne rien casser de ce que la règle
/// protégeait :
/// <list type="bullet">
///   <item>un DispatcherTimer, donc le fil de l'interface : le client API reste appelé d'un seul
///         fil, comme partout ailleurs ;</item>
///   <item>une seule route, <c>/messaging/unread-count</c> - deux entiers, aucun texte ;</item>
///   <item>jamais pendant un appel de l'opérateur (<c>isBusy</c>), jamais deux relevés à la fois,
///         jamais hors session ;</item>
///   <item>un échec est avalé sans message : le compteur garde sa dernière valeur. Un compteur en
///         retard d'une minute est un désagrément ; une erreur toutes les 60 s pendant une coupure
///         réseau serait une nuisance.</item>
/// </list>
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan MessagingUnreadInterval = TimeSpan.FromSeconds(60);

    private DispatcherTimer? messagingUnreadTimer;

    private bool messagingUnreadInFlight;

    private void StartMessagingUnreadPolling()
    {
        StopMessagingUnreadPolling();

        if (!apiClient.IsAuthenticated || !HasModulePermission(PermissionCatalog.MessagingUse))
        {
            return;
        }

        messagingUnreadTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = MessagingUnreadInterval
        };
        messagingUnreadTimer.Tick += MessagingUnreadTimer_Tick;
        messagingUnreadTimer.Start();

        _ = RefreshMessagingUnreadAsync();
    }

    private void StopMessagingUnreadPolling()
    {
        if (messagingUnreadTimer is not null)
        {
            messagingUnreadTimer.Stop();
            messagingUnreadTimer.Tick -= MessagingUnreadTimer_Tick;
            messagingUnreadTimer = null;
        }

        ApplyMessagingUnread(null);
    }

    private async void MessagingUnreadTimer_Tick(object? sender, EventArgs e) => await RefreshMessagingUnreadAsync();

    private async Task RefreshMessagingUnreadAsync()
    {
        if (messagingUnreadInFlight || isBusy || !apiClient.IsAuthenticated)
        {
            return;
        }

        messagingUnreadInFlight = true;

        try
        {
            var unread = await apiClient.GetMessagingUnreadCountAsync(ApiBaseUrlTextBox.Text);

            // La session a pu se fermer pendant l'appel : on n'affiche pas le compteur d'un
            // compte qui n'est plus connecté.
            if (apiClient.IsAuthenticated)
            {
                ApplyMessagingUnread(unread);
            }
        }
        catch
        {
            // Voir le commentaire de la classe : le relevé suivant réessaiera.
        }
        finally
        {
            messagingUnreadInFlight = false;
        }
    }

    /// <summary>
    /// Affiche le compteur dans la barre latérale (seulement quand des messages attendent) et
    /// dans « Mon espace ». Appelé par le minuteur et par la messagerie quand un fil est lu.
    /// </summary>
    private void ApplyMessagingUnread(MessagingUnreadCountResponse? unread)
    {
        var count = unread?.UnreadMessages ?? 0;

        if (count > 0)
        {
            var text = count == 1
                ? "Messagerie : 1 message non lu"
                : $"Messagerie : {count.ToString(CultureInfo.CurrentCulture)} messages non lus";

            SidebarMessagingUnreadButton.Content = text;
            SidebarMessagingUnreadButton.ToolTip = "Ouvrir la messagerie interne";
            System.Windows.Automation.AutomationProperties.SetName(SidebarMessagingUnreadButton, text);
            SidebarMessagingUnreadButton.Visibility = Visibility.Visible;
        }
        else
        {
            SidebarMessagingUnreadButton.Content = null;
            SidebarMessagingUnreadButton.Visibility = Visibility.Collapsed;
        }

        WorkspaceView.ShowMessagingUnread(unread);
    }

    private void SidebarMessagingUnreadButton_Click(object sender, RoutedEventArgs e) =>
        NavigateToModule(MessagingLaunch.TabIndex);
}
