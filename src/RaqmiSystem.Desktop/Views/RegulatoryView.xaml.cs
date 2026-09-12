using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Regulatory;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Regulatory;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Veille juridique et reglementaire (module 23.6). Deux onglets : les textes suivis et les
/// echeances qu'ils creent.
///
/// L'ECRAN DIT CE QUE LE MODULE N'EST PAS. Le bandeau annonce, en toutes lettres, qu'aucun texte
/// n'est collecte automatiquement. Un exploitant qui croirait sa veille assuree par le logiciel
/// serait MOINS bien couvert avec lui que sans, et c'est le seul vrai risque du module.
///
/// Les deux regles du serveur sont reprises telles quelles dans les libelles : on qualifie AVEC un
/// motif - y compris pour dire qu'un texte ne s'applique pas - et une echeance a TOUJOURS un
/// porteur nomme.
/// </summary>
public partial class RegulatoryView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public RegulatoryView()
    {
        InitializeComponent();
        ImpactBox.ItemsSource = EnumOption<RegulatoryImpact>.All;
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
        TextsGrid.ItemsSource = null;
        DeadlinesGrid.ItemsSource = null;
        DeadlineTextBox.ItemsSource = null;
        ClearTextForm();
        ClearDeadlineForm();
        ImpactNoteBox.Clear();
        SettleNoteBox.Clear();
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
    /// Confort d'interface : le serveur refuse de toute facon. Lecture et ecriture sont separees
    /// parce que la veille se CONSULTE largement et ne se tient qu'a quelques mains.
    /// </summary>
    /// <summary>
    /// Le texte selectionne change : le panneau de pieces jointes suit. Sans ce
    /// gestionnaire, la grille n'en avait aucun - la selection ne servait qu'aux
    /// boutons, qui la relisaient au moment du clic.
    /// </summary>
    private void TextSelected(object sender, SelectionChangedEventArgs e)
    {
        // Le panneau suit la ligne selectionnee. Appel non attendu a dessein : le
        // gestionnaire de selection est synchrone, et le panneau gere lui-meme ses
        // erreurs via context.RunAsync - une exception n'y remonterait nulle part.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.RegulatoryText,
            (TextsGrid.SelectedItem as RegulatoryTextResponse)?.Id);

    }

    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.RegulatoryManage) == true;

        TextFormPanel.IsEnabled = DeadlineFormPanel.IsEnabled = manage;
        TextActionsPanel.IsEnabled = DeadlineActionsPanel.IsEnabled = manage;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// « Inclure les textes archives » change la REQUETE, pas seulement l'affichage : le serveur
    /// filtre. La cocher recharge donc, sinon elle ne fait rien tant qu'on ne clique pas
    /// « Actualiser ».
    /// </summary>
    private async void ShowArchivedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void CreateTextClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (TextPublishedPicker.SelectedDate is not DateTime published)
        {
            context!.SetStatus("La date de publication est requise.", true);
            return;
        }

        await context!.ApiClient.CreateRegulatoryTextAsync(
            context.ApiBaseUrl,
            new CreateRegulatoryTextRequest(
                TextReferenceBox.Text,
                TextTitleBox.Text,
                TextSourceBox.Text,
                DateOnly.FromDateTime(published),
                NullIfBlank(TextSummaryBox.Text),
                NullIfBlank(TextUrlBox.Text)));

        ClearTextForm();
        await LoadInnerAsync();
    });

    private async void AssessClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (TextsGrid.SelectedItem is not RegulatoryTextResponse text)
        {
            context!.SetStatus("Sélectionnez un texte à qualifier.", true);
            return;
        }

        if (ImpactBox.SelectedItem is not EnumOption<RegulatoryImpact> impact)
        {
            context!.SetStatus("Choisissez une qualification.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(ImpactNoteBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire, y compris pour écarter un texte.", true);
            return;
        }

        await context!.ApiClient.AssessRegulatoryTextAsync(
            context.ApiBaseUrl, text.Id, new AssessRegulatoryTextRequest(impact.Value, ImpactNoteBox.Text));

        ImpactNoteBox.Clear();
        await LoadInnerAsync();
    });

    private async void ArchiveClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (TextsGrid.SelectedItem is not RegulatoryTextResponse text)
        {
            context!.SetStatus("Sélectionnez un texte à archiver.", true);
            return;
        }

        await context!.ApiClient.ArchiveRegulatoryTextAsync(context.ApiBaseUrl, text.Id);
        await LoadInnerAsync();
    });

    private async void CreateDeadlineClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (DeadlineTextBox.SelectedItem is not RegulatoryTextResponse text)
        {
            context!.SetStatus("Sélectionnez le texte concerné.", true);
            return;
        }

        if (DeadlineDuePicker.SelectedDate is not DateTime due)
        {
            context!.SetStatus("La date d'échéance est requise.", true);
            return;
        }

        await context!.ApiClient.CreateComplianceDeadlineAsync(
            context.ApiBaseUrl,
            new CreateComplianceDeadlineRequest(
                text.Id,
                DeadlineLabelBox.Text,
                DateOnly.FromDateTime(due),
                DeadlineOwnerBox.Text,
                NullIfBlank(DeadlineUnitBox.Text)));

        ClearDeadlineForm();
        await LoadInnerAsync();
    });

    private async void SettleDoneClick(object sender, RoutedEventArgs e) => await SettleAsync(false);

    private async void SettleWaivedClick(object sender, RoutedEventArgs e) => await SettleAsync(true);

    private Task SettleAsync(bool waived) => Run(async () =>
    {
        if (DeadlinesGrid.SelectedItem is not ComplianceDeadlineResponse deadline)
        {
            context!.SetStatus("Sélectionnez une échéance.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(SettleNoteBox.Text))
        {
            context!.SetStatus("Le compte rendu est obligatoire pour clore une échéance.", true);
            return;
        }

        await context!.ApiClient.SettleComplianceDeadlineAsync(
            context.ApiBaseUrl,
            deadline.Id,
            new SettleComplianceDeadlineRequest(waived, DateOnly.FromDateTime(DateTime.Today), SettleNoteBox.Text));

        SettleNoteBox.Clear();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var texts = await context!.ApiClient.GetRegulatoryTextsAsync(
            context.ApiBaseUrl, ShowArchivedBox.IsChecked == true);
        var deadlines = await context.ApiClient.GetComplianceDeadlinesAsync(context.ApiBaseUrl, false);

        if (token != generation)
        {
            return;
        }

        TextsGrid.ItemsSource = texts;
        DeadlinesGrid.ItemsSource = deadlines;

        // Une echeance ne s'accroche pas a un texte archive : on ne propose que les textes vivants.
        DeadlineTextBox.ItemsSource = texts.Where(text => !text.IsArchived).ToList();

        // « A qualifier » ne compte QUE les textes vivants : un texte archive a forcement ete
        // qualifie - le serveur refuse d'archiver l'inqualifie - et le compter ici gonflerait un
        // arriere sans objet.
        MetricTextsText.Text = texts.Count.ToString(CultureInfo.CurrentCulture);
        MetricToAssessText.Text = texts
            .Count(text => !text.IsArchived && text.Impact == RegulatoryImpact.ToAssess)
            .ToString(CultureInfo.CurrentCulture);

        var open = deadlines.Count(deadline => deadline.Status == ComplianceDeadlineStatus.Open);
        var late = deadlines.Count(deadline => deadline.IsLate);

        MetricOpenDeadlinesText.Text = open.ToString(CultureInfo.CurrentCulture);
        MetricLateDeadlinesText.Text = late.ToString(CultureInfo.CurrentCulture);

        // L'encre d'alerte ne s'allume QUE s'il y a effectivement du retard : un « 0 » en rouge
        // banalise la couleur, et le jour ou elle compte plus personne ne la voit.
        MetricLateDeadlinesText.SetResourceReference(
            StyleProperty, late > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private void ClearTextForm()
    {
        TextReferenceBox.Clear();
        TextTitleBox.Clear();
        TextSourceBox.Clear();
        TextSummaryBox.Clear();
        TextUrlBox.Clear();
        TextPublishedPicker.SelectedDate = null;
    }

    private void ClearDeadlineForm()
    {
        DeadlineLabelBox.Clear();
        DeadlineOwnerBox.Clear();
        DeadlineUnitBox.Clear();
        DeadlineDuePicker.SelectedDate = null;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
