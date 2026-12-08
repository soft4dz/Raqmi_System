using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Purchasing;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Contrats fournisseurs (module 20).
///
/// LE CHAMP « PREAVIS » NE S'ALLUME QUE POUR LA RECONDUCTION TACITE, et le libellé d'aide change
/// avec le choix : sans reconduction il n'y a rien a denoncer, et laisser le champ actif ferait
/// saisir un delai qui ne servirait jamais.
///
/// LA LISTE DES FOURNISSEURS EST LUE AU CHARGEMENT et ne propose que les ACTIFS : le serveur
/// accepterait un fournisseur desactive, mais signer un contrat avec un fournisseur qu'on vient de
/// sortir du referentiel est presque toujours une erreur de selection.
/// </summary>
public partial class SupplierContractView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public SupplierContractView()
    {
        InitializeComponent();
        RenewalBox.ItemsSource = EnumOption<ContractRenewal>.All;
        RenewalBox.SelectedIndex = 0;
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
        ContractsGrid.ItemsSource = null;
        SupplierBox.ItemsSource = null;
        ClearForm();
        ClearClosureForm();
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
        var manage = context?.HasPermission(PermissionCatalog.SupplierContractManage) == true;
        var selected = ContractsGrid.SelectedItem as SupplierContractResponse;
        var draft = selected?.Status == SupplierContractStatus.Brouillon;
        var live = selected?.Status == SupplierContractStatus.EnCours;

        ContractFormPanel.IsEnabled = manage;
        ActivateButton.IsEnabled = manage && draft;
        EndButton.IsEnabled = manage && live;

        // Resilier vaut aussi pour un brouillon : un contrat signe puis abandonne avant sa mise en
        // vigueur se classe, il ne se supprime pas.
        TerminateButton.IsEnabled = manage && (live || draft);
        ClosureDatePicker.IsEnabled = ClosureReasonBox.IsEnabled = manage && (live || draft);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// Le preavis n'a de sens que sous reconduction tacite : ailleurs le champ s'eteint et l'aide
    /// dit pourquoi, plutot que de laisser saisir un delai qui ne servira jamais.
    /// </summary>
    private void RenewalChanged(object sender, SelectionChangedEventArgs e)
    {
        var tacit = RenewalBox.SelectedItem is EnumOption<ContractRenewal> option
            && option.Value == ContractRenewal.Tacite;

        NoticeBox.IsEnabled = tacit;

        if (!tacit)
        {
            NoticeBox.Text = "0";
        }

        RenewalHintText.Text = tacit
            ? "Le contrat repart pour une période s'il n'est pas dénoncé avant ce délai. C'est le seul cas où l'écran alerte."
            : "Rien à dénoncer : laisser courir le terme suffit.";
    }

    private void ContractSelected(object sender, SelectionChangedEventArgs e)
    {
        // Le panneau suit la ligne selectionnee. Appel non attendu a dessein : le
        // gestionnaire de selection est synchrone, et le panneau gere lui-meme ses
        // erreurs via context.RunAsync - une exception n'y remonterait nulle part.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.SupplierContract,
            (ContractsGrid.SelectedItem as SupplierContractResponse)?.Id);

        SelectionHeaderText.Text = ContractsGrid.SelectedItem is SupplierContractResponse contract
            ? $"AGIR SUR {contract.Reference} — {contract.SupplierName.ToUpperInvariant()}"
            : "AGIR SUR LE CONTRAT SÉLECTIONNÉ";

        ApplyPermissions();
    }

    private async void CreateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SupplierBox.SelectedItem is not SupplierResponse supplier)
        {
            context!.SetStatus("Sélectionnez le fournisseur.", true);
            return;
        }

        if (RenewalBox.SelectedItem is not EnumOption<ContractRenewal> renewal)
        {
            context!.SetStatus("Choisissez ce qui se passe à l'échéance.", true);
            return;
        }

        if (StartPicker.SelectedDate is not DateTime start || EndPicker.SelectedDate is not DateTime end)
        {
            context!.SetStatus("Les dates de début et de fin sont requises.", true);
            return;
        }

        var notice = 0;

        if (renewal.Value == ContractRenewal.Tacite
            && !int.TryParse(NoticeBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out notice))
        {
            context!.SetStatus("Le préavis doit être un nombre de jours.", true);
            return;
        }

        decimal? amount = null;

        if (!string.IsNullOrWhiteSpace(AmountBox.Text))
        {
            if (!decimal.TryParse(AmountBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
            {
                context!.SetStatus("Le montant annuel doit être un montant.", true);
                return;
            }

            amount = value;
        }

        await context!.ApiClient.CreateSupplierContractAsync(
            context.ApiBaseUrl,
            new CreateSupplierContractRequest(
                supplier.Id,
                ReferenceBox.Text,
                SubjectBox.Text,
                DateOnly.FromDateTime(start),
                DateOnly.FromDateTime(end),
                renewal.Value,
                notice,
                NullIfBlank(UnitBox.Text),
                amount));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void ActivateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var contract))
        {
            return;
        }

        await context!.ApiClient.ActivateSupplierContractAsync(context.ApiBaseUrl, contract.Id);
        await LoadInnerAsync();
    });

    private async void EndClick(object sender, RoutedEventArgs e) => await CloseAsync(terminate: false);

    private async void TerminateClick(object sender, RoutedEventArgs e) => await CloseAsync(terminate: true);

    private Task CloseAsync(bool terminate) => Run(async () =>
    {
        if (!TrySelected(out var contract))
        {
            return;
        }

        if (ClosureDatePicker.SelectedDate is not DateTime date)
        {
            context!.SetStatus("La date est requise.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(ClosureReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire.", true);
            return;
        }

        var request = new CloseSupplierContractRequest(DateOnly.FromDateTime(date), ClosureReasonBox.Text);

        if (terminate)
        {
            await context!.ApiClient.TerminateSupplierContractAsync(context.ApiBaseUrl, contract.Id, request);
        }
        else
        {
            await context!.ApiClient.EndSupplierContractAsync(context.ApiBaseUrl, contract.Id, request);
        }

        ClearClosureForm();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var contracts = await context!.ApiClient.GetSupplierContractsAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true);
        var suppliers = await context.ApiClient.GetSuppliersAsync(context.ApiBaseUrl, null, false);

        if (token != generation)
        {
            return;
        }

        var selectedId = (ContractsGrid.SelectedItem as SupplierContractResponse)?.Id;
        ContractsGrid.ItemsSource = contracts;
        ContractsGrid.SelectedItem = selectedId is null
            ? null
            : contracts.FirstOrDefault(contract => contract.Id == selectedId);

        var supplierId = (SupplierBox.SelectedItem as SupplierResponse)?.Id;
        SupplierBox.ItemsSource = suppliers.ToList();
        SupplierBox.SelectedItem = suppliers.FirstOrDefault(supplier => supplier.Id == supplierId);

        var live = contracts.Where(contract => contract.Status == SupplierContractStatus.EnCours).ToList();
        var notice = live.Count(contract => contract.IsNoticeDue);
        var today = BusinessClock.Today();

        MetricActiveText.Text = live.Count.ToString(CultureInfo.CurrentCulture);
        MetricNoticeText.Text = notice.ToString(CultureInfo.CurrentCulture);
        MetricSoonText.Text = live
            .Count(contract => contract.EndDate.DayNumber - today.DayNumber is >= 0 and <= 90)
            .ToString(CultureInfo.CurrentCulture);
        MetricAmountText.Text = live.Sum(contract => contract.AnnualAmount ?? 0m)
            .ToString("N2", CultureInfo.CurrentCulture);

        MetricNoticeText.SetResourceReference(
            StyleProperty, notice > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private bool TrySelected(out SupplierContractResponse contract)
    {
        if (ContractsGrid.SelectedItem is SupplierContractResponse selected)
        {
            contract = selected;
            return true;
        }

        context!.SetStatus("Sélectionnez un contrat.", true);
        contract = null!;

        return false;
    }

    private void ClearForm()
    {
        ReferenceBox.Clear();
        SubjectBox.Clear();
        UnitBox.Clear();
        AmountBox.Clear();
        NoticeBox.Text = "0";
        StartPicker.SelectedDate = null;
        EndPicker.SelectedDate = null;
        RenewalBox.SelectedIndex = 0;
    }

    private void ClearClosureForm()
    {
        ClosureReasonBox.Clear();
        ClosureDatePicker.SelectedDate = null;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
