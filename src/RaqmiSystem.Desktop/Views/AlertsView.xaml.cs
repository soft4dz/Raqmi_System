using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Alertes &amp; notifications (module 25.2).
///
/// DEUX LISTES, DEUX GESTES. Une echeance s'ECARTE - elle reviendra si la cause persiste apres le
/// report ; un signalement se marque LU - il ne reviendra pas. Proposer « marquer lue » sur une
/// alerte calculee serait une promesse impossible a tenir : elle reapparaitrait au recalcul
/// suivant, et l'operateur conclurait que le bouton ne marche pas.
///
/// L'ECRAN N'INVENTE AUCUNE ALERTE. Tout vient du serveur, qui interroge les sept modules et
/// retire ce que l'appelant n'a pas le droit de lire. Une boite vide ici veut dire « rien a
/// echeance dans ce que vous pouvez voir », et le texte d'etat vide le dit.
/// </summary>
public partial class AlertsView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public AlertsView()
    {
        InitializeComponent();
        ApplyPermissions();
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        AlertsGrid.ItemsSource = null;
        NotificationsGrid.ItemsSource = null;
        PreferencesGrid.ItemsSource = null;
        SnoozePicker.SelectedDate = null;
        LeadDaysBox.Clear();
    }

    public Task LoadAsync() => Run(LoadInnerAsync);

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        IsEnabled = false;

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            IsEnabled = true;
            ApplyPermissions();
        }
    }

    private Alert? SelectedAlert() => AlertsGrid.SelectedItem as Alert;

    private NotificationResponse? SelectedNotification() =>
        NotificationsGrid.SelectedItem as NotificationResponse;

    private AlertPreferenceResponse? SelectedPreference() =>
        PreferencesGrid.SelectedItem as AlertPreferenceResponse;

    private void ApplyPermissions()
    {
        var canConfigure = context?.HasPermission(PermissionCatalog.AlertConfigure) == true;
        var alert = SelectedAlert();

        OpenSourceButton.IsEnabled = alert is not null;
        DismissButton.IsEnabled = alert is not null;
        SnoozeButton.IsEnabled = alert is not null;
        SnoozePicker.IsEnabled = alert is not null;

        MarkReadButton.IsEnabled = SelectedNotification() is { ReadAt: null };

        // REGLER LES DELAIS EST UNE DECISION DE DIRECTION : la grille reste lisible pour tous,
        // l'edition non. Baisser un delai de prevenance ferait rater des echeances a tout le
        // groupe, sans que personne comprenne pourquoi.
        PreferenceEnabledBox.IsEnabled = LeadDaysBox.IsEnabled = SavePreferenceButton.IsEnabled =
            canConfigure && SelectedPreference() is not null;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void FilterClicked(object sender, RoutedEventArgs e) => await LoadAsync();

    private void AlertSelected(object sender, SelectionChangedEventArgs e)
    {
        SelectionText.Text = SelectedAlert() is { } alert
            ? $"{alert.Title} — {alert.Detail}"
            : "Sélectionnez une échéance pour l'ouvrir ou l'écarter.";

        ApplyPermissions();
    }

    private void PreferenceSelected(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedPreference() is { } preference)
        {
            PreferenceText.Text = ModuleEnumLabels.Describe(preference.SourceKind);
            PreferenceEnabledBox.IsChecked = preference.IsEnabled;
            LeadDaysBox.Text = preference.LeadDays.ToString(CultureInfo.CurrentCulture);
        }
        else
        {
            PreferenceText.Text = "Sélectionnez une nature pour la régler.";
            LeadDaysBox.Clear();
        }

        ApplyPermissions();
    }

    private void OpenSourceClick(object sender, RoutedEventArgs e)
    {
        if (SelectedAlert() is { } alert)
        {
            context?.NavigateTo(alert.TabIndex);
        }
    }

    private async void DismissClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedAlert() is not { } alert)
        {
            return;
        }

        var inbox = await context!.ApiClient.DismissAlertAsync(context.ApiBaseUrl, alert.Key, null);
        Apply(inbox);
    });

    private async void SnoozeClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedAlert() is not { } alert)
        {
            return;
        }

        if (SnoozePicker.SelectedDate is not DateTime until)
        {
            context!.SetStatus("Choisissez la date à partir de laquelle l'alerte doit revenir.", true);
            return;
        }

        var inbox = await context!.ApiClient.DismissAlertAsync(
            context.ApiBaseUrl, alert.Key, DateOnly.FromDateTime(until));

        SnoozePicker.SelectedDate = null;
        Apply(inbox);
    });

    private async void MarkReadClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedNotification() is not { } notification)
        {
            return;
        }

        await context!.ApiClient.MarkNotificationReadAsync(context.ApiBaseUrl, notification.Id);
        await LoadInnerAsync();
    });

    private async void MarkAllReadClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        var count = await context!.ApiClient.MarkAllNotificationsReadAsync(context.ApiBaseUrl);

        context.SetStatus(
            count == 0 ? "Aucun signalement non lu." : $"{count} signalement(s) marqué(s) lu(s).", false);

        await LoadInnerAsync();
    });

    private async void SavePreferenceClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SelectedPreference() is not { } preference)
        {
            return;
        }

        if (!int.TryParse(LeadDaysBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var leadDays))
        {
            context!.SetStatus("Le délai de prévenance se compte en jours entiers.", true);
            return;
        }

        await context!.ApiClient.UpdateAlertPreferenceAsync(
            context.ApiBaseUrl, preference.SourceKind, PreferenceEnabledBox.IsChecked == true, leadDays);

        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;

        var inbox = await context!.ApiClient.GetAlertInboxAsync(
            context.ApiBaseUrl, IncludeDismissedBox.IsChecked == true, includeRead: true);

        var preferences = await context.ApiClient.GetAlertPreferencesAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        Apply(inbox);

        var selectedKind = SelectedPreference()?.SourceKind;
        PreferencesGrid.ItemsSource = preferences;
        PreferencesGrid.SelectedItem = selectedKind is null
            ? null
            : preferences.FirstOrDefault(preference => preference.SourceKind == selectedKind);
    }

    private void Apply(AlertInboxResponse inbox)
    {
        // La selection est retrouvee PAR CLE apres rechargement : les objets rendus sont neufs, et
        // sans cela l'operateur perdrait sa ligne a chaque geste.
        var selectedKey = SelectedAlert()?.Key;
        AlertsGrid.ItemsSource = inbox.Alerts;
        AlertsGrid.SelectedItem = selectedKey is null
            ? null
            : inbox.Alerts.FirstOrDefault(alert => alert.Key == selectedKey);

        var selectedNotification = SelectedNotification()?.Id;
        NotificationsGrid.ItemsSource = inbox.Notifications;
        NotificationsGrid.SelectedItem = selectedNotification is null
            ? null
            : inbox.Notifications.FirstOrDefault(notification => notification.Id == selectedNotification);

        MetricUrgentText.Text = inbox.UrgentCount.ToString(CultureInfo.CurrentCulture);
        MetricAlertText.Text = inbox.Alerts.Count.ToString(CultureInfo.CurrentCulture);
        MetricUnreadText.Text = inbox.UnreadCount.ToString(CultureInfo.CurrentCulture);

        // CE QUI EST EN RETARD EST LE SEUL CHIFFRE QUI PASSE EN ROUGE. Peindre aussi le total des
        // echeances banaliserait celui-la : il y a toujours des echeances, il ne devrait jamais y
        // avoir de retard.
        MetricUrgentText.SetResourceReference(
            StyleProperty, inbox.UrgentCount > 0 ? "MetricValueAlertText" : "MetricValueText");

        ApplyPermissions();
    }
}
