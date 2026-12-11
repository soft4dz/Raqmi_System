using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Marina;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Marina;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module PortMaster (module 26). Trois onglets : emplacements, bateaux, contrats d'amarrage.
///
/// LA REGLE ANNONCEE A L'ECRAN EST LE MIROIR DE CELLE DU SERVEUR : un bateau doit tenir dans son
/// emplacement sur les trois cotes. L'ecran ne la recalcule pas - il affiche le refus du serveur,
/// qui nomme le cote qui bloque.
///
/// PERIMETRE LIVRE, DIT TEL QUEL : referentiel du port, bateaux, et contrats avec leur tarif fige.
/// La FACTURATION des contrats n'est PAS couverte : aucune facture n'est emise, aucun prorata
/// n'est calcule au depart anticipe. Le catalogue annonce « contrats et facturation » ; seule la
/// premiere moitie est livree, et c'est ecrit dans docs/modules/portmaster.md.
/// </summary>
public partial class MarinaView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public MarinaView()
    {
        InitializeComponent();
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        BerthsGrid.ItemsSource = null;
        VesselsGrid.ItemsSource = null;
        AssignmentsGrid.ItemsSource = null;
        AssignmentBerthBox.ItemsSource = null;
        AssignmentVesselBox.ItemsSource = null;
        ClearBerthForm();
        ClearVesselForm();
        AssignmentReasonBox.Clear();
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
    /// Confort d'interface : le serveur refuse de toute facon. Tenir le referentiel du port et
    /// SIGNER un contrat sont deux cles distinctes, parce que ce sont deux gestes distincts.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.MarinaManage) == true;
        var contract = context?.HasPermission(PermissionCatalog.MarinaContract) == true;

        BerthFormPanel.IsEnabled = VesselFormPanel.IsEnabled = manage;
        CreateAssignmentButton.IsEnabled = EndAssignmentButton.IsEnabled = CancelAssignmentButton.IsEnabled = contract;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// La case « inclure les emplacements desactives » change la REQUETE, pas seulement
    /// l'affichage : le serveur filtre. La cocher doit donc recharger, sinon elle ne fait rien
    /// tant que personne ne clique « Actualiser ».
    /// </summary>
    private async void ShowInactiveClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void CreateBerthClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TryReadDecimal(BerthLengthBox.Text, out var length)
            || !TryReadDecimal(BerthBeamBox.Text, out var beam)
            || !TryReadDecimal(BerthDraftBox.Text, out var draft)
            || !TryReadDecimal(BerthRateBox.Text, out var rate))
        {
            context!.SetStatus("Longueur, largeur, tirant d'eau et tarif doivent être des nombres.", true);
            return;
        }

        await context!.ApiClient.CreateBerthAsync(
            context.ApiBaseUrl,
            new CreateBerthRequest(BerthUnitBox.Text, BerthCodeBox.Text, BerthLabelBox.Text, length, beam, draft, rate));

        ClearBerthForm();
        await LoadInnerAsync();
    });

    private async void CreateVesselClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TryReadDecimal(VesselLengthBox.Text, out var length)
            || !TryReadDecimal(VesselBeamBox.Text, out var beam)
            || !TryReadDecimal(VesselDraftBox.Text, out var draft))
        {
            context!.SetStatus("Longueur, largeur et tirant d'eau doivent être des nombres.", true);
            return;
        }

        await context!.ApiClient.CreateVesselAsync(
            context.ApiBaseUrl,
            new CreateVesselRequest(
                VesselUnitBox.Text, VesselRegistrationBox.Text, VesselNameBox.Text, VesselOwnerBox.Text,
                length, beam, draft, VesselPhoneBox.Text));

        ClearVesselForm();
        await LoadInnerAsync();
    });

    private async void CreateAssignmentClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (AssignmentBerthBox.SelectedItem is not BerthResponse berth
            || AssignmentVesselBox.SelectedItem is not VesselResponse vessel)
        {
            context!.SetStatus("Sélectionnez un emplacement et un bateau.", true);
            return;
        }

        if (AssignmentFromPicker.SelectedDate is not DateTime from || AssignmentToPicker.SelectedDate is not DateTime to)
        {
            context!.SetStatus("Les dates de début et de fin sont requises.", true);
            return;
        }

        await context!.ApiClient.CreateBerthAssignmentAsync(
            context.ApiBaseUrl,
            new CreateBerthAssignmentRequest(
                berth.Id, vessel.Id, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to), null));

        await LoadInnerAsync();
    });

    private async void EndAssignmentClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (AssignmentsGrid.SelectedItem is not BerthAssignmentResponse assignment)
        {
            context!.SetStatus("Sélectionnez un contrat.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(AssignmentReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire pour terminer un contrat.", true);
            return;
        }

        await context!.ApiClient.EndBerthAssignmentAsync(
            context.ApiBaseUrl,
            assignment.Id,
            new EndBerthAssignmentRequest(DateOnly.FromDateTime(DateTime.Today), AssignmentReasonBox.Text));

        AssignmentReasonBox.Clear();
        await LoadInnerAsync();
    });

    private async void CancelAssignmentClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (AssignmentsGrid.SelectedItem is not BerthAssignmentResponse assignment)
        {
            context!.SetStatus("Sélectionnez un contrat.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(AssignmentReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire pour annuler un contrat.", true);
            return;
        }

        await context!.ApiClient.CancelBerthAssignmentAsync(
            context.ApiBaseUrl, assignment.Id, new CancelBerthAssignmentRequest(AssignmentReasonBox.Text));

        AssignmentReasonBox.Clear();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var berths = await context!.ApiClient.GetBerthsAsync(context.ApiBaseUrl, ShowInactiveBox.IsChecked == true);
        var vessels = await context.ApiClient.GetVesselsAsync(context.ApiBaseUrl);
        var assignments = await context.ApiClient.GetBerthAssignmentsAsync(context.ApiBaseUrl, false);

        if (token != generation)
        {
            return;
        }

        BerthsGrid.ItemsSource = berths;
        VesselsGrid.ItemsSource = vessels;
        AssignmentsGrid.ItemsSource = assignments;

        // Seuls les emplacements ACTIFS sont proposes a la signature : le serveur refuse un
        // emplacement desactive, autant ne pas l'offrir.
        AssignmentBerthBox.ItemsSource = berths.Where(berth => berth.IsActive).ToList();
        AssignmentVesselBox.ItemsSource = vessels;

        // Le bandeau compte ce que le serveur a REELLEMENT rendu. « Places libres » se lit sur
        // les seuls emplacements actifs : une place desactivee n'est pas libre, elle n'existe
        // pas commercialement, et l'annoncer disponible ferait promettre une place inexistante.
        MetricBerthsText.Text = berths.Count.ToString(CultureInfo.CurrentCulture);
        MetricFreeText.Text = berths.Count(berth => berth.IsActive && !berth.IsOccupied)
            .ToString(CultureInfo.CurrentCulture);
        MetricContractsText.Text = assignments
            .Count(assignment => assignment.Status == BerthAssignmentStatus.Active)
            .ToString(CultureInfo.CurrentCulture);
        MetricVesselsText.Text = vessels.Count.ToString(CultureInfo.CurrentCulture);
    }

    private void ClearBerthForm()
    {
        BerthUnitBox.Clear();
        BerthCodeBox.Clear();
        BerthLabelBox.Clear();
        BerthLengthBox.Clear();
        BerthBeamBox.Clear();
        BerthDraftBox.Clear();
        BerthRateBox.Clear();
    }

    private void ClearVesselForm()
    {
        VesselUnitBox.Clear();
        VesselRegistrationBox.Clear();
        VesselNameBox.Clear();
        VesselOwnerBox.Clear();
        VesselPhoneBox.Clear();
        VesselLengthBox.Clear();
        VesselBeamBox.Clear();
        VesselDraftBox.Clear();
    }

    private static bool TryReadDecimal(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);
}
