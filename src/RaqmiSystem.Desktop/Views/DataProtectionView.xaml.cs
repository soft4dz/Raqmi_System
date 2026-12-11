using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.DataProtection;
using RaqmiSystem.Domain.DataProtection;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Protection des donnees (module 23.2). Deux onglets : le registre des traitements et
/// celui des consentements.
///
/// LA LISTE DES TRAITEMENTS PROPOSES AU CONSENTEMENT EST FILTREE SUR LA BASE LEGALE. C'est la
/// seule regle metier que cet ecran porte, et elle evite une faute courante : demander l'accord du
/// client pour une fiche de police, qui releve d'une obligation legale. Le serveur refuse de toute
/// facon ; ne pas proposer le traitement evite d'avoir a expliquer le refus.
///
/// LE BANDEAU DIT CE QUE LE MODULE NE FAIT PAS - il ne purge rien a l'echeance et n'empeche aucun
/// traitement apres retrait. Un exploitant qui croirait ses purges automatiques ne les ferait pas.
/// </summary>
public partial class DataProtectionView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public DataProtectionView()
    {
        InitializeComponent();
        LegalBasisBox.ItemsSource = EnumOption<ProcessingLegalBasis>.All;
        LegalBasisBox.SelectedIndex = 0;
        GivenOnPicker.SelectedDate = DateTime.Today;
    }

    public void Initialize(ModuleViewContext value)
    {
        context = value;
        ApplyPermissions();
    }

    public void ResetState()
    {
        generation++;
        ActivitiesGrid.ItemsSource = null;
        ConsentsGrid.ItemsSource = null;
        ConsentActivityBox.ItemsSource = null;
        FilterActivityBox.ItemsSource = null;
        ClearActivityForm();
        ClearConsentForm();
        WithdrawNoteBox.Clear();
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
    /// Confort d'interface : le serveur refuse de toute facon. Le registre se CONSULTE largement -
    /// c'est ce qu'on presente en controle - et ne se tient qu'a quelques mains.
    /// </summary>
    private void ApplyPermissions()
    {
        var manage = context?.HasPermission(PermissionCatalog.PrivacyManage) == true;
        var selected = ActivitiesGrid.SelectedItem as ProcessingActivityResponse;

        ActivityFormPanel.IsEnabled = ConsentFormPanel.IsEnabled = manage;
        ConsentActionsPanel.IsEnabled = manage;
        DeactivateButton.IsEnabled = manage && selected?.IsActive == true;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>
    /// « Inclure les traitements clos » change la REQUETE, pas seulement l'affichage : le serveur
    /// filtre. La cocher recharge donc.
    /// </summary>
    private async void ShowInactiveClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private void ActivitySelected(object sender, SelectionChangedEventArgs e) => ApplyPermissions();

    /// <summary>
    /// Rappelle a l'ecran ce que la base legale choisie implique. Le consentement est la seule des
    /// quatre qui ouvre le second registre ; le dire au moment du choix evite de creer un
    /// traitement dont on cherchera ensuite en vain les consentements.
    /// </summary>
    private void LegalBasisChanged(object sender, SelectionChangedEventArgs e)
    {
        LegalBasisHintText.Text = LegalBasisBox.SelectedItem is EnumOption<ProcessingLegalBasis> option
            && option.Value == ProcessingLegalBasis.Consent
            ? "Ce traitement apparaîtra dans l'onglet Consentements : chaque personne devra y être enregistrée."
            : "Ce traitement ne repose pas sur le consentement : aucun accord n'est à recueillir ni à enregistrer.";
    }

    private async void CreateActivityClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (LegalBasisBox.SelectedItem is not EnumOption<ProcessingLegalBasis> basis)
        {
            context!.SetStatus("Choisissez une base légale.", true);
            return;
        }

        if (!int.TryParse(ActivityRetentionBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var retention))
        {
            context!.SetStatus("La durée de conservation doit être un nombre de mois.", true);
            return;
        }

        await context!.ApiClient.CreateProcessingActivityAsync(
            context.ApiBaseUrl,
            new CreateProcessingActivityRequest(
                ActivityCodeBox.Text,
                ActivityNameBox.Text,
                ActivityPurposeBox.Text,
                basis.Value,
                ActivityCategoriesBox.Text,
                retention,
                ActivityOwnerBox.Text,
                NullIfBlank(ActivityRecipientsBox.Text),
                NullIfBlank(ActivityUnitBox.Text)));

        ClearActivityForm();
        await LoadInnerAsync();
    });

    private async void DeactivateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (ActivitiesGrid.SelectedItem is not ProcessingActivityResponse activity)
        {
            context!.SetStatus("Sélectionnez le traitement à clore.", true);
            return;
        }

        await context!.ApiClient.DeactivateProcessingActivityAsync(context.ApiBaseUrl, activity.Id);
        await LoadInnerAsync();
    });

    private async void RecordConsentClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (ConsentActivityBox.SelectedItem is not ProcessingActivityResponse activity)
        {
            context!.SetStatus("Sélectionnez le traitement concerné.", true);
            return;
        }

        if (GivenOnPicker.SelectedDate is not DateTime given)
        {
            context!.SetStatus("La date du consentement est requise.", true);
            return;
        }

        await context!.ApiClient.RecordConsentAsync(
            context.ApiBaseUrl,
            new CreateConsentRequest(
                activity.Code,
                SubjectReferenceBox.Text,
                SubjectNameBox.Text,
                ChannelBox.Text,
                DateOnly.FromDateTime(given),
                NullIfBlank(ConsentUnitBox.Text)));

        ClearConsentForm();
        await LoadInnerAsync();
    });

    private async void WithdrawClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (ConsentsGrid.SelectedItem is not ConsentRecordResponse consent)
        {
            context!.SetStatus("Sélectionnez le consentement retiré.", true);
            return;
        }

        await context!.ApiClient.WithdrawConsentAsync(
            context.ApiBaseUrl,
            consent.Id,
            new WithdrawConsentRequest(DateOnly.FromDateTime(DateTime.Today), NullIfBlank(WithdrawNoteBox.Text)));

        WithdrawNoteBox.Clear();
        await LoadConsentsAsync();
    });

    private async void ConsentFilterChanged(object sender, SelectionChangedEventArgs e) => await Run(LoadConsentsAsync);

    private async void ConsentFilterClick(object sender, RoutedEventArgs e) => await Run(LoadConsentsAsync);

    private async void ClearConsentFilterClick(object sender, RoutedEventArgs e)
    {
        FilterActivityBox.SelectedItem = null;
        await Run(LoadConsentsAsync);
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var activities = await context!.ApiClient.GetProcessingActivitiesAsync(
            context.ApiBaseUrl, ShowInactiveBox.IsChecked == true);

        if (token != generation)
        {
            return;
        }

        ActivitiesGrid.ItemsSource = activities;
        FilterActivityBox.ItemsSource = activities;

        // Seuls les traitements EN COURS ET fondes sur le consentement peuvent en recevoir un.
        var consentBased = activities
            .Where(activity => activity.IsActive && activity.RequiresConsent)
            .ToList();

        ConsentActivityBox.ItemsSource = consentBased;

        // Les deux premiers nombres portent sur les traitements EXERCES : un traitement clos ne
        // se compte pas dans « en cours », meme quand la case l'affiche encore dans la grille.
        MetricActivitiesText.Text = activities
            .Count(activity => activity.IsActive)
            .ToString(CultureInfo.CurrentCulture);
        MetricConsentBasedText.Text = consentBased.Count.ToString(CultureInfo.CurrentCulture);

        // Les consentements se comptent sur le REGISTRE ENTIER, pas sur la liste filtree du
        // second onglet : le bandeau d'en-tete decrit l'etablissement, pas un filtre d'ecran.
        MetricActiveConsentsText.Text = activities
            .Sum(activity => activity.ActiveConsents)
            .ToString(CultureInfo.CurrentCulture);
        MetricWithdrawnText.Text = activities
            .Sum(activity => activity.WithdrawnConsents)
            .ToString(CultureInfo.CurrentCulture);

        await LoadConsentsAsync();
    }

    private async Task LoadConsentsAsync()
    {
        if (context is null)
        {
            return;
        }

        var token = generation;
        var consents = await context.ApiClient.GetConsentsAsync(
            context.ApiBaseUrl,
            (FilterActivityBox.SelectedItem as ProcessingActivityResponse)?.Code,
            OnlyActiveConsentsBox.IsChecked == true);

        if (token == generation)
        {
            ConsentsGrid.ItemsSource = consents;
        }
    }

    private void ClearActivityForm()
    {
        ActivityCodeBox.Clear();
        ActivityNameBox.Clear();
        ActivityPurposeBox.Clear();
        ActivityCategoriesBox.Clear();
        ActivityRecipientsBox.Clear();
        ActivityRetentionBox.Clear();
        ActivityOwnerBox.Clear();
        ActivityUnitBox.Clear();
        LegalBasisBox.SelectedIndex = 0;
    }

    private void ClearConsentForm()
    {
        SubjectReferenceBox.Clear();
        SubjectNameBox.Clear();
        ChannelBox.Clear();
        ConsentUnitBox.Clear();
        GivenOnPicker.SelectedDate = DateTime.Today;
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
