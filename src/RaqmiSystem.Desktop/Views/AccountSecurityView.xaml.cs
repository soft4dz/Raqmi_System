using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using RaqmiSystem.Application.Identity;

namespace RaqmiSystem.Desktop.Views;

/// <summary>
/// Ma securite (module 1.6, domaine 01 Mon espace).
///
/// Le compte est celui du jeton, la session courante aussi : l'ecran n'envoie que l'identifiant
/// d'une session a fermer, et le serveur la cherche PARMI celles de l'appelant.
///
/// LE POSTE COURANT NE SE DECONNECTE PAS D'ICI. Le bouton est grise sur sa ligne : se couper
/// soi-meme depuis cet ecran laisserait la fenetre ouverte sur une session condamnee. C'est le
/// bouton « Se deconnecter » de l'en-tete qui ferme ce poste, cote serveur compris.
/// </summary>
public partial class AccountSecurityView : UserControl
{
    private ModuleViewContext? context;

    private int generation;

    private bool busy;

    public AccountSecurityView() => InitializeComponent();

    /// <summary>
    /// Demande a la fenetre principale d'ouvrir le changement de mot de passe. C'est elle qui
    /// le possede : apres un changement, elle efface les identifiants memorises du poste.
    /// </summary>
    public event EventHandler? ChangePasswordRequested;

    public void Initialize(ModuleViewContext value) => context = value;

    public void ResetState()
    {
        generation++;
        SessionsGrid.ItemsSource = null;
        SignInsGrid.ItemsSource = null;
        TitleText.Text = "Ma sécurité";
        SubtitleText.Text = "Vos connexions, les postes où votre compte est ouvert, votre mot de passe.";
        MetricLastLoginText.Text = "—";
        MetricSessionsText.Text = "—";
        MetricFailuresText.Text = "—";
        MetricLockText.Text = "—";
        MetricPasswordText.Text = "—";
        ApplyState();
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
            ApplyState();
        }
    }

    private SessionRow? Selected() => SessionsGrid.SelectedItem as SessionRow;

    private IEnumerable<SessionRow> Rows() =>
        SessionsGrid.ItemsSource as IEnumerable<SessionRow> ?? [];

    private void ApplyState()
    {
        var selected = Selected();

        RevokeSessionButton.IsEnabled = selected is { IsCurrent: false };
        RevokeSessionButton.ToolTip = selected is { IsCurrent: true }
            ? "C'est ce poste : utilisez « Se déconnecter » dans l'en-tête."
            : null;

        RevokeOthersButton.IsEnabled = Rows().Any(row => !row.IsCurrent);
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void ChangePasswordClick(object sender, RoutedEventArgs e)
    {
        ChangePasswordRequested?.Invoke(this, EventArgs.Empty);

        // Un changement reussi ferme les autres sessions : la liste doit le montrer aussitot.
        await LoadAsync();
    }

    private void SessionSelected(object sender, SelectionChangedEventArgs e)
    {
        SessionSelectionText.Text = Selected() switch
        {
            { IsCurrent: true } => "C'est le poste sur lequel vous travaillez.",
            { } row => $"{row.Station} — ouverte le {row.StartedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture)}",
            null => "Sélectionnez un poste pour le déconnecter."
        };

        ApplyState();
    }

    private async void RevokeSessionClick(object sender, RoutedEventArgs e)
    {
        if (Selected() is not { IsCurrent: false } row)
        {
            return;
        }

        if (!Confirm(
                $"Déconnecter « {row.Station} » ?\n\nCe poste ne pourra plus prolonger sa session et devra se reconnecter, au plus tard dans l'heure.",
                "Déconnecter un poste"))
        {
            return;
        }

        await Run(async () =>
        {
            await context!.ApiClient.RevokeMySessionAsync(context.ApiBaseUrl, row.SessionId);
            context.SetStatus($"Poste « {row.Station} » déconnecté.");
            await LoadInnerAsync();
        });
    }

    private async void RevokeOthersClick(object sender, RoutedEventArgs e)
    {
        var others = Rows().Count(row => !row.IsCurrent);

        if (others == 0)
        {
            return;
        }

        if (!Confirm(
                $"Déconnecter vos {others} autre(s) poste(s) ?\n\nSeul ce poste restera connecté. Les autres devront se reconnecter, au plus tard dans l'heure.",
                "Déconnecter les autres postes"))
        {
            return;
        }

        await Run(async () =>
        {
            var result = await context!.ApiClient.RevokeMyOtherSessionsAsync(context.ApiBaseUrl);
            context.SetStatus(result.RevokedSessionCount switch
            {
                0 => "Aucun autre poste n'était connecté.",
                1 => "Un autre poste a été déconnecté.",
                var count => $"{count} autres postes ont été déconnectés."
            });
            await LoadInnerAsync();
        });
    }

    /// <summary>Rechargement interne, deja sous <see cref="Run"/> : ne le reimbrique pas.</summary>
    private async Task LoadInnerAsync()
    {
        var token = generation;
        var security = await context!.ApiClient.GetMySecurityAsync(context.ApiBaseUrl);
        var sessions = await context.ApiClient.GetMySessionsAsync(context.ApiBaseUrl);

        if (token != generation)
        {
            return;
        }

        var selectedSession = Selected()?.SessionId;
        var sessionRows = sessions.Select(SessionRow.From).ToList();

        SessionsGrid.ItemsSource = sessionRows;
        SessionsGrid.SelectedItem = sessionRows.FirstOrDefault(row => row.SessionId == selectedSession);
        SignInsGrid.ItemsSource = security.RecentSignIns.Select(SignInRow.From).ToList();

        TitleText.Text = "Ma sécurité — " + security.DisplayName;
        SubtitleText.Text = $"Compte {security.UserName}";

        MetricLastLoginText.Text = Format(security.LastLoginAt) ?? "Jamais";
        MetricSessionsText.Text = security.ActiveSessionCount.ToString(CultureInfo.CurrentCulture);
        MetricFailuresText.Text = security.RecentFailedAttempts.ToString(CultureInfo.CurrentCulture);
        MetricLockText.Text = security.LockedOutUntil is { } until
            ? $"Verrouillé jusqu'au {Format(until)}"
            : "Aucun";

        MetricPasswordText.Text = security switch
        {
            { MustChangePassword: true } => "À changer : mot de passe temporaire",
            { PasswordChangedAt: { } changed, PasswordChangedByAdministrator: true } =>
                $"Réinitialisé par un administrateur le {Format(changed)}",
            { PasswordChangedAt: { } changed } => $"Changé le {Format(changed)}",
            _ => "Aucun changement enregistré"
        };

        // DEUX CHIFFRES PASSENT EN ROUGE, et deux seulement : des echecs que l'on n'a peut-etre pas
        // commis, et un verrouillage. Le nombre de postes n'est pas une alerte en soi.
        MetricFailuresText.SetResourceReference(
            StyleProperty, security.RecentFailedAttempts > 0 ? "MetricValueAlertText" : "MetricValueText");

        ApplyState();
    }

    private static string? Format(DateTimeOffset? instant) =>
        instant?.ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture);

    // Gabarit de confirmation des actes engageants (meme forme que RolesView) : fenetre
    // proprietaire, icone d'avertissement, defaut sur Non.
    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);

        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    // ============================== Modeles d'affichage ==============================

    /// <summary>Une ligne « poste connecte ».</summary>
    private sealed record SessionRow(
        Guid SessionId,
        string Station,
        string Version,
        string Address,
        DateTimeOffset StartedAt,
        DateTimeOffset LastRenewedAt,
        DateTimeOffset ExpiresAt,
        bool IsCurrent)
    {
        public static SessionRow From(AccountSessionResponse session) => new(
            session.SessionId,
            session.StationLabel ?? "Poste non identifié",
            session.ClientVersion ?? "—",
            session.IpAddress ?? "—",
            session.StartedAt,
            session.LastRenewedAt,
            session.ExpiresAt,
            session.IsCurrent);
    }

    /// <summary>Une ligne de l'historique des connexions.</summary>
    private sealed record SignInRow(
        DateTimeOffset OccurredAt,
        string OutcomeLabel,
        bool IsFailure,
        string Station,
        string Address)
    {
        public static SignInRow From(AccountSignInEvent signIn) => new(
            signIn.OccurredAt,
            signIn.Outcome switch
            {
                AccountSignInOutcome.Succeeded => "Réussie",
                AccountSignInOutcome.WrongPassword => "Mot de passe refusé",
                AccountSignInOutcome.LockedOut => "Compte verrouillé",
                _ => signIn.Outcome.ToString()
            },
            signIn.Outcome != AccountSignInOutcome.Succeeded,
            signIn.StationLabel ?? "—",
            signIn.IpAddress ?? "—");
    }
}
