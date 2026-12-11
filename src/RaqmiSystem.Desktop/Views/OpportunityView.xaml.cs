using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Crm;
using RaqmiSystem.Domain.Crm;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Pipeline de prospection (module 20.2).
///
/// LA LISTE DES ETAPES PROPOSEES EXCLUT « GAGNE » ET « PERDU ». Ce ne sont pas des etapes comme
/// les autres : ce sont des fermetures definitives, et perdre exige un motif. Les laisser dans la
/// liste deroulante aurait permis de clore une affaire d'un clic sans dire pourquoi, ce qui vide
/// le pipeline de son seul interet retrospectif. Le serveur refuse de toute facon ; ne pas les
/// proposer evite d'avoir a expliquer le refus.
/// </summary>
public partial class OpportunityView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public OpportunityView()
    {
        InitializeComponent();

        // Les deux etapes terminales sont retirees de la liste : elles ont leurs propres boutons.
        StageBox.ItemsSource = EnumOption<OpportunityStage>.All
            .Where(option => option.Value is not (OpportunityStage.Gagne or OpportunityStage.Perdu))
            .ToList();
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        OpportunitiesGrid.ItemsSource = null;
        ClearForm();
        ClearActionForm();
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

    /// <summary>Confort d'interface : le serveur refuse de toute facon.</summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.OpportunityManage) == true;
        var selected = OpportunitiesGrid.SelectedItem as OpportunityResponse;
        var open = selected is { Stage: not (OpportunityStage.Gagne or OpportunityStage.Perdu) };

        OpportunityFormPanel.IsEnabled = manage;
        StageBox.IsEnabled = MoveButton.IsEnabled = manage && open;
        NextActionBox.IsEnabled = NextActionPicker.IsEnabled = PlanButton.IsEnabled = manage && open;
        WinButton.IsEnabled = LoseButton.IsEnabled = manage && open;
        LostReasonBox.IsEnabled = manage && open;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private void OpportunitySelected(object sender, SelectionChangedEventArgs e)
    {
        if (OpportunitiesGrid.SelectedItem is OpportunityResponse opportunity)
        {
            SelectionHeaderText.Text = $"{opportunity.Reference} — {opportunity.Title.ToUpperInvariant()}";
            NextActionBox.Text = opportunity.NextAction ?? string.Empty;
            NextActionPicker.SelectedDate = opportunity.NextActionOn?.ToDateTime(TimeOnly.MinValue);
            StageBox.SelectedItem = EnumOption<OpportunityStage>.All
                .FirstOrDefault(option => option.Value == opportunity.Stage);
        }
        else
        {
            SelectionHeaderText.Text = "FAIRE AVANCER L'AFFAIRE SÉLECTIONNÉE";
            ClearActionForm();
        }

        ApplyPermissions();
    }

    private async void CreateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        decimal? amount = null;

        if (!string.IsNullOrWhiteSpace(AmountBox.Text))
        {
            if (!decimal.TryParse(AmountBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
            {
                context!.SetStatus("Le montant estimé doit être un montant.", true);
                return;
            }

            amount = value;
        }

        await context!.ApiClient.CreateOpportunityAsync(
            context.ApiBaseUrl,
            new CreateOpportunityRequest(
                TitleBox.Text,
                ProspectBox.Text,
                OwnerBox.Text,
                NullIfBlank(UnitBox.Text),
                NullIfBlank(CustomerCodeBox.Text),
                amount,
                ExpectedPicker.SelectedDate is DateTime expected ? DateOnly.FromDateTime(expected) : null));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void MoveClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var opportunity))
        {
            return;
        }

        if (StageBox.SelectedItem is not EnumOption<OpportunityStage> stage)
        {
            context!.SetStatus("Choisissez l'étape.", true);
            return;
        }

        await context!.ApiClient.MoveOpportunityAsync(
            context.ApiBaseUrl, opportunity.Id, new MoveOpportunityRequest(stage.Value));

        await LoadInnerAsync();
    });

    private async void PlanClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var opportunity))
        {
            return;
        }

        await context!.ApiClient.PlanOpportunityActionAsync(
            context.ApiBaseUrl,
            opportunity.Id,
            new PlanNextActionRequest(
                NullIfBlank(NextActionBox.Text),
                NextActionPicker.SelectedDate is DateTime on ? DateOnly.FromDateTime(on) : null));

        await LoadInnerAsync();
    });

    private async void WinClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var opportunity))
        {
            return;
        }

        await context!.ApiClient.WinOpportunityAsync(context.ApiBaseUrl, opportunity.Id);
        await LoadInnerAsync();
    });

    private async void LoseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var opportunity))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(LostReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire : c'est la seule information exploitable d'une perte.", true);
            return;
        }

        await context!.ApiClient.LoseOpportunityAsync(
            context.ApiBaseUrl, opportunity.Id, new LoseOpportunityRequest(LostReasonBox.Text));

        LostReasonBox.Clear();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var opportunities = await context!.ApiClient.GetOpportunitiesAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        var selectedId = (OpportunitiesGrid.SelectedItem as OpportunityResponse)?.Id;
        OpportunitiesGrid.ItemsSource = opportunities;
        OpportunitiesGrid.SelectedItem = selectedId is null
            ? null
            : opportunities.FirstOrDefault(opportunity => opportunity.Id == selectedId);

        // Le pipeline ne compte QUE les affaires ouvertes : additionner une affaire perdue
        // gonflerait un carnet qui n'existe pas.
        var open = opportunities
            .Where(opportunity => opportunity.Stage is not (OpportunityStage.Gagne or OpportunityStage.Perdu))
            .ToList();
        var stale = open.Count(opportunity => opportunity.IsStale);

        MetricOpenText.Text = open.Count.ToString(CultureInfo.CurrentCulture);
        MetricAmountText.Text = open.Sum(opportunity => opportunity.EstimatedAmount ?? 0m)
            .ToString("N2", CultureInfo.CurrentCulture);
        MetricLateStageText.Text = open
            .Count(opportunity => opportunity.Stage == OpportunityStage.Negociation)
            .ToString(CultureInfo.CurrentCulture);
        MetricStaleText.Text = stale.ToString(CultureInfo.CurrentCulture);

        MetricStaleText.SetResourceReference(
            StyleProperty, stale > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private bool TrySelected(out OpportunityResponse opportunity)
    {
        if (OpportunitiesGrid.SelectedItem is OpportunityResponse selected)
        {
            opportunity = selected;
            return true;
        }

        context!.SetStatus("Sélectionnez une affaire.", true);
        opportunity = null!;

        return false;
    }

    private void ClearForm()
    {
        TitleBox.Clear();
        ProspectBox.Clear();
        CustomerCodeBox.Clear();
        AmountBox.Clear();
        OwnerBox.Clear();
        UnitBox.Clear();
        ExpectedPicker.SelectedDate = null;
    }

    private void ClearActionForm()
    {
        NextActionBox.Clear();
        LostReasonBox.Clear();
        NextActionPicker.SelectedDate = null;
        StageBox.SelectedItem = null;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
