using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Workspace;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Mon espace (module 1.5).
///
/// AUCUN GESTE METIER ICI. L'ecran regroupe ce que six modules rangent par objet, et chaque ligne
/// mene a son ecran d'origine : dupliquer les actions creerait deux facons de traiter la meme
/// anomalie, dont une qui connaitrait moins bien les regles.
///
/// C'est aussi pourquoi il n'a ni bouton d'enregistrement, ni formulaire, ni permission
/// d'ecriture : la seule cle qu'il demande ouvre la lecture de son propre espace.
/// </summary>
public partial class WorkspaceView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public WorkspaceView() => InitializeComponent();

    public void Initialize(ModuleViewContext value) => context = value;

    public void ResetState()
    {
        generation++;
        TasksGrid.ItemsSource = null;
        RequestsGrid.ItemsSource = null;
        DocumentsGrid.ItemsSource = null;
        ActivityGrid.ItemsSource = null;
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
            ApplyState();
        }
    }

    private WorkspaceTask? Selected() => TasksGrid.SelectedItem as WorkspaceTask;

    private void ApplyState() => OpenTaskButton.IsEnabled = Selected() is not null;

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// Compteur de la messagerie interne (module 1.10), poussé par la fenêtre à chaque relevé.
    /// Nul ou à zéro, la ligne disparaît : « 0 message non lu » n'apprend rien à personne.
    /// </summary>
    public void ShowMessagingUnread(RaqmiSystem.Application.Messaging.MessagingUnreadCountResponse? unread)
    {
        var count = unread?.UnreadMessages ?? 0;

        if (count <= 0)
        {
            MessagingUnreadButton.Content = null;
            MessagingUnreadButton.Visibility = Visibility.Collapsed;
            return;
        }

        var conversations = unread!.UnreadConversations;

        MessagingUnreadButton.Content = count == 1
            ? "1 message non lu dans la messagerie interne"
            : $"{count.ToString(CultureInfo.CurrentCulture)} messages non lus dans {conversations.ToString(CultureInfo.CurrentCulture)} conversation(s)";
        MessagingUnreadButton.Visibility = Visibility.Visible;
    }

    private void MessagingUnreadClick(object sender, RoutedEventArgs e) => context?.NavigateTo(MessagingLaunch.TabIndex);

    private void TaskSelected(object sender, SelectionChangedEventArgs e)
    {
        TaskSelectionText.Text = Selected() is { } task
            ? $"{task.Reference} — {task.Title}"
            : "Cet écran regroupe, il ne remplace pas : le traitement se fait dans le module d'origine.";

        ApplyState();
    }

    private void OpenTaskClick(object sender, RoutedEventArgs e)
    {
        if (Selected() is { } task)
        {
            context?.NavigateTo(task.TabIndex);
        }
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var workspace = await context!.ApiClient.GetMyWorkspaceAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        // La selection est retrouvee PAR REFERENCE apres rechargement : les objets rendus sont
        // neufs, et sans cela l'operateur perdrait sa ligne a chaque actualisation.
        var selectedReference = Selected()?.Reference;
        TasksGrid.ItemsSource = workspace.Tasks;
        TasksGrid.SelectedItem = selectedReference is null
            ? null
            : workspace.Tasks.FirstOrDefault(task => task.Reference == selectedReference);

        RequestsGrid.ItemsSource = workspace.Requests;
        DocumentsGrid.ItemsSource = workspace.Documents;
        ActivityGrid.ItemsSource = workspace.Activity;

        TitleText.Text = "Mon espace — " + workspace.Profile.DisplayName;

        ProfileText.Text = workspace.Profile.Roles.Count == 0
            ? workspace.Profile.Email
            : $"{workspace.Profile.Email} · {string.Join(", ", workspace.Profile.Roles)}";

        // UN MOT DE PASSE A CHANGER SE DIT ICI, parce que c'est le premier ecran qu'ouvre quelqu'un
        // qui vient de se connecter - et que le laisser sans mention le ferait oublier jusqu'au
        // jour ou le compte se bloque.
        if (workspace.Profile.MustChangePassword)
        {
            ProfileText.Text += " · Votre mot de passe doit être changé.";
        }

        MetricTaskText.Text = workspace.Tasks.Count.ToString(CultureInfo.CurrentCulture);
        MetricLateText.Text = workspace.LateTaskCount.ToString(CultureInfo.CurrentCulture);
        MetricDecisionText.Text = workspace.AwaitingMyDecisionCount.ToString(CultureInfo.CurrentCulture);
        MetricScopeText.Text = workspace.Profile.UnitScope;

        // LE RETARD EST LE SEUL CHIFFRE QUI PASSE EN ROUGE. Peindre aussi le total des taches
        // banaliserait celui-la : on a toujours des taches, on ne devrait jamais avoir de retard.
        MetricLateText.SetResourceReference(
            StyleProperty, workspace.LateTaskCount > 0 ? "MetricValueAlertText" : "MetricValueText");

        ApplyState();
    }
}
