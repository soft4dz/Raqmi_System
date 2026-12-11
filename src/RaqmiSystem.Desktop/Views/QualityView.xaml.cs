using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Quality;
using RaqmiSystem.Domain.Anomalies;
using RaqmiSystem.Domain.Ged;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Module Qualite &amp; reclamations clients (module 18).
///
/// L'ECRAN REPREND LA BOUCLE DU SERVEUR AU LIEU DE LA CONTOURNER. « Premiere reponse faite »
/// s'eteint des qu'elle est enregistree - le serveur refuse de la reecrire, et laisser le bouton
/// allume ferait croire qu'on peut corriger un delai. « Constater et cloturer » ne s'allume QUE
/// sur une reclamation traitee.
///
/// DEUX CLES POUR DEUX GESTES, pas un refus : dans un etablissement de dix salaries, empecher la
/// meme personne de repondre puis de constater serait ingerable - et un garde qu'on contourne en
/// se pretant un compte est pire que pas de garde. La separation se lit dans les colonnes.
/// </summary>
public partial class QualityView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public QualityView()
    {
        InitializeComponent();

        SourceBox.ItemsSource = EnumOption<ComplaintSource>.All;
        CategoryBox.ItemsSource = EnumOption<ComplaintCategory>.All;
        RootCauseBox.ItemsSource = EnumOption<ComplaintRootCause>.All;
        AnomalySeverityBox.ItemsSource = EnumOption<AnomalySeverity>.All;
        CategoryFilterBox.ItemsSource = CategoryFilter.All;

        SourceBox.SelectedIndex = 0;
        CategoryBox.SelectedIndex = 0;
        AnomalySeverityBox.SelectedIndex = 0;
        CategoryFilterBox.SelectedIndex = 0;

        // LA CAUSE N'A PAS DE VALEUR PAR DEFAUT. Preselectionner « Erreur humaine » ou n'importe
        // quelle autre ferait enregistrer cette cause a chaque fois que personne ne touche a la
        // liste, et l'analyse entiere reposerait sur un reflexe d'interface.
        RootCauseBox.SelectedIndex = -1;

        var today = DateTime.Today;
        FromPicker.SelectedDate = today.AddDays(-29);
        ToPicker.SelectedDate = today;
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
        ComplaintsGrid.ItemsSource = null;
        CauseGrid.ItemsSource = null;
        CategoryGrid.ItemsSource = null;
        ClearForm();
        ClearActionFields();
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
        var manage = context?.HasPermission(PermissionCatalog.ComplaintManage) == true;
        var close = context?.HasPermission(PermissionCatalog.ComplaintClose) == true;
        var anomaly = context?.HasPermission(PermissionCatalog.AnomalyManage) == true;
        var selected = ComplaintsGrid.SelectedItem as ComplaintResponse;

        var untreated = selected is { Status: ComplaintStatus.Recue or ComplaintStatus.Affectee };
        var resolved = selected?.Status == ComplaintStatus.Resolue;
        var live = untreated || resolved;

        CreateFormPanel.IsEnabled = manage;

        AssigneeBox.IsEnabled = AssignButton.IsEnabled = manage && live;

        // La premiere reponse ne s'enregistre qu'une fois : le bouton s'eteint des qu'elle existe.
        var canRespond = manage && live && selected?.FirstRespondedAt is null;
        ResponseBox.IsEnabled = RespondButton.IsEnabled = canRespond;

        ResolutionBox.IsEnabled = RootCauseBox.IsEnabled = GestureBox.IsEnabled =
            ResolveButton.IsEnabled = manage && untreated;

        CloseButton.IsEnabled = close && resolved;
        DismissButton.IsEnabled = close && live;
        ClosureBox.IsEnabled = close && live;

        // OUVRIR UNE ANOMALIE EXIGE LES DEUX CLES, comme la route. N'en demander qu'une ici
        // allumerait un bouton que le serveur refuserait.
        AnomalySeverityBox.IsEnabled = OpenAnomalyButton.IsEnabled =
            manage && anomaly && selected is not null && selected.AnomalyReference is null;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    /// <summary>La case change la REQUETE, pas seulement l'affichage : elle recharge.</summary>
    private async void ShowClosedClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void CategoryFilterChanged(object sender, SelectionChangedEventArgs e) => await LoadAsync();

    private async void AnalyseClick(object sender, RoutedEventArgs e) => await Run(LoadStatisticsInnerAsync);

    private void ComplaintSelected(object sender, SelectionChangedEventArgs e)
    {
        // Le panneau suit la ligne selectionnee. Appel non attendu a dessein : le
        // gestionnaire de selection est synchrone, et le panneau gere lui-meme ses
        // erreurs via context.RunAsync - une exception n'y remonterait nulle part.
        _ = Attachments.SetSubjectAsync(
            DocumentSubjectType.Complaint,
            (ComplaintsGrid.SelectedItem as ComplaintResponse)?.Id);

        SelectionHeaderText.Text = ComplaintsGrid.SelectedItem is ComplaintResponse complaint
            ? $"TRAITER {complaint.Reference} — {complaint.Title.ToUpperInvariant()}"
            : "TRAITER LA RÉCLAMATION SÉLECTIONNÉE";

        ApplyPermissions();
    }

    private async void CreateClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (SourceBox.SelectedItem is not EnumOption<ComplaintSource> source
            || CategoryBox.SelectedItem is not EnumOption<ComplaintCategory> category)
        {
            context!.SetStatus("Choisissez par quel canal la réclamation est arrivée et sur quoi elle porte.", true);
            return;
        }

        await context!.ApiClient.CreateComplaintAsync(
            context.ApiBaseUrl,
            new CreateComplaintRequest(
                UnitBox.Text,
                TitleBox.Text,
                DescriptionBox.Text,
                source.Value,
                category.Value,
                NullIfBlank(CustomerBox.Text),
                NullIfBlank(ReservationBox.Text)));

        ClearForm();
        await LoadInnerAsync();
    });

    private async void AssignClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(AssigneeBox.Text))
        {
            context!.SetStatus("Indiquez à qui la réclamation est confiée.", true);
            return;
        }

        await context!.ApiClient.AssignComplaintAsync(
            context.ApiBaseUrl, complaint.Id, new AssignComplaintRequest(AssigneeBox.Text));

        AssigneeBox.Clear();
        await LoadInnerAsync();
    });

    private async void RespondClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ResponseBox.Text))
        {
            context!.SetStatus("Dites ce qui a été répondu au client.", true);
            return;
        }

        await context!.ApiClient.RespondComplaintAsync(
            context.ApiBaseUrl, complaint.Id, new RespondComplaintRequest(ResponseBox.Text));

        ResponseBox.Clear();
        await LoadInnerAsync();
    });

    private async void ResolveClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(ResolutionBox.Text))
        {
            context!.SetStatus("Dites ce qui a été fait.", true);
            return;
        }

        if (RootCauseBox.SelectedItem is not EnumOption<ComplaintRootCause> cause)
        {
            context!.SetStatus(
                "La cause est obligatoire : sans elle, le même incident se reproduira sans qu'on le voie.", true);
            return;
        }

        decimal? gesture = null;

        if (!string.IsNullOrWhiteSpace(GestureBox.Text))
        {
            if (!TryParseAmount(GestureBox.Text, out var amount))
            {
                context!.SetStatus("Le geste commercial n'est pas un montant valide.", true);
                return;
            }

            gesture = amount;
        }

        await context!.ApiClient.ResolveComplaintAsync(
            context.ApiBaseUrl,
            complaint.Id,
            new ResolveComplaintRequest(ResolutionBox.Text, cause.Value, null, gesture));

        ResolutionBox.Clear();
        GestureBox.Clear();
        RootCauseBox.SelectedIndex = -1;
        await LoadInnerAsync();
    });

    private async void CloseClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint)
            || !TryClosureNote("Dites ce qui a été constaté avant de clôturer."))
        {
            return;
        }

        await context!.ApiClient.CloseComplaintAsync(
            context.ApiBaseUrl, complaint.Id, new CloseComplaintRequest(ClosureBox.Text));

        ClosureBox.Clear();
        await LoadInnerAsync();
    });

    private async void DismissClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint)
            || !TryClosureNote("Le motif est obligatoire pour classer sans suite."))
        {
            return;
        }

        await context!.ApiClient.DismissComplaintAsync(
            context.ApiBaseUrl, complaint.Id, new DismissComplaintRequest(ClosureBox.Text));

        ClosureBox.Clear();
        await LoadInnerAsync();
    });

    private async void OpenAnomalyClick(object sender, RoutedEventArgs e) => await Run(async () =>
    {
        if (!TrySelected(out var complaint))
        {
            return;
        }

        if (AnomalySeverityBox.SelectedItem is not EnumOption<AnomalySeverity> severity)
        {
            context!.SetStatus("Choisissez la gravité de l'anomalie.", true);
            return;
        }

        await context!.ApiClient.OpenComplaintAnomalyAsync(
            context.ApiBaseUrl, complaint.Id, new OpenComplaintAnomalyRequest(severity.Value));

        await LoadInnerAsync();
    });

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var filter = CategoryFilterBox.SelectedItem as CategoryFilter;

        var complaints = await context!.ApiClient.GetComplaintsAsync(
            context.ApiBaseUrl, ShowClosedBox.IsChecked == true, filter?.Value);

        if (token != generation)
        {
            return;
        }

        // La selection est retrouvee PAR IDENTIFIANT apres rechargement : les objets rendus sont
        // neufs, et sans cela l'operateur perdrait sa ligne a chaque action.
        var selectedId = (ComplaintsGrid.SelectedItem as ComplaintResponse)?.Id;
        ComplaintsGrid.ItemsSource = complaints;
        ComplaintsGrid.SelectedItem = selectedId is null
            ? null
            : complaints.FirstOrDefault(complaint => complaint.Id == selectedId);

        // Le bandeau compte ce que la grille montre, jamais une autre population.
        var awaiting = complaints.Count(complaint => complaint.IsAwaitingFirstResponse);

        MetricAwaitingText.Text = awaiting.ToString(CultureInfo.CurrentCulture);
        MetricOpenText.Text = complaints
            .Count(complaint => complaint.Status is ComplaintStatus.Recue or ComplaintStatus.Affectee)
            .ToString(CultureInfo.CurrentCulture);
        MetricToCloseText.Text = complaints
            .Count(complaint => complaint.Status == ComplaintStatus.Resolue)
            .ToString(CultureInfo.CurrentCulture);

        // UN CLIENT SANS REPONSE EST LE SEUL CHIFFRE QUI PASSE EN ROUGE. Peindre aussi « en
        // cours » banaliserait celui-la.
        MetricAwaitingText.SetResourceReference(
            StyleProperty, awaiting > 0 ? "MetricValueAlertText" : "MetricValueText");

        await LoadStatisticsInnerAsync();
    }

    private async Task LoadStatisticsInnerAsync()
    {
        var token = generation;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = FromPicker.SelectedDate is DateTime start ? DateOnly.FromDateTime(start) : today.AddDays(-29);
        var to = ToPicker.SelectedDate is DateTime end ? DateOnly.FromDateTime(end) : today;

        if (to < from)
        {
            context!.SetStatus("La fin de période précède son début.", true);
            return;
        }

        var statistics = await context!.ApiClient.GetComplaintStatisticsAsync(context.ApiBaseUrl, from, to);

        if (token != generation)
        {
            return;
        }

        CauseGrid.ItemsSource = statistics.ByRootCause;
        CategoryGrid.ItemsSource = statistics.ByCategory;

        StatReceivedText.Text = statistics.Received.ToString(CultureInfo.CurrentCulture);
        StatAwaitingText.Text = statistics.AwaitingFirstResponse.ToString(CultureInfo.CurrentCulture);
        StatFirstResponseText.Text = Hours(statistics.AverageHoursToFirstResponse);
        StatResolutionText.Text = Hours(statistics.AverageHoursToResolution);
        StatGestureText.Text = statistics.GestureTotal.ToString("N2", CultureInfo.CurrentCulture);

        StatAwaitingText.SetResourceReference(
            StyleProperty, statistics.AwaitingFirstResponse > 0 ? "MetricValueAlertText" : "MetricValueText");

        // Le bandeau d'en-tete montre le delai de la PERIODE ANALYSEE, et son libelle le dit
        // (« 1re REPONSE, 30 J »). Le laisser sur « 30 j » alors que l'operateur a choisi un autre
        // intervalle afficherait un chiffre sous une etiquette fausse.
        MetricFirstResponseText.Text = StatFirstResponseText.Text;
    }

    /// <summary>« — » plutot que « 0 h » : aucune reponse mesuree n'est pas une reponse immediate.</summary>
    private static string Hours(double? value) =>
        value is null ? "—" : value.Value.ToString("N1", CultureInfo.CurrentCulture) + " h";

    private bool TrySelected(out ComplaintResponse complaint)
    {
        if (ComplaintsGrid.SelectedItem is ComplaintResponse selected)
        {
            complaint = selected;
            return true;
        }

        context!.SetStatus("Sélectionnez une réclamation dans la file.", true);
        complaint = null!;

        return false;
    }

    private bool TryClosureNote(string message)
    {
        if (!string.IsNullOrWhiteSpace(ClosureBox.Text))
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
        CustomerBox.Clear();
        ReservationBox.Clear();
        SourceBox.SelectedIndex = 0;
        CategoryBox.SelectedIndex = 0;
    }

    private void ClearActionFields()
    {
        AssigneeBox.Clear();
        ResponseBox.Clear();
        ResolutionBox.Clear();
        GestureBox.Clear();
        ClosureBox.Clear();
        RootCauseBox.SelectedIndex = -1;
    }

    private static bool TryParseAmount(string text, out decimal value)
    {
        var trimmed = text.Trim();

        return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.CurrentCulture, out value)
            || decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    private static string? NullIfBlank(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Option du filtre de sujet. <see cref="EnumOption{TEnum}"/> ne peut pas porter « Tous les
    /// sujets » : il enumere les valeurs declarees, et l'absence de filtre n'en est pas une.
    /// </summary>
    private sealed record CategoryFilter(ComplaintCategory? Value, string Label)
    {
        public static IReadOnlyList<CategoryFilter> All { get; } =
            new[] { new CategoryFilter(null, "Tous les sujets") }
                .Concat(EnumOption<ComplaintCategory>.All
                    .Select(option => new CategoryFilter(option.Value, option.Label)))
                .ToList();
    }
}
