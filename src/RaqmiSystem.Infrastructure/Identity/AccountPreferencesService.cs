using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Alerts;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Navigation;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Identity;

/// <summary>
/// Serveur de « Mes préférences » (voir <see cref="IAccountPreferencesService"/>).
///
/// LES CHOIX SONT RECALCULES A CHAQUE LECTURE. Une permission retirée ou une affectation d'unité
/// supprimée ne réécrit pas la préférence en base - l'administrateur n'a pas à savoir qu'elle
/// existe - mais la lecture cesse aussitôt de l'appliquer : l'écran choisi n'est plus ouvert, et
/// l'unité retombe sur la première unité permise. Le compte le voit dans son écran.
///
/// LE PERIMETRE EST LU EN BASE, pas dans le jeton : une affectation retirée il y a cinq minutes
/// doit déjà compter, sans attendre le renouvellement du jeton.
/// </summary>
public sealed class AccountPreferencesService(
    RaqmiDbContext dbContext,
    ICurrentPermissions permissions,
    IUnitScopeProvider unitScopeProvider,
    IEnumerable<IAlertSource> alertSources,
    IAuditLogWriter auditLogWriter) : IAccountPreferencesService
{
    private const string AuditEntityName = "security.user_preferences";

    private const string AccountRequired = "Compte introuvable.";

    private const string UnknownHomeScreen =
        "Cet écran n'existe pas ou vous n'avez pas le droit de l'ouvrir : il ne peut pas être votre écran d'accueil.";

    private const string UnitOutOfScope =
        "Cette unité n'est pas active ou ne fait pas partie de vos affectations.";

    public async Task<ApplicationResult<AccountPreferencesResponse>> GetAsync(
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId)
        {
            return ApplicationResult<AccountPreferencesResponse>.NotFound(AccountRequired);
        }

        var preferences = await dbContext.Set<UserPreferences>()
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        var choices = await LoadChoicesAsync(userId, cancellationToken);

        return ApplicationResult<AccountPreferencesResponse>.Success(Map(preferences, choices));
    }

    public async Task<ApplicationResult<AccountPreferencesResponse>> UpdateAsync(
        UpdateAccountPreferencesRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (context.UserId is not { } userId)
        {
            return ApplicationResult<AccountPreferencesResponse>.NotFound(AccountRequired);
        }

        if (!await dbContext.Users.AnyAsync(user => user.Id == userId, cancellationToken))
        {
            return ApplicationResult<AccountPreferencesResponse>.NotFound(AccountRequired);
        }

        var choices = await LoadChoicesAsync(userId, cancellationToken);

        var homeScreenKey = string.IsNullOrWhiteSpace(request.HomeScreenKey) ? null : request.HomeScreenKey.Trim();

        if (homeScreenKey is not null && choices.Screens.All(screen => screen.Key != homeScreenKey))
        {
            return ApplicationResult<AccountPreferencesResponse>.Validation(UnknownHomeScreen);
        }

        var unitCode = string.IsNullOrWhiteSpace(request.DefaultUnitCode) ? null : request.DefaultUnitCode.Trim();

        if (unitCode is not null
            && choices.Units.All(unit => !string.Equals(unit.Code, unitCode, StringComparison.OrdinalIgnoreCase)))
        {
            return ApplicationResult<AccountPreferencesResponse>.Validation(UnitOutOfScope);
        }

        var now = DateTimeOffset.UtcNow;

        var preferences = await dbContext.Set<UserPreferences>()
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        var before = preferences is null ? null : Snapshot(preferences);

        if (preferences is null)
        {
            preferences = new UserPreferences(userId, now);
            dbContext.Add(preferences);
        }

        try
        {
            preferences.Update(
                homeScreenKey,
                unitCode,
                request.Appearance,
                request.Density,
                request.NumberFormat ?? NumberFormatPreference.Windows,
                request.MutedAlertKinds ?? [],
                now);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<AccountPreferencesResponse>.Validation(FirstSentence(exception.Message));
        }

        var after = Snapshot(preferences);
        var changed = after
            .Where(entry => before is null || !Equals(before[entry.Key], entry.Value))
            .Select(entry => entry.Key)
            .ToList();

        await dbContext.SaveChangesAsync(cancellationToken);

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                "account.preferences.updated",
                AuditEntityName,
                userId.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(new { changed })),
            cancellationToken);

        return ApplicationResult<AccountPreferencesResponse>.Success(Map(preferences, choices));
    }

    // ------------------------------------------------------------------ choix permis

    private sealed record Choices(
        IReadOnlyList<HomeScreenChoice> Screens,
        IReadOnlyList<DefaultUnitChoice> Units,
        bool IsUnitScopeRestricted,
        IReadOnlyList<Domain.Alerts.AlertSourceKind> MuteableKinds);

    private async Task<Choices> LoadChoicesAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Les écrans : chemins primaires ouvrables de l'arbre dont le compte a la permission de
        // lecture - exactement ce que la barre latérale lui laisse ouvrir.
        var screens = FunctionalArchitectureCatalog.PrimaryPaths
            .Where(path => path.Screen.LegacyTabIndex is not null && permissions.Has(path.Screen.ReadPermissionKey))
            .Select(path => new HomeScreenChoice(
                path.Screen.Id,
                path.Screen.LegacyTabIndex!.Value,
                path.Screen.Label,
                $"{path.Domain.Label} › {path.Module.Label}"))
            .ToList();

        var scope = await unitScopeProvider.GetForUserAsync(userId, DateTimeOffset.UtcNow, cancellationToken);

        var activeUnits = await dbContext.HotelUnits
            .AsNoTracking()
            .Where(unit => unit.IsActive)
            .OrderBy(unit => unit.DisplayOrder)
            .ThenBy(unit => unit.Name)
            .Select(unit => new DefaultUnitChoice(unit.Code, unit.Name))
            .ToListAsync(cancellationToken);

        var units = activeUnits.Where(unit => scope.Allows(unit.Code)).ToList();

        // Les natures que le compte peut couper : celles dont il reçoit les alertes, c'est-à-dire
        // dont il peut lire le module d'origine.
        var muteable = alertSources
            .Where(source => UserPreferences.CanMute(source.Kind) && permissions.Has(source.ReadPermission))
            .Select(source => source.Kind)
            .Distinct()
            .OrderBy(kind => (int)kind)
            .ToList();

        return new Choices(screens, units, !scope.IsGlobal, muteable);
    }

    private static AccountPreferencesResponse Map(UserPreferences? preferences, Choices choices)
    {
        var homeChoice = preferences?.HomeScreenKey is { } key
            ? choices.Screens.FirstOrDefault(screen => screen.Key == key)
            : null;

        var storedUnit = preferences?.DefaultUnitCode;
        var effectiveUnit = storedUnit is not null
            && choices.Units.Any(unit => string.Equals(unit.Code, storedUnit, StringComparison.OrdinalIgnoreCase))
                ? storedUnit
                // Affectation retirée ou unité désactivée : un compte restreint retombe sur sa
                // première unité permise ; un compte global n'a pas de « première » unité.
                : storedUnit is not null && choices.IsUnitScopeRestricted
                    ? choices.Units.FirstOrDefault()?.Code
                    : null;

        return new AccountPreferencesResponse(
            preferences?.HomeScreenKey,
            homeChoice?.TabIndex,
            preferences?.HomeScreenKey is not null && homeChoice is null,
            storedUnit,
            effectiveUnit,
            preferences?.Appearance,
            preferences?.Density,
            preferences?.NumberFormat ?? NumberFormatPreference.Windows,
            preferences?.MutedAlertKinds.OrderBy(kind => (int)kind).ToList() ?? [],
            preferences is null ? null : BusinessClock.ToBusinessTime(preferences.UpdatedAt),
            choices.Screens,
            choices.Units,
            choices.MuteableKinds);
    }

    private static Dictionary<string, object?> Snapshot(UserPreferences preferences) => new(StringComparer.Ordinal)
    {
        ["homeScreen"] = preferences.HomeScreenKey,
        ["defaultUnit"] = preferences.DefaultUnitCode,
        ["appearance"] = preferences.Appearance,
        ["density"] = preferences.Density,
        ["numberFormat"] = preferences.NumberFormat,
        ["mutedAlerts"] = preferences.MutedAlertKindCodes
    };

    // Les messages d'ArgumentException se terminent par « (Parameter 'x') » : utile au
    // développeur, illisible pour le compte.
    private static string FirstSentence(string message)
    {
        var marker = message.IndexOf(" (Parameter", StringComparison.Ordinal);
        return marker > 0 ? message[..marker] : message;
    }
}
