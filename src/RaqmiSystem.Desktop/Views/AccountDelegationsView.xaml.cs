using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Domain.Approvals;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Mes délégations (module 1.9, domaine 01 Mon espace) : confier ses validations pendant une
/// absence, voir celles qu'on vous confie, révoquer.
///
/// LE SERVEUR DÉCIDE DE TOUT CE QUI SE VÉRIFIE EN BASE - rôles détenus en propre, droit de décider
/// du délégataire, périmètre d'unités, chevauchement. L'écran ne propose que des choix plausibles
/// (ses propres rôles, des comptes qui décident) et rappelle la règle des 90 jours avant
/// l'aller-retour ; le message du serveur fait foi pour le reste.
/// </summary>
public partial class AccountDelegationsView : UserControl
{
    private ModuleViewContext? context;

    private ApprovalDelegationsResponse? shown;

    private int generation;

    private bool busy;

    public AccountDelegationsView() => InitializeComponent();

    public void Initialize(ModuleViewContext value) => context = value;

    public void ResetState()
    {
        generation++;
        shown = null;
        DelegatorComboBox.ItemsSource = null;
        DelegateComboBox.ItemsSource = null;
        RoleComboBox.ItemsSource = null;
        StartDatePicker.SelectedDate = null;
        EndDatePicker.SelectedDate = null;
        ReasonTextBox.Text = string.Empty;
        DelegationsDataGrid.ItemsSource = null;
        ShowPastCheckBox.IsChecked = false;
        CountText.Text = string.Empty;
        PeriodText.Text = string.Empty;
        DetailText.Text = string.Empty;
        NoRoleText.Visibility = Visibility.Collapsed;
        DelegatorPanel.Visibility = Visibility.Collapsed;
        RefreshButtons();
    }

    public Task LoadAsync() => Run(ReloadAsync);

    private async Task ReloadAsync(Guid? selectId)
    {
        var current = context!;
        var token = generation;
        var response = await current.ApiClient.GetApprovalDelegationsAsync(current.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        Show(response, selectId);
    }

    private Task ReloadAsync() => ReloadAsync(null);

    private void Show(ApprovalDelegationsResponse response, Guid? selectId)
    {
        var previousDelegator = (DelegatorComboBox.SelectedItem as AccountChoice)?.UserName;
        shown = response;

        var canCreate = response.Delegators.Count > 0;
        NoRoleText.Visibility = canCreate ? Visibility.Collapsed : Visibility.Visible;
        FormPanel.IsEnabled = canCreate;
        DelegatorPanel.Visibility = response.CanManageOthers ? Visibility.Visible : Visibility.Collapsed;

        RulesText.Text =
            $"Le délégataire doit pouvoir décider des validations et voir toutes vos unités. {response.MaxDays} jours au plus, " +
            "à partir d'aujourd'hui. Une délégation reçue ne se délègue pas à son tour.";

        var delegators = response.Delegators
            .Select(option => new AccountChoice(option.UserName, option.DisplayName, option.DeciderRoles))
            .ToList();

        DelegatorComboBox.ItemsSource = delegators;
        DelegatorComboBox.SelectedItem =
            delegators.FirstOrDefault(choice => SameUser(choice.UserName, previousDelegator))
            ?? delegators.FirstOrDefault(choice => SameUser(choice.UserName, response.CurrentUserName))
            ?? delegators.FirstOrDefault();

        RefreshDelegateAndRoleChoices();

        var today = response.Today.ToDateTime(TimeOnly.MinValue);
        StartDatePicker.DisplayDateStart = today;
        EndDatePicker.DisplayDateStart = today;
        StartDatePicker.SelectedDate ??= today;

        RefreshList(selectId);
        RefreshPeriodText();
    }

    // ------------------------------------------------------------------ formulaire

    private void DelegatorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshDelegateAndRoleChoices();
    }

    private void FormField_Changed(object sender, SelectionChangedEventArgs e) => RefreshButtons();

    private void DatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e) => RefreshPeriodText();

    /// <summary>
    /// Le délégataire ne peut pas être le délégant, et les rôles proposés sont ceux que le
    /// délégant détient en propre : changer de délégant recompose les deux listes.
    /// </summary>
    private void RefreshDelegateAndRoleChoices()
    {
        if (shown is null)
        {
            return;
        }

        var delegator = DelegatorComboBox.SelectedItem as AccountChoice;
        var previousDelegate = (DelegateComboBox.SelectedItem as AccountChoice)?.UserName;
        var previousRole = (RoleComboBox.SelectedItem as RoleChoice)?.Value;

        var delegates = shown.Delegates
            .Where(option => !SameUser(option.UserName, delegator?.UserName))
            .Select(option => new AccountChoice(option.UserName, option.DisplayName, option.DeciderRoles))
            .ToList();

        DelegateComboBox.ItemsSource = delegates;
        DelegateComboBox.SelectedItem = delegates.FirstOrDefault(choice => SameUser(choice.UserName, previousDelegate));

        var roles = new List<RoleChoice>();

        if (delegator is not null)
        {
            var labels = string.Join(", ", delegator.Roles.Select(ApprovalDisplay.RoleLabel));
            roles.Add(new RoleChoice(null, $"Tous les rôles de validation ({labels})"));
            roles.AddRange(delegator.Roles.Select(role => new RoleChoice(role, ApprovalDisplay.RoleLabel(role))));
        }

        RoleComboBox.ItemsSource = roles;
        RoleComboBox.SelectedItem = roles.FirstOrDefault(choice => choice.Value == previousRole) ?? roles.FirstOrDefault();

        RefreshButtons();
    }

    private void RefreshPeriodText()
    {
        var start = StartDatePicker.SelectedDate;
        var end = EndDatePicker.SelectedDate;
        var maxDays = shown?.MaxDays ?? ApprovalDelegation.MaxDays;

        if (start is null || end is null)
        {
            PeriodText.Text = $"Bornes comprises, {maxDays} jours au plus.";
        }
        else if (end < start)
        {
            PeriodText.Text = "La fin précède le début.";
        }
        else
        {
            var days = (int)(end.Value.Date - start.Value.Date).TotalDays + 1;
            PeriodText.Text = days > maxDays
                ? $"{days} jours : c'est plus que les {maxDays} jours permis."
                : days == 1 ? "1 jour." : $"{days} jours, bornes comprises.";
        }

        RefreshButtons();
    }

    private async void CreateClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || shown is null)
        {
            return;
        }

        if (DelegatorComboBox.SelectedItem is not AccountChoice delegator)
        {
            current.SetStatus("Choisissez le compte dont les validations sont confiées.", isError: true);
            return;
        }

        if (DelegateComboBox.SelectedItem is not AccountChoice delegate_)
        {
            current.SetStatus("Choisissez le collègue à qui confier les validations.", isError: true);
            return;
        }

        if (StartDatePicker.SelectedDate is not { } start || EndDatePicker.SelectedDate is not { } end)
        {
            current.SetStatus("Indiquez le premier et le dernier jour de la délégation.", isError: true);
            return;
        }

        var startsOn = DateOnly.FromDateTime(start);
        var endsOn = DateOnly.FromDateTime(end);

        if (endsOn < startsOn)
        {
            current.SetStatus("La fin de la délégation précède son début.", isError: true);
            return;
        }

        if (endsOn.DayNumber - startsOn.DayNumber + 1 > shown.MaxDays)
        {
            current.SetStatus($"Une délégation dure {shown.MaxDays} jours au plus.", isError: true);
            return;
        }

        var role = RoleComboBox.SelectedItem as RoleChoice;
        var forSelf = SameUser(delegator.UserName, shown.CurrentUserName);
        var reason = string.IsNullOrWhiteSpace(ReasonTextBox.Text) ? null : ReasonTextBox.Text.Trim();

        // Acte engageant : à partir du premier jour, le délégataire décide pour le compte du
        // délégant. Confirmation gabarit, défaut sur Non.
        var question =
            $"Confier à {delegate_.DisplayName} {(forSelf ? "vos validations" : $"les validations de {delegator.DisplayName}")}" +
            $" du {FormatDay(startsOn)} au {FormatDay(endsOn)} inclus ?\n\n" +
            $"Rôle : {role?.Label ?? "tous les rôles de validation"}.\n" +
            $"{delegate_.DisplayName} décidera les étapes concernées pour le compte de {(forSelf ? "vous" : delegator.DisplayName)}, " +
            "et la décision portera les deux noms.";

        if (!Confirm(question, "Déléguer les validations"))
        {
            return;
        }

        await Run(async () =>
        {
            var created = await current.ApiClient.CreateApprovalDelegationAsync(
                current.ApiBaseUrl,
                new CreateApprovalDelegationRequest(
                    delegate_.UserName,
                    role?.Value,
                    startsOn,
                    endsOn,
                    reason,
                    forSelf ? null : delegator.UserName));

            ReasonTextBox.Text = string.Empty;
            EndDatePicker.SelectedDate = null;

            await ReloadAsync(created.Id);

            current.SetStatus($"Délégation enregistrée : {created.DelegateDisplayName} est prévenu dans ses alertes.");
        });
    }

    // ------------------------------------------------------------------ liste

    private void ShowPastCheckBox_Click(object sender, RoutedEventArgs e)
    {
        RefreshList((DelegationsDataGrid.SelectedItem as DelegationRow)?.Id);
    }

    private void DelegationsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = DelegationsDataGrid.SelectedItem as DelegationRow;

        DetailText.Text = selected?.Detail ?? string.Empty;
        RefreshButtons();
    }

    private void RefreshList(Guid? selectId)
    {
        if (shown is null)
        {
            DelegationsDataGrid.ItemsSource = null;
            return;
        }

        var showPast = ShowPastCheckBox.IsChecked == true;

        var rows = shown.Delegations
            .Where(delegation => showPast
                || delegation.Status is ApprovalDelegationStatus.Active or ApprovalDelegationStatus.Upcoming)
            .Select(delegation => DelegationRow.From(delegation, shown.CurrentUserName))
            .ToList();

        DelegationsDataGrid.ItemsSource = rows;
        DelegationsDataGrid.SelectedItem = rows.FirstOrDefault(row => row.Id == selectId);

        ListHintText.Text = showPast
            ? "Toutes les délégations, y compris terminées et révoquées : elles restent comme trace de qui a pu décider pour qui."
            : "Les délégations en cours et à venir. Une délégation se révoque à tout moment ; elle ne se modifie pas.";

        var active = shown.Delegations.Count(delegation => delegation.Status == ApprovalDelegationStatus.Active);
        CountText.Text = active switch
        {
            0 => "Aucune délégation active",
            1 => "1 délégation active",
            _ => $"{active.ToString(CultureInfo.CurrentCulture)} délégations actives"
        };

        DetailText.Text = (DelegationsDataGrid.SelectedItem as DelegationRow)?.Detail ?? string.Empty;
        RefreshButtons();
    }

    private async void RevokeClick(object sender, RoutedEventArgs e)
    {
        var current = context;

        if (current is null || DelegationsDataGrid.SelectedItem is not DelegationRow selected || !selected.CanRevoke)
        {
            return;
        }

        var question =
            $"Révoquer la délégation de {selected.Delegator} à {selected.Delegate} ?\n\n" +
            $"{selected.Delegate} ne pourra plus décider pour le compte de {selected.Delegator}, dès maintenant. " +
            "Les décisions déjà prises restent acquises.";

        if (!Confirm(question, "Révoquer la délégation"))
        {
            return;
        }

        await Run(async () =>
        {
            var revoked = await current.ApiClient.RevokeApprovalDelegationAsync(current.ApiBaseUrl, selected.Id);

            await ReloadAsync(revoked.Id);

            current.SetStatus($"Délégation révoquée : {revoked.DelegateDisplayName} ne décide plus pour le compte de {revoked.DelegatorDisplayName}.");
        });
    }

    // ------------------------------------------------------------------ transverse

    private async Task Run(Func<Task> action)
    {
        if (context?.CurrentUserId is null || busy)
        {
            return;
        }

        busy = true;
        RefreshButtons();

        try
        {
            await context.RunAsync(action);
        }
        finally
        {
            busy = false;
            RefreshButtons();
        }
    }

    private void RefreshButtons()
    {
        var canCreate = shown is { Delegators.Count: > 0 };

        CreateButton.IsEnabled = !busy
            && canCreate
            && DelegatorComboBox.SelectedItem is AccountChoice
            && DelegateComboBox.SelectedItem is AccountChoice
            && StartDatePicker.SelectedDate is not null
            && EndDatePicker.SelectedDate is not null;

        RevokeButton.IsEnabled = !busy && DelegationsDataGrid.SelectedItem is DelegationRow { CanRevoke: true };

        RevokeButton.ToolTip = DelegationsDataGrid.SelectedItem is DelegationRow { CanRevoke: false }
            ? "Seul le délégant, ou un administrateur, révoque une délégation en cours ou à venir."
            : null;
    }

    // Gabarit de confirmation des actes engageants : fenêtre propriétaire, icône d'avertissement,
    // défaut sur Non - la touche Entrée ne suffit jamais à engager l'action.
    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private static bool SameUser(string? left, string? right) =>
        left is not null && right is not null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static string FormatDay(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.CurrentCulture);

    private sealed record AccountChoice(string UserName, string DisplayName, IReadOnlyList<string> Roles)
    {
        public string Display => $"{DisplayName}  ({UserName})";
    }

    private sealed record RoleChoice(string? Value, string Label);

    private sealed record DelegationRow(
        Guid Id,
        string Direction,
        string Delegator,
        string Delegate,
        string RoleDisplay,
        string StartsDisplay,
        string EndsDisplay,
        string StatusLabel,
        string Detail,
        bool CanRevoke)
    {
        public static DelegationRow From(ApprovalDelegationResponse delegation, string currentUserName)
        {
            var direction = SameUser(delegation.DelegatorUserName, currentUserName) ? "Donnée"
                : SameUser(delegation.DelegateUserName, currentUserName) ? "Reçue"
                : "Autre compte";

            var status = delegation.Status switch
            {
                ApprovalDelegationStatus.Upcoming => "À venir",
                ApprovalDelegationStatus.Active => "Active",
                ApprovalDelegationStatus.Expired => "Terminée",
                ApprovalDelegationStatus.Revoked => "Révoquée",
                _ => delegation.Status.ToString()
            };

            var detail = $"Créée le {delegation.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm} par {delegation.CreatedBy}.";

            if (delegation.Reason is { } reason)
            {
                detail += $" Motif : {reason}.";
            }

            if (delegation.RevokedAt is { } revokedAt)
            {
                detail += $" Révoquée le {revokedAt.ToLocalTime():dd/MM/yyyy HH:mm} par {delegation.RevokedBy}.";
            }

            return new DelegationRow(
                delegation.Id,
                direction,
                delegation.DelegatorDisplayName,
                delegation.DelegateDisplayName,
                delegation.Role is null ? "Tous" : ApprovalDisplay.RoleLabel(delegation.Role),
                FormatDay(delegation.StartsOn),
                FormatDay(delegation.EndsOn),
                status,
                detail,
                delegation.CanRevoke);
        }
    }
}
