using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Identity;

/// <summary>
/// Serveur de « Mes favoris » (voir <see cref="IAccountFavoritesService"/>).
///
/// LA VISIBILITÉ EST RECALCULÉE À CHAQUE LECTURE, comme l'écran d'accueil des préférences : un
/// favori dont le compte a perdu le droit disparaît de la réponse sans quitter la base, et revient
/// à sa place si le droit revient. Le remplacement de la liste ne touche jamais ces favoris
/// masqués (<see cref="UserFavorite.Arrange"/>).
/// </summary>
public sealed class AccountFavoritesService(
    RaqmiDbContext dbContext,
    ICurrentPermissions permissions,
    IAuditLogWriter auditLogWriter) : IAccountFavoritesService
{
    private const string AuditEntityName = "security.user_favorites";

    private const string AccountRequired = "Compte introuvable.";

    private const string UnknownScreen =
        "Cet écran n'existe pas ou vous n'avez pas le droit de l'ouvrir : il ne peut pas être un favori.";

    public async Task<ApplicationResult<AccountFavoritesResponse>> GetAsync(
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId)
        {
            return ApplicationResult<AccountFavoritesResponse>.NotFound(AccountRequired);
        }

        var stored = await LoadStoredAsync(userId, tracking: false, cancellationToken);

        return ApplicationResult<AccountFavoritesResponse>.Success(
            Map(stored.Select(favorite => favorite.ScreenId).ToList(), OpenableById()));
    }

    public async Task<ApplicationResult<AccountFavoritesResponse>> UpdateAsync(
        UpdateAccountFavoritesRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId)
        {
            return ApplicationResult<AccountFavoritesResponse>.NotFound(AccountRequired);
        }

        if (!await dbContext.Users.AnyAsync(user => user.Id == userId, cancellationToken))
        {
            return ApplicationResult<AccountFavoritesResponse>.NotFound(AccountRequired);
        }

        var openable = OpenableById();
        var requested = (request.ScreenIds ?? []).Select(id => id?.Trim() ?? string.Empty).ToList();

        // Un écran inconnu ou interdit ne s'épingle pas : le refuser ici, avant l'arrangement, évite
        // qu'un identifiant non vide mais faux prenne la place d'un favori.
        if (requested.Any(id => id.Length > 0 && !openable.ContainsKey(id)))
        {
            return ApplicationResult<AccountFavoritesResponse>.Validation(UnknownScreen);
        }

        var stored = await LoadStoredAsync(userId, tracking: true, cancellationToken);
        var before = stored.Select(favorite => favorite.ScreenId).ToList();

        IReadOnlyList<string> arranged;

        try
        {
            arranged = UserFavorite.Arrange(before, requested, openable.ContainsKey);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<AccountFavoritesResponse>.Validation(FirstSentence(exception.Message));
        }

        if (arranged.SequenceEqual(before, StringComparer.Ordinal))
        {
            // Rien ne change : ni écriture, ni trace. Rejouer la même requête est sans effet.
            return ApplicationResult<AccountFavoritesResponse>.Success(Map(before, openable));
        }

        var now = DateTimeOffset.UtcNow;
        var byScreen = stored.ToDictionary(favorite => favorite.ScreenId, StringComparer.Ordinal);
        var kept = arranged.ToHashSet(StringComparer.Ordinal);

        foreach (var favorite in stored.Where(favorite => !kept.Contains(favorite.ScreenId)))
        {
            dbContext.Remove(favorite);
        }

        for (var position = 0; position < arranged.Count; position++)
        {
            if (byScreen.TryGetValue(arranged[position], out var existing))
            {
                existing.MoveTo(position);
            }
            else
            {
                dbContext.Add(new UserFavorite(userId, arranged[position], position, now));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var added = arranged.Except(before, StringComparer.Ordinal).ToList();
        var removed = before.Except(arranged, StringComparer.Ordinal).ToList();

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                "account.favorites.updated",
                AuditEntityName,
                userId.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(new { added, removed, count = arranged.Count })),
            cancellationToken);

        return ApplicationResult<AccountFavoritesResponse>.Success(Map(arranged, openable));
    }

    private Task<List<UserFavorite>> LoadStoredAsync(Guid userId, bool tracking, CancellationToken cancellationToken)
    {
        var query = dbContext.Set<UserFavorite>().Where(favorite => favorite.UserId == userId);

        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        // Départage sur l'identifiant, pas sur la date : SQLite, qui porte la suite de tests, ne
        // trie pas un DateTimeOffset.
        return query
            .OrderBy(favorite => favorite.Position)
            .ThenBy(favorite => favorite.ScreenId)
            .ToListAsync(cancellationToken);
    }

    private Dictionary<string, HomeScreenChoice> OpenableById() =>
        AccountScreens.Openable(permissions).ToDictionary(screen => screen.Key, StringComparer.Ordinal);

    private static AccountFavoritesResponse Map(
        IReadOnlyList<string> screenIds,
        IReadOnlyDictionary<string, HomeScreenChoice> openable)
    {
        var visible = screenIds
            .Where(openable.ContainsKey)
            .Select(id => openable[id])
            .Select(screen => new FavoriteScreen(screen.Key, screen.TabIndex, screen.Label, screen.Path))
            .ToList();

        return new AccountFavoritesResponse(visible, screenIds.Count - visible.Count, UserFavorite.MaxVisible);
    }

    // Les messages d'ArgumentException se terminent par « (Parameter 'x') » : utile au
    // développeur, illisible pour le compte.
    private static string FirstSentence(string message)
    {
        var marker = message.IndexOf(" (Parameter", StringComparison.Ordinal);
        return marker > 0 ? message[..marker] : message;
    }
}
