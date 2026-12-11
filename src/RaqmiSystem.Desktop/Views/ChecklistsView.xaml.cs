using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Checklists;
using RaqmiSystem.Domain.Checklists;
using RaqmiSystem.Domain.Identity;
namespace RaqmiSystem.Desktop.Views;

public partial class ChecklistsView : UserControl
{
    private ModuleViewContext? context;
    private int generation;
    public ChecklistsView() { InitializeComponent(); AnswerChoice.ItemsSource = Enum.GetValues<ChecklistAnswer>(); }
    public void Initialize(ModuleViewContext value) { context = value; SetPermissions(); }
    public void ResetState() { generation++; Templates.ItemsSource = null; Runs.ItemsSource = null; Answers.ItemsSource = null; UnitCode.Clear(); TemplateName.Clear(); TemplateItems.Clear(); Location.Clear(); Observation.Clear(); Resolution.Clear(); }
    private void SetPermissions() { var allowed = context?.HasPermission(PermissionCatalog.ChecklistsWrite) == true; StartButton.IsEnabled = CreateButton.IsEnabled = allowed; var run = Runs.SelectedItem as ChecklistRunResponse; var answer = Answers.SelectedItem as ChecklistAnswerResponse; AnswerButton.IsEnabled = allowed && run?.CompletedAt == null && answer != null && answer.ResolvedAt == null; CompleteButton.IsEnabled = allowed && run != null && run.CompletedAt == null; ResolveButton.IsEnabled = allowed && answer?.Answer == ChecklistAnswer.NonConforme && answer.ResolvedAt == null; }
    public async Task RefreshAsync() { if (context == null) return; var token = generation; var templates = await context.ApiClient.GetChecklistTemplatesAsync(context.ApiBaseUrl); if (token != generation) return; Templates.ItemsSource = templates; await Reload(); }
    private async Task Reload(Guid? selected = null) { if (context == null) return; var token = generation; var items = await context.ApiClient.GetChecklistRunsAsync(context.ApiBaseUrl); if (token != generation) return; Runs.ItemsSource = items; if (selected.HasValue) Runs.SelectedItem = items.FirstOrDefault(x => x.Id == selected); SetPermissions(); }
    private async void Refresh_Click(object sender, RoutedEventArgs e) { if (context != null) await context.RunAsync(RefreshAsync); }
    private async void Create_Click(object sender, RoutedEventArgs e) { if (context == null) return; await context.RunAsync(async () => { var items = TemplateItems.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(x => new ChecklistItemRequest(x.StartsWith('?') ? x[1..].Trim() : x, !x.StartsWith('?'))).ToArray(); await context.ApiClient.CreateChecklistTemplateAsync(context.ApiBaseUrl, new(UnitCode.Text, TemplateName.Text, items)); await RefreshAsync(); context.SetStatus("Modèle créé."); }); }
    private async void Start_Click(object sender, RoutedEventArgs e) { if (context == null) return; if (Templates.SelectedItem is not ChecklistTemplateResponse template) { context.SetStatus("Sélectionnez un modèle.", true); return; } await context.RunAsync(async () => { var run = await context.ApiClient.StartChecklistAsync(context.ApiBaseUrl, new(template.Id, Location.Text)); await Reload(run.Id); }); }
    private void Runs_SelectionChanged(object sender, SelectionChangedEventArgs e) { Answers.ItemsSource = (Runs.SelectedItem as ChecklistRunResponse)?.Answers; SetPermissions(); }
    private void Answers_SelectionChanged(object sender, SelectionChangedEventArgs e) { var answer = Answers.SelectedItem as ChecklistAnswerResponse; AnswerChoice.SelectedItem = answer?.Answer; Observation.Text = answer?.Observation ?? ""; Resolution.Text = answer?.Resolution ?? ""; SetPermissions(); }
    private async void Answer_Click(object sender, RoutedEventArgs e) { if (context == null || Runs.SelectedItem is not ChecklistRunResponse run || Answers.SelectedItem is not ChecklistAnswerResponse answer) return; if (AnswerChoice.SelectedItem is not ChecklistAnswer choice) { context.SetStatus("Sélectionnez une réponse.", true); return; } await context.RunAsync(async () => { await context.ApiClient.AnswerChecklistAsync(context.ApiBaseUrl, run.Id, answer.Id, new(choice, Observation.Text, run.Revision)); await Reload(run.Id); }); }
    private async void Resolve_Click(object sender, RoutedEventArgs e) { if (context == null || Runs.SelectedItem is not ChecklistRunResponse run || Answers.SelectedItem is not ChecklistAnswerResponse answer) return; await context.RunAsync(async () => { await context.ApiClient.ResolveChecklistAsync(context.ApiBaseUrl, run.Id, answer.Id, new(Resolution.Text, run.Revision)); await Reload(run.Id); }); }
    private async void Complete_Click(object sender, RoutedEventArgs e) { if (context == null || Runs.SelectedItem is not ChecklistRunResponse run) return; await context.RunAsync(async () => { await context.ApiClient.CompleteChecklistAsync(context.ApiBaseUrl, run.Id, new(run.Revision)); await Reload(run.Id); context.SetStatus("Contrôle clôturé. Les écarts restent suivis jusqu’à résolution."); }); }
}
