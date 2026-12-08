using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Anomalies;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Journal des anomalies (module 22.6).
///
/// L'ECRAN REPREND LA BOUCLE DU SERVEUR AU LIEU DE LA CONTOURNER. « Déclarer corrigée » s'eteint
/// des que la ligne est corrigee ou fermee ; « Constater et cloturer » ne s'allume QUE sur une
/// anomalie corrigee, parce que cloturer ce que personne n'a repare reviendrait a la faire
/// disparaitre.
///
/// LES DEUX GESTES SONT PORTES PAR DEUX CLES DISTINCTES et non par un refus : dans un
/// etablissement de dix salaries, empecher la meme personne de corriger puis de constater serait
/// ingerable - et un garde qu'on contourne en se pretant un compte est pire que pas de garde. La
/// separation se lit dans les colonnes « Corrigee par » et « Cloturee par ».
/// </summary>
public partial class AnomalyView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public AnomalyView()
    {
        InitializeComponent();
        SourceBox.ItemsSource = EnumOption<AnomalySource>.All;
        SeverityBox.ItemsSource = EnumOption<AnomalySeverity>.All;
        SourceBox.SelectedIndex = 1;
        SeverityBox.SelectedIndex = 0;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        Attachments.Initialize(value);
        ApplyPermissions();
    }

    public void ResetState()
    {
        Attachments.ResetState();
        generation++;
        AnomaliesGrid.ItemsSource = null;
        ClearForm();
        AssigneeBox.Clear();
        NoteBox.Clear();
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

    /// <summary>
    /// Confort d'interface : le serveur refuse de toute facon. L'etat de la ligne selectionnee
    /// eteint en plus ce qu'il refuserait - un bouton allume qui repond 400 est une promesse
    /// rompue.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.AnomalyManage) == true;
        var close = context?.HasPermission(PermissionCatalog.AnomalyClose) == true;
        var selected = AnomaliesGrid.SelectedItem as AnomalyReportResponse;

        var open = selected is { Status: AnomalyStatus.Declaree or AnomalyStatus.Affectee };
        var corrected = selected?.Status == AnomalyStatus.Corrigee;
        var live = open || corrected;

        DeclareFormPanel.IsEnabled = manage;
        AssigneeBox.IsEnabled = AssignButton.IsEnabled = manage && live;
        CorrectButton.IsEnabled = manage && open;
        CloseButton.IsEnabled = close && corrected;
        DismissButton.IsEnabled = close && live;
        NoteBox.IsEnabled = (manage || close) && live;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private void AnomalySelected(object sender, SelectionChangedEventArgs e)
    {
        // Le panneau suit la ligne selectionnee. Appel non attendu a dessein : le
        // gestionnaire de selection est synchrone, et le panneau gere lui-meme ses
        // erreurs via context.RunAsync - une exception n'y remonterait nulle part.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.Anomaly,
            (AnomaliesGrid.SelectedItem as AnomalyReportResponse)?.Id);

        SelectionHeaderText.Text = AnomaliesGrid.SelectedItem is AnomalyReportResponse anomaly
            ? $"TRAITER {anomaly.Reference} — {anomaly.Title.ToUpperInvariant()}"
            : "TRAITER L'ANOMALIE SÉLECTIONNÉE";

        ApplyPermissions();
    }

    private async void DeclareClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SourceBox.SelectedItem is not EnumOption<AnomalySource> source
            || SeverityBox.SelectedItem is not EnumOption<AnomalySeverity> severity)
        {
            context!.SetStatus("Choisissez une origine et une gravité.", true);
            return;
        }

        await context!.ApiClient.CreateAnomalyAsync(
            context.ApiBaseUrl,
            new CreateAnomalyRequest(
                UnitBox.Text,
                TitleBox.Text,
                DescriptionBox.Text,
                source.Value,
                severity.Value,
                NullIfBlank(LocationBox.Text),
                DuePicker.SelectedDate is DateTime due ? DateOnly.FromDateTime(due) : null,
                NullIfBlank(SourceReferenceBox.Text)));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void AssignClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var anomaly))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(AssigneeBox.Text))
        {
            context!.SetStatus("Indiquez à qui l'anomalie est confiée.", true);
            return;
        }

        await context!.ApiClient.AssignAnomalyAsync(
            context.ApiBaseUrl, anomaly.Id, new AssignAnomalyRequest(AssigneeBox.Text));

        AssigneeBox.Clear();
        await LoadInnerAsync();
    });

    private async void CorrectClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var anomaly) || !TryNote("Dites ce qui a été fait pour corriger."))
        {
            return;
        }

        await context!.ApiClient.CorrectAnomalyAsync(
            context.ApiBaseUrl, anomaly.Id, new CorrectAnomalyRequest(NoteBox.Text));

        NoteBox.Clear();
        await LoadInnerAsync();
    });

    private async void CloseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var anomaly) || !TryNote("Dites ce qui a été constaté avant de clôturer."))
        {
            return;
        }

        await context!.ApiClient.CloseAnomalyAsync(
            context.ApiBaseUrl, anomaly.Id, new CloseAnomalyRequest(NoteBox.Text));

        NoteBox.Clear();
        await LoadInnerAsync();
    });

    private async void DismissClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var anomaly) || !TryNote("Le motif est obligatoire pour classer sans suite."))
        {
            return;
        }

        await context!.ApiClient.DismissAnomalyAsync(
            context.ApiBaseUrl, anomaly.Id, new DismissAnomalyRequest(NoteBox.Text));

        NoteBox.Clear();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var anomalies = await context!.ApiClient.GetAnomaliesAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        // La selection est retrouvee PAR IDENTIFIANT apres rechargement : les objets rendus sont
        // neufs, et sans cela l'operateur perdrait sa ligne a chaque action.
        var selectedId = (AnomaliesGrid.SelectedItem as AnomalyReportResponse)?.Id;
        AnomaliesGrid.ItemsSource = anomalies;
        AnomaliesGrid.SelectedItem = selectedId is null
            ? null
            : anomalies.FirstOrDefault(anomaly => anomaly.Id == selectedId);

        // Le bandeau compte ce que la grille montre, jamais une autre population.
        var open = anomalies.Count(anomaly =>
            anomaly.Status is AnomalyStatus.Declaree or AnomalyStatus.Affectee or AnomalyStatus.Corrigee);
        var late = anomalies.Count(anomaly => anomaly.IsLate);

        MetricOpenText.Text = open.ToString(CultureInfo.CurrentCulture);
        MetricCriticalText.Text = anomalies
            .Count(anomaly => anomaly.Severity == AnomalySeverity.Critique && anomaly.Status != AnomalyStatus.Cloturee
                && anomaly.Status != AnomalyStatus.SansSuite)
            .ToString(CultureInfo.CurrentCulture);
        MetricLateText.Text = late.ToString(CultureInfo.CurrentCulture);
        MetricToCloseText.Text = anomalies
            .Count(anomaly => anomaly.Status == AnomalyStatus.Corrigee)
            .ToString(CultureInfo.CurrentCulture);

        MetricLateText.SetResourceReference(
            StyleProperty, late > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private bool TrySelected(out AnomalyReportResponse anomaly)
    {
        if (AnomaliesGrid.SelectedItem is AnomalyReportResponse selected)
        {
            anomaly = selected;
            return true;
        }

        context!.SetStatus("Sélectionnez une anomalie dans la file.", true);
        anomaly = null!;

        return false;
    }

    private bool TryNote(string message)
    {
        if (!string.IsNullOrWhiteSpace(NoteBox.Text))
        {
            return true;
        }

        context!.SetStatus(message, true);

        return false;
    }

    private void ClearForm()
    {
        UnitBox.Clear();
        TitleBox.Clear();
        DescriptionBox.Clear();
        LocationBox.Clear();
        SourceReferenceBox.Clear();
        DuePicker.SelectedDate = null;
        SourceBox.SelectedIndex = 1;
        SeverityBox.SelectedIndex = 0;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
