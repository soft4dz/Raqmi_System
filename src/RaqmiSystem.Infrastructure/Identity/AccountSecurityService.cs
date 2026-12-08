using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Identity;

/// <summary>
/// Serveur de « Ma securite » (voir <see cref="IAccountSecurityService"/>).
///
/// LES DATES DES JETONS SE COMPARENT EN MEMOIRE. Les colonnes de refresh_tokens n'ont pas le
/// convertisseur UtcInstant, et le fournisseur SQLite des tests refuse alors toute comparaison ou
/// tout tri sur un DateTimeOffset (voir AccountService.ChangePasswordAsync). La base ne filtre
/// donc que sur le compte, la session et « non revoque » ; l'expiration est jugee ici, par
/// <see cref="RefreshToken.IsActive"/>, comme partout ailleurs.
/// </summary>
public sealed class AccountSecurityService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter) : IAccountSecurityService
{
    /// <summary>Profondeur de l'historique des connexions affiche.</summary>
    public const int SignInHistoryDepth = 30;

    private const string AuditEntityName = "security.refresh_tokens";

    private const string AccountNotFound = "Compte introuvable.";

    private const string SessionNotFound = "Session introuvable ou déjà fermée.";

    private const string CurrentSessionUnknown =
        "Votre session a été ouverte avant cette version : reconnectez-vous pour pouvoir déconnecter les autres postes.";

    private static readonly Dictionary<string, AccountSignInOutcome> SignInActions = new(StringComparer.Ordinal)
    {
        ["auth.login.success"] = AccountSignInOutcome.Succeeded,
        ["auth.login.failed"] = AccountSignInOutcome.WrongPassword,
        ["auth.login.locked_out"] = AccountSignInOutcome.LockedOut
    };

    private static readonly string[] SignInActionNames = SignInActions.Keys.ToArray();

    private const string PasswordChangedAction = "security.account.password_changed";

    private const string PasswordResetAction = "security.user.password_reset";

    public async Task<ApplicationResult<AccountSecurityResponse>> GetOverviewAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);

        if (user is null)
        {
            return ApplicationResult<AccountSecurityResponse>.NotFound(AccountNotFound);
        }

        var now = DateTimeOffset.UtcNow;

        // L'historique est lu par IDENTIFIANT de compte, jamais par nom : une tentative sur un
        // identifiant inconnu n'a pas de compte et n'appartient a personne.
        var signInRows = await dbContext.AuditLogs
            .AsNoTracking()
            .Where(entry => entry.UserId == userId && SignInActionNames.Contains(entry.Action))
            .OrderByDescending(entry => entry.OccurredAt)
            .Take(SignInHistoryDepth)
            .Select(entry => new { entry.Action, entry.IpAddress, entry.DetailsJson, entry.OccurredAt })
            .ToListAsync(cancellationToken);

        var signIns = signInRows
            .Select(row => new AccountSignInEvent(
                BusinessClock.ToBusinessTime(row.OccurredAt),
                SignInActions[row.Action],
                row.IpAddress,
                ReadStation(row.DetailsJson)))
            .ToList();

        // Le changement par le titulaire est trace sur son compte (entity_id), la reinitialisation
        // par un administrateur aussi : les deux disent « depuis quand ce mot de passe est le bon ».
        var userKey = userId.ToString();

        var lastPasswordChange = await dbContext.AuditLogs
            .AsNoTracking()
            .Where(entry => entry.EntityId == userKey
                && (entry.Action == PasswordChangedAction || entry.Action == PasswordResetAction))
            .OrderByDescending(entry => entry.OccurredAt)
            .Select(entry => new { entry.Action, entry.OccurredAt })
            .FirstOrDefaultAsync(cancellationToken);

        var sessions = await LoadActiveSessionsAsync(userId, now, cancellationToken);

        return ApplicationResult<AccountSecurityResponse>.Success(new AccountSecurityResponse(
            user.UserName,
            user.DisplayName,
            user.LastLoginAt is { } lastLogin ? BusinessClock.ToBusinessTime(lastLogin) : null,
            user.FailedLoginAttempts,
            user.IsLockedOut(now) ? BusinessClock.ToBusinessTime(user.LockedOutUntil!.Value) : null,
            user.MustChangePassword,
            lastPasswordChange is null ? null : BusinessClock.ToBusinessTime(lastPasswordChange.OccurredAt),
            lastPasswordChange?.Action == PasswordResetAction,
            sessions.Count,
            signIns));
    }

    public async Task<ApplicationResult<IReadOnlyList<AccountSessionResponse>>> GetSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var sessions = await LoadActiveSessionsAsync(userId, now, cancellationToken);

        // La session courante en tete, puis la plus recemment active : c'est l'ordre dans lequel
        // on cherche « est-ce bien moi ? ».
        IReadOnlyList<AccountSessionResponse> rows = sessions
            .Select(token => new AccountSessionResponse(
                token.SessionId,
                BusinessClock.ToBusinessTime(token.SessionStartedAt),
                BusinessClock.ToBusinessTime(token.CreatedAt),
                BusinessClock.ToBusinessTime(token.ExpiresAt),
                token.StationKey,
                token.StationLabel,
                token.ClientVersion,
                token.IpAddress,
                token.SessionId == currentSessionId))
            .OrderByDescending(row => row.IsCurrent)
            .ThenByDescending(row => row.LastRenewedAt)
            .ToList();

        return ApplicationResult<IReadOnlyList<AccountSessionResponse>>.Success(rows);
    }

    public async Task<ApplicationResult<RevokeSessionsResponse>> RevokeSessionAsync(
        Guid userId,
        Guid sessionId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;

        // Le compte fait partie du filtre : une session d'un autre compte est « introuvable »,
        // exactement comme une session qui n'existe pas.
        var tokens = await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId && token.SessionId == sessionId && token.RevokedAt == null)
            .ToListAsync(cancellationToken);

        var active = tokens
            .Where(token => token.IsActive(now))
            .OrderByDescending(token => token.CreatedAt)
            .FirstOrDefault();

        if (active is null)
        {
            return ApplicationResult<RevokeSessionsResponse>.NotFound(SessionNotFound);
        }

        // Une seule instruction, comme la rotation (AuthenticationService.RefreshAsync) : un
        // renouvellement concurrent a soit deja tourne son jeton dans une ligne que cette mise a
        // jour couvre (meme session), soit perd le sien ici.
        await dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.SessionId == sessionId && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), cancellationToken);

        await WriteAuditAsync(
            "account.session.revoked",
            context,
            active.Id.ToString(),
            new { SessionId = sessionId, Station = active.StationLabel, active.IpAddress },
            cancellationToken);

        return ApplicationResult<RevokeSessionsResponse>.Success(
            new RevokeSessionsResponse(1, BusinessClock.ToBusinessTime(now)));
    }

    public async Task<ApplicationResult<RevokeSessionsResponse>> RevokeOtherSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (currentSessionId is not { } current)
        {
            return ApplicationResult<RevokeSessionsResponse>.Validation(CurrentSessionUnknown);
        }

        var now = DateTimeOffset.UtcNow;

        var others = (await LoadActiveSessionsAsync(userId, now, cancellationToken))
            .Where(token => token.SessionId != current)
            .ToList();

        // Les jetons expires jamais tournes sont couverts aussi : les marquer revoques ne change
        // rien a leur sort, et garde l'operation en une seule instruction.
        await dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.SessionId != current && token.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, now), cancellationToken);

        await WriteAuditAsync(
            "account.session.revoked_others",
            context,
            null,
            new
            {
                KeptSessionId = current,
                RevokedSessionCount = others.Count,
                Stations = others.Select(token => token.StationLabel).Where(label => label is not null).Distinct().ToArray()
            },
            cancellationToken);

        return ApplicationResult<RevokeSessionsResponse>.Success(
            new RevokeSessionsResponse(others.Count, BusinessClock.ToBusinessTime(now)));
    }

    /// <summary>
    /// Une ligne par session encore renouvelable : son jeton le plus recent. Plusieurs jetons
    /// actifs dans une meme session ne devraient pas exister (la rotation consomme le precedent) ;
    /// si une course en laissait deux, la session reste une seule ligne.
    /// </summary>
    private async Task<List<RefreshToken>> LoadActiveSessionsAsync(
        Guid userId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var tokens = await dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ToListAsync(cancellationToken);

        return tokens
            .Where(token => token.IsActive(now))
            .GroupBy(token => token.SessionId)
            .Select(group => group.OrderByDescending(token => token.CreatedAt).First())
            .ToList();
    }

    private static string? ReadStation(string? detailsJson)
    {
        if (string.IsNullOrWhiteSpace(detailsJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(detailsJson);

            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("station", out var station)
                && station.ValueKind == JsonValueKind.String
                    ? station.GetString()
                    : null;
        }
        catch (JsonException)
        {
            // Un detail illisible ne doit pas priver la personne de son historique.
            return null;
        }
    }

    private Task WriteAuditAsync(
        string action,
        OperationContext context,
        string? entityId,
        object details,
        CancellationToken cancellationToken)
    {
        return auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                AuditEntityName,
                entityId,
                context.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }
}
