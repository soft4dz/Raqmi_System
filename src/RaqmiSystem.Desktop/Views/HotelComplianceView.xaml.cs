using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Compliance;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Conformite hoteliere (module 23).
///
/// L'ECRAN EST CELUI DE LA RECEPTION. Il ouvre sur les sejours du jour et sur ce qui manque au
/// registre : « 1 / 2 » en rouge est la seule chose qu'un receptionniste regarde avant de laisser
/// partir un client.
///
/// LE BOUTON DE LIQUIDATION S'ETEINT DES QUE LA TAXE EST POSEE. Le serveur est idempotent - il
/// rendrait la liquidation existante sans rien reposer - mais laisser le bouton allume ferait
/// croire qu'un second clic ajoute quelque chose sur la note d'un client. C'est le genre de doute
/// qu'on ne veut pas sur une facture.
/// </summary>
public partial class HotelComplianceView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public HotelComplianceView()
    {
        InitializeComponent();
        DocumentKindBox.ItemsSource = EnumOption<IdentityDocumentKind>.All;
        DocumentKindBox.SelectedIndex = 0;

        // Un etablissement non classe n'a pas de tarif legal : il ne figure pas dans la liste.
        ClassificationBox.ItemsSource = EnumOption<HotelClassification>.All
            .Where(option => option.Value != HotelClassification.NonClasse)
            .ToList();
        ClassificationBox.SelectedIndex = 2;

        var today = DateTime.Today;
        DatePicker.SelectedDate = today;
        TariffFromPicker.SelectedDate = today;
        TaxFromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        TaxToPicker.SelectedDate = today;
        FrequencyFromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        FrequencyToPicker.SelectedDate = today;

        // La declaration a la commune porte sur le mois ecoule : c'est elle qu'on prepare.
        var previousMonth = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
        DeclarationFromPicker.SelectedDate = previousMonth;
        DeclarationToPicker.SelectedDate = previousMonth.AddMonths(1).AddDays(-1);
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        StaysGrid.ItemsSource = null;
        RecordsGrid.ItemsSource = null;
        TariffsGrid.ItemsSource = null;
        AssessmentsGrid.ItemsSource = null;
        FrequencyGrid.ItemsSource = null;
        DeclarationGrid.ItemsSource = null;
        DeclarationTotalText.Text = string.Empty;
        ClearRecordForm();
        ClearTariffForm();
        CancelReasonBox.Clear();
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
    /// Confort d'interface : le serveur refuse de toute facon. QUATRE cles, et leur separation se
    /// lit ici : le comptoir tient le registre et liquide la taxe, la direction fixe le bareme.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.PoliceRegisterManage) == true;
        var assess = context?.HasPermission(PermissionCatalog.TouristTaxAssess) == true;
        var configure = context?.HasPermission(PermissionCatalog.TouristTaxConfigure) == true;
        var export = context?.HasPermission(PermissionCatalog.PoliceRegisterExport) == true;

        var stay = StaysGrid.SelectedItem as ReservationRegisterStatus;
        var record = RecordsGrid.SelectedItem as PoliceRecordResponse;

        RecordFormPanel.IsEnabled = manage;
        CreateRecordButton.IsEnabled = manage && stay is not null && !stay.IsComplete;
        AmendRecordButton.IsEnabled = manage && record is { IsCancelled: false };
        CancelRecordButton.IsEnabled = manage && record is { IsCancelled: false };
        CancelReasonBox.IsEnabled = manage && record is { IsCancelled: false };

        // La taxe ne se liquide QUE sur un sejour selectionne qui ne l'a pas deja.
        AssessTaxButton.IsEnabled = assess && stay is { HasTouristTax: false };
        TariffFormPanel.IsEnabled = configure;
        CreateLegalTariffButton.IsEnabled = configure;

        // Imprimer une fiche ou sortir le registre fait quitter des donnees d'identite du poste :
        // cle distincte de la saisie, et chaque sortie est tracee par le serveur.
        PrintRecordButton.IsEnabled = export && record is not null;
        ExportRegisterPdfButton.IsEnabled = export;
        ExportRegisterCsvButton.IsEnabled = export;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void OnlyIncompleteClick(object sender, RoutedEventArgs e) => await Run(LoadStaysAsync);

    private async void TaxRangeChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadAssessmentsAsync);

    private async void FrequencyRangeChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadFrequencyAsync);

    private async void DeclarationRangeChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadDeclarationAsync);

    private async void StaySelected(object sender, SelectionChangedEventArgs e)
    {
        ApplyPermissions();

        if (StaysGrid.SelectedItem is not ReservationRegisterStatus stay)
        {
            RecordsGrid.ItemsSource = null;
            FormHintText.Text = "Sélectionnez un séjour, puis inscrivez chaque voyageur.";
            TaxHintText.Text = "La taxe se pose sur la note du client, une seule fois par séjour.";
            return;
        }

        var remaining = stay.ExpectedRecords - stay.HeldRecords;

        FormHintText.Text = remaining > 0
            ? $"Séjour {stay.ReservationNumber} : {remaining} voyageur(s) restant(s) à déclarer."
            : $"Séjour {stay.ReservationNumber} : le registre est complet.";

        TaxHintText.Text = stay.HasTouristTax
            ? $"La taxe du séjour {stay.ReservationNumber} est déjà posée sur la note."
            : $"Séjour {stay.ReservationNumber} — {stay.Adults} adulte(s), {stay.Children} enfant(s). La taxe se pose une seule fois.";

        await Run(() => LoadRecordsAsync(stay.ReservationId));
    }

    /// <summary>Choisir une fiche la charge dans le formulaire : la rectifier est le geste courant.</summary>
    private void RecordSelected(object sender, SelectionChangedEventArgs e)
    {
        if (RecordsGrid.SelectedItem is PoliceRecordResponse record)
        {
            LastNameBox.Text = record.LastName;
            FirstNameBox.Text = record.FirstName;
            BirthDatePicker.SelectedDate = record.BirthDate.ToDateTime(TimeOnly.MinValue);
            NationalityBox.Text = record.Nationality;
            BirthPlaceBox.Text = record.BirthPlace ?? string.Empty;
            DocumentNumberBox.Text = record.DocumentNumber;
            ResidenceBox.Text = record.Residence ?? string.Empty;
            ComingFromBox.Text = record.ComingFrom ?? string.Empty;
            GoingToBox.Text = record.GoingTo ?? string.Empty;
            ProfessionBox.Text = record.Profession ?? string.Empty;
            DocumentIssuedOnPicker.SelectedDate = record.DocumentIssuedOn?.ToDateTime(TimeOnly.MinValue);
            DocumentIssuedPlaceBox.Text = record.DocumentIssuedPlace ?? string.Empty;
            TaxExemptionBox.Text = record.TaxExemptionReason ?? string.Empty;
            IsPrimaryBox.IsChecked = record.IsPrimary;
            DocumentKindBox.SelectedItem = EnumOption<IdentityDocumentKind>.All
                .First(option => option.Value == record.DocumentKind);
        }

        ApplyPermissions();
    }

    private async void CreateRecordClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (StaysGrid.SelectedItem is not ReservationRegisterStatus stay)
        {
            context!.SetStatus("Sélectionnez le séjour du voyageur.", true);
            return;
        }

        if (!TryReadIdentity(out var birthDate, out var documentKind))
        {
            return;
        }

        await context!.ApiClient.CreatePoliceRecordAsync(
            context.ApiBaseUrl,
            new CreatePoliceRecordRequest(
                stay.ReservationId,
                LastNameBox.Text,
                FirstNameBox.Text,
                birthDate,
                NationalityBox.Text,
                documentKind,
                DocumentNumberBox.Text,
                NullIfBlank(BirthPlaceBox.Text),
                NullIfBlank(ResidenceBox.Text),
                NullIfBlank(ComingFromBox.Text),
                null,
                IsPrimaryBox.IsChecked == true,
                NullIfBlank(GoingToBox.Text),
                NullIfBlank(ProfessionBox.Text),
                IssuedOn(),
                NullIfBlank(DocumentIssuedPlaceBox.Text),
                NullIfBlank(TaxExemptionBox.Text)));

        ClearRecordForm();
        await LoadStaysAsync();
        await LoadRecordsAsync(stay.ReservationId);
    });

    private async void AmendRecordClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (RecordsGrid.SelectedItem is not PoliceRecordResponse record)
        {
            context!.SetStatus("Sélectionnez la fiche à rectifier.", true);
            return;
        }

        if (!TryReadIdentity(out var birthDate, out var documentKind))
        {
            return;
        }

        await context!.ApiClient.AmendPoliceRecordAsync(
            context.ApiBaseUrl,
            record.Id,
            new AmendPoliceRecordRequest(
                LastNameBox.Text,
                FirstNameBox.Text,
                birthDate,
                NationalityBox.Text,
                documentKind,
                DocumentNumberBox.Text,
                NullIfBlank(BirthPlaceBox.Text),
                NullIfBlank(ResidenceBox.Text),
                NullIfBlank(ComingFromBox.Text),
                record.DepartedOn,
                NullIfBlank(GoingToBox.Text),
                NullIfBlank(ProfessionBox.Text),
                IssuedOn(),
                NullIfBlank(DocumentIssuedPlaceBox.Text),
                NullIfBlank(TaxExemptionBox.Text)));

        await LoadRecordsAsync(record.ReservationId);
    });

    /// <summary>La fiche individuelle, en PDF, pour la signature du voyageur.</summary>
    private async void PrintRecordClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (RecordsGrid.SelectedItem is not PoliceRecordResponse record)
        {
            context!.SetStatus("Sélectionnez la fiche à imprimer.", true);
            return;
        }

        var document = await context!.ApiClient.DownloadPoliceFormAsync(context.ApiBaseUrl, record.Id);
        ShowDocument(document);
    });

    private async void ExportRegisterPdfClick(object sender, RoutedEventArgs e) => await Run(() => ExportRegisterAsync(false));

    private async void ExportRegisterCsvClick(object sender, RoutedEventArgs e) => await Run(() => ExportRegisterAsync(true));

    /// <summary>Le registre des voyageurs ARRIVES le jour affiche, fiches annulees comprises (barrees).</summary>
    private async Task ExportRegisterAsync(bool csv)
    {
        if (string.IsNullOrWhiteSpace(UnitBox.Text) || DatePicker.SelectedDate is not DateTime day)
        {
            context!.SetStatus("Indiquez l'unité et la journée du registre.", true);
            return;
        }

        var document = await context!.ApiClient.DownloadDailyRegisterAsync(
            context.ApiBaseUrl, UnitBox.Text.Trim(), DateOnly.FromDateTime(day), csv);
        ShowDocument(document);
    }

    private async void CreateLegalTariffClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (string.IsNullOrWhiteSpace(LegalUnitBox.Text))
        {
            context!.SetStatus("Le barème légal s'applique à une unité : indiquez son code.", true);
            return;
        }

        if (ClassificationBox.SelectedItem is not EnumOption<HotelClassification> classification)
        {
            context!.SetStatus("Choisissez le classement de l'établissement.", true);
            return;
        }

        var tariff = await context!.ApiClient.CreateLegalTouristTaxTariffAsync(
            context.ApiBaseUrl,
            new CreateLegalTouristTaxTariffRequest(
                LegalUnitBox.Text.Trim(),
                classification.Value,
                TariffFromPicker.SelectedDate is DateTime from ? DateOnly.FromDateTime(from) : null,
                TariffToPicker.SelectedDate is DateTime to ? DateOnly.FromDateTime(to) : null));

        context.SetStatus(
            $"Barème légal appliqué à {tariff.HotelUnitCode} : "
            + $"{tariff.AmountPerPersonPerNight.ToString("N2", CultureInfo.CurrentCulture)} par personne et par nuit.");

        LegalUnitBox.Clear();
        await LoadTariffsAsync();
    });

    private async void ExportDeclarationClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (DeclarationFromPicker.SelectedDate is not DateTime from
            || DeclarationToPicker.SelectedDate is not DateTime to)
        {
            context!.SetStatus("Indiquez la période de la déclaration.", true);
            return;
        }

        var document = await context!.ApiClient.DownloadTouristTaxDeclarationAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to), NullIfBlank(UnitBox.Text));
        ShowDocument(document);
    });

    /// <summary>
    /// Les fichiers du module sont fabriques par le serveur lui-meme (PDF QuestPDF, CSV neutralise) :
    /// ils peuvent s'ouvrir depuis l'apercu.
    /// </summary>
    private void ShowDocument(RaqmiSystem.Desktop.Api.DownloadedDocument document) =>
        new DocumentPreviewWindow(document) { Owner = Window.GetWindow(this) }.ShowDialog();

    private async void CancelRecordClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (RecordsGrid.SelectedItem is not PoliceRecordResponse record)
        {
            context!.SetStatus("Sélectionnez la fiche à annuler.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(CancelReasonBox.Text))
        {
            context!.SetStatus("Le motif est obligatoire : une fiche annulée reste au registre, barrée.", true);
            return;
        }

        await context!.ApiClient.CancelPoliceRecordAsync(
            context.ApiBaseUrl, record.Id, new CancelPoliceRecordRequest(CancelReasonBox.Text));

        CancelReasonBox.Clear();
        await LoadStaysAsync();
        await LoadRecordsAsync(record.ReservationId);
    });

    private async void AssessTaxClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (StaysGrid.SelectedItem is not ReservationRegisterStatus stay)
        {
            context!.SetStatus("Sélectionnez le séjour à liquider.", true);
            return;
        }

        var assessment = await context!.ApiClient.AssessTouristTaxAsync(context.ApiBaseUrl, stay.ReservationId);

        context.SetStatus(
            $"Taxe de séjour posée sur la note du séjour {assessment.ReservationNumber} : "
            + $"{assessment.TaxablePersons} personne(s) × {assessment.Nights} nuit(s) = "
            + $"{assessment.Amount.ToString("N2", CultureInfo.CurrentCulture)}.");

        await LoadStaysAsync();
        await LoadAssessmentsAsync();
    });

    private async void CreateTariffClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!decimal.TryParse(TariffAmountBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount))
        {
            context!.SetStatus("Le montant par personne et par nuit doit être un montant.", true);
            return;
        }

        var childReduction = 0;

        if (!string.IsNullOrWhiteSpace(ChildReductionBox.Text)
            && (!int.TryParse(ChildReductionBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out childReduction)
                || childReduction is < 0 or > 100))
        {
            context!.SetStatus("La réduction par enfant est un pourcentage entier entre 0 et 100.", true);
            return;
        }

        if (TariffFromPicker.SelectedDate is not DateTime from)
        {
            context!.SetStatus("La date d'entrée en vigueur est requise.", true);
            return;
        }

        await context!.ApiClient.CreateTouristTaxTariffAsync(
            context.ApiBaseUrl,
            new CreateTouristTaxTariffRequest(
                TariffLabelBox.Text,
                amount,
                TaxesChildrenBox.IsChecked == true,
                DateOnly.FromDateTime(from),
                NullIfBlank(TariffUnitBox.Text),
                TariffToPicker.SelectedDate is DateTime to ? DateOnly.FromDateTime(to) : null,
                ChildReductionPercent: childReduction));

        ClearTariffForm();
        await LoadTariffsAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        await LoadStaysAsync();
        await LoadTariffsAsync();
        await LoadAssessmentsAsync();
        await LoadFrequencyAsync();
        await LoadDeclarationAsync();
    }

    private async Task LoadDeclarationAsync()
    {
        if (context is null
            || DeclarationFromPicker.SelectedDate is not DateTime from
            || DeclarationToPicker.SelectedDate is not DateTime to)
        {
            return;
        }

        var token = generation;
        var declaration = await context.ApiClient.GetTouristTaxDeclarationAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to), NullIfBlank(UnitBox.Text));

        if (token != generation)
        {
            return;
        }

        DeclarationGrid.ItemsSource = declaration.Rows;
        DeclarationTotalText.Text =
            $"{declaration.Stays} séjour(s), {declaration.PersonNights} nuitée(s) taxée(s) — "
            + $"à reverser : {declaration.Amount.ToString("N2", CultureInfo.CurrentCulture)} "
            + $"(réductions familiales : {declaration.ReductionAmount.ToString("N2", CultureInfo.CurrentCulture)}). "
            + declaration.LegalReference;
    }

    private async Task LoadStaysAsync()
    {
        if (context is null
            || string.IsNullOrWhiteSpace(UnitBox.Text)
            || DatePicker.SelectedDate is not DateTime day)
        {
            return;
        }

        var token = generation;
        var stays = await context.ApiClient.GetRegisterStatusAsync(
            context.ApiBaseUrl,
            UnitBox.Text.Trim(),
            DateOnly.FromDateTime(day),
            OnlyIncompleteBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        var selectedId = (StaysGrid.SelectedItem as ReservationRegisterStatus)?.ReservationId;
        StaysGrid.ItemsSource = stays;
        StaysGrid.SelectedItem = selectedId is null
            ? null
            : stays.FirstOrDefault(stay => stay.ReservationId == selectedId);

        var incomplete = stays.Count(stay => !stay.IsComplete);
        var untaxed = stays.Count(stay => !stay.HasTouristTax);

        MetricStaysText.Text = stays.Count.ToString(CultureInfo.CurrentCulture);
        MetricIncompleteText.Text = incomplete.ToString(CultureInfo.CurrentCulture);
        MetricUntaxedText.Text = untaxed.ToString(CultureInfo.CurrentCulture);
        MetricRecordsText.Text = stays.Sum(stay => stay.HeldRecords).ToString(CultureInfo.CurrentCulture);

        // Un registre incomplet est une obligation legale non tenue : c'est le seul nombre de
        // l'ecran qui merite l'encre d'alerte.
        MetricIncompleteText.SetResourceReference(
            StyleProperty, incomplete > 0 ? "MetricValueAlertText" : "MetricValueText");
    }

    private async Task LoadRecordsAsync(Guid reservationId)
    {
        var token = generation;
        var records = await context!.ApiClient.GetPoliceRecordsAsync(context.ApiBaseUrl, reservationId);

        if (token == generation)
        {
            RecordsGrid.ItemsSource = records;
        }
    }

    private async Task LoadTariffsAsync()
    {
        var token = generation;
        var tariffs = await context!.ApiClient.GetTouristTaxTariffsAsync(context.ApiBaseUrl, false);

        if (token == generation)
        {
            TariffsGrid.ItemsSource = tariffs;
        }
    }

    private async Task LoadAssessmentsAsync()
    {
        if (context is null
            || TaxFromPicker.SelectedDate is not DateTime from
            || TaxToPicker.SelectedDate is not DateTime to)
        {
            return;
        }

        var token = generation;
        var rows = await context.ApiClient.GetTouristTaxAssessmentsAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));

        if (token == generation)
        {
            AssessmentsGrid.ItemsSource = rows;
        }
    }

    private async Task LoadFrequencyAsync()
    {
        if (context is null
            || FrequencyFromPicker.SelectedDate is not DateTime from
            || FrequencyToPicker.SelectedDate is not DateTime to)
        {
            return;
        }

        var token = generation;
        var rows = await context.ApiClient.GetNationalityFrequencyAsync(
            context.ApiBaseUrl, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to));

        if (token == generation)
        {
            FrequencyGrid.ItemsSource = rows;
        }
    }

    private bool TryReadIdentity(out DateOnly birthDate, out IdentityDocumentKind documentKind)
    {
        birthDate = default;
        documentKind = IdentityDocumentKind.CarteIdentite;

        if (BirthDatePicker.SelectedDate is not DateTime birth)
        {
            context!.SetStatus("La date de naissance est requise.", true);
            return false;
        }

        if (DocumentKindBox.SelectedItem is not EnumOption<IdentityDocumentKind> kind)
        {
            context!.SetStatus("Choisissez le type de pièce d'identité.", true);
            return false;
        }

        birthDate = DateOnly.FromDateTime(birth);
        documentKind = kind.Value;

        return true;
    }

    private void ClearFormClick(object sender, RoutedEventArgs e)
    {
        RecordsGrid.SelectedItem = null;
        ClearRecordForm();
        ApplyPermissions();
    }

    private void ClearRecordForm()
    {
        LastNameBox.Clear();
        FirstNameBox.Clear();
        NationalityBox.Clear();
        BirthPlaceBox.Clear();
        DocumentNumberBox.Clear();
        ResidenceBox.Clear();
        ComingFromBox.Clear();
        GoingToBox.Clear();
        ProfessionBox.Clear();
        DocumentIssuedPlaceBox.Clear();
        TaxExemptionBox.Clear();
        DocumentIssuedOnPicker.SelectedDate = null;
        BirthDatePicker.SelectedDate = null;
        IsPrimaryBox.IsChecked = false;
        DocumentKindBox.SelectedIndex = 0;
    }

    private void ClearTariffForm()
    {
        TariffUnitBox.Clear();
        TariffLabelBox.Clear();
        TariffAmountBox.Clear();
        TariffToPicker.SelectedDate = null;
        TaxesChildrenBox.IsChecked = false;
        ChildReductionBox.Clear();
    }

    private DateOnly? IssuedOn() =>
        DocumentIssuedOnPicker.SelectedDate is DateTime issued ? DateOnly.FromDateTime(issued) : null;

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
