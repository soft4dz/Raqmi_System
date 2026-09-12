using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Assets;
using RaqmiSystem.Domain.Assets;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Immobilisations et amortissements (module 23.4).
///
/// LE PLAN EST DEMANDE AU SERVEUR A CHAQUE SELECTION, jamais garde en memoire ni recalcule ici :
/// une seconde implementation du prorata cote client finirait par diverger de celle du domaine, et
/// c'est exactement le genre d'ecart qu'on ne decouvre qu'en controle.
///
/// LA VALEUR NETTE COMPTABLE AFFICHEE EST CELLE DU JOUR. Elle change tous les jours sans qu'aucune
/// ecriture n'ait eu lieu - c'est la definition meme du prorata temporis, et l'info-bulle le dit
/// plutot que de laisser croire a une anomalie.
/// </summary>
public partial class FixedAssetView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public FixedAssetView()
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
        AssetsGrid.ItemsSource = null;
        ScheduleGrid.ItemsSource = null;
        ScheduleHeaderText.Text = "Sélectionnez un bien dans le registre pour afficher son plan.";
        ClearForm();
        ClearDisposalForm();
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
        var manage = context?.HasPermission(PermissionCatalog.FixedAssetManage) == true;
        var selected = AssetsGrid.SelectedItem as FixedAssetResponse;
        var live = selected?.Status == FixedAssetStatus.EnService;

        AssetFormPanel.IsEnabled = manage;
        DisposalPanel.IsEnabled = manage && live;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowDisposedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void AssetSelected(object sender, SelectionChangedEventArgs e)
    {
        ApplyPermissions();

        if (AssetsGrid.SelectedItem is not FixedAssetResponse asset)
        {
            ScheduleGrid.ItemsSource = null;
            ScheduleHeaderText.Text = "Sélectionnez un bien dans le registre pour afficher son plan.";
            return;
        }

        await Run(async () =>
        {
            var token = generation;
            var schedule = await context!.ApiClient.GetDepreciationScheduleAsync(context.ApiBaseUrl, asset.Id);

            if (token != generation)
            {
                return;
            }

            ScheduleGrid.ItemsSource = schedule;
            ScheduleHeaderText.Text = asset.DisposedOn is { } disposed
                ? $"{asset.Code} — {asset.Label}. Plan arrêté à la sortie du {disposed:dd/MM/yyyy}."
                : $"{asset.Code} — {asset.Label}. Annuité pleine {asset.AnnualDepreciation:N2}, fin du plan le {asset.EndsOn:dd/MM/yyyy}.";
        });
    }

    private async void CreateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (AcquiredPicker.SelectedDate is not DateTime acquired
            || CommissionedPicker.SelectedDate is not DateTime commissioned)
        {
            context!.SetStatus("Les dates d'acquisition et de mise en service sont requises.", true);
            return;
        }

        if (!decimal.TryParse(ValueBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
        {
            context!.SetStatus("La valeur d'acquisition doit être un montant.", true);
            return;
        }

        if (!int.TryParse(DurationBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var years))
        {
            context!.SetStatus("La durée d'usage doit être un nombre d'années.", true);
            return;
        }

        await context!.ApiClient.CreateFixedAssetAsync(
            context.ApiBaseUrl,
            new CreateFixedAssetRequest(
                UnitBox.Text,
                CodeBox.Text,
                LabelBox.Text,
                CategoryBox.Text,
                DateOnly.FromDateTime(acquired),
                DateOnly.FromDateTime(commissioned),
                value,
                years,
                NullIfBlank(NoteBox.Text)));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void SellClick(object sender, RoutedEventArgs e) => await DisposeAsync(false);

    private async void ScrapClick(object sender, RoutedEventArgs e) => await DisposeAsync(true);

    private Task DisposeAsync(bool scrapped) => Run(async () =>
    {
        if (AssetsGrid.SelectedItem is not FixedAssetResponse asset)
        {
            context!.SetStatus("Sélectionnez le bien à sortir de l'actif.", true);
            return;
        }

        if (DisposalDatePicker.SelectedDate is not DateTime disposed)
        {
            context!.SetStatus("La date de sortie est requise : c'est elle qui arrête le plan.", true);
            return;
        }

        if (string.IsNullOrWhiteSpace(DisposalReasonBox.Text))
        {
            context!.SetStatus("Le motif de sortie est obligatoire.", true);
            return;
        }

        decimal? proceeds = null;

        // Un rebut ne rapporte rien : le prix est ignore plutot que refuse, parce que l'operateur
        // peut avoir saisi une cession avant de changer d'avis.
        if (!scrapped)
        {
            if (!decimal.TryParse(ProceedsBox.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value))
            {
                context!.SetStatus("Le prix de cession doit être un montant — zéro pour un don ou une reprise.", true);
                return;
            }

            proceeds = value;
        }

        await context!.ApiClient.DisposeFixedAssetAsync(
            context.ApiBaseUrl,
            asset.Id,
            new DisposeFixedAssetRequest(
                DateOnly.FromDateTime(disposed), DisposalReasonBox.Text, scrapped, proceeds));

        ClearDisposalForm();
        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var assets = await context!.ApiClient.GetFixedAssetsAsync(
            context.ApiBaseUrl, ShowDisposedBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        var selectedId = (AssetsGrid.SelectedItem as FixedAssetResponse)?.Id;
        AssetsGrid.ItemsSource = assets;
        AssetsGrid.SelectedItem = selectedId is null
            ? null
            : assets.FirstOrDefault(asset => asset.Id == selectedId);

        // Les totaux ne portent que sur les biens EN SERVICE : additionner la valeur d'un bien
        // deja cede gonflerait l'actif d'un montant qui n'y est plus.
        var live = assets.Where(asset => asset.Status == FixedAssetStatus.EnService).ToList();

        MetricCountText.Text = live.Count.ToString(CultureInfo.CurrentCulture);
        MetricAcquisitionText.Text = live.Sum(asset => asset.AcquisitionValue).ToString("N2", CultureInfo.CurrentCulture);
        MetricCumulatedText.Text = live.Sum(asset => asset.CumulatedDepreciation).ToString("N2", CultureInfo.CurrentCulture);
        MetricNetText.Text = live.Sum(asset => asset.NetBookValue).ToString("N2", CultureInfo.CurrentCulture);
    }

    private void ClearForm()
    {
        UnitBox.Clear();
        CodeBox.Clear();
        LabelBox.Clear();
        CategoryBox.Clear();
        ValueBox.Clear();
        DurationBox.Clear();
        NoteBox.Clear();
        AcquiredPicker.SelectedDate = null;
        CommissionedPicker.SelectedDate = null;
    }

    private void ClearDisposalForm()
    {
        ProceedsBox.Clear();
        DisposalReasonBox.Clear();
        DisposalDatePicker.SelectedDate = null;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
