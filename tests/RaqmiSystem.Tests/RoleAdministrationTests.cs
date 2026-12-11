using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Identity;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Infrastructure.Security;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture du module 1.2 (gestion des rôles).
///
/// SQLite et non le fournisseur InMemory : le service ouvre une transaction sérialisable autour
/// de toute mutation qui peut retirer la dernière permission critique, et le fournisseur InMemory
/// n'implémente pas les transactions - un test qui y passerait ne prouverait donc rien de ce que
/// le service fait vraiment.
/// </summary>
public sealed class RoleAdministrationTests : IAsyncLifetime
{
    private const string Password = "Correct-Horse-Battery-42!";

    private SqliteConnection connection = null!;
    private RaqmiDbContext dbContext = null!;
    private RoleAdministrationService service = null!;
    private Guid administratorId;

    public async Task InitializeAsync()
    {
        // Une connexion ":memory:" maintenue ouverte : la base vit tant qu'elle vit, et les
        // transactions y sont réelles.
        connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        dbContext = new RaqmiDbContext(
            new DbContextOptionsBuilder<RaqmiDbContext>().UseSqlite(connection).Options);

        await dbContext.Database.EnsureCreatedAsync();

        var passwordHasher = new Pbkdf2PasswordHasher();
        await new SecuritySeeder(dbContext, passwordHasher).SeedAsync(CancellationToken.None);

        var administratorRole = await dbContext.Roles
            .SingleAsync(role => role.Name == RoleCatalog.SystemAdministrator);

        var administrator = new User(
            "admin.roles",
            "admin.roles@example.com",
            "Administrateur des rôles",
            passwordHasher.Hash(Password),
            mustChangePassword: false);

        administrator.AssignRole(administratorRole, DateTimeOffset.UtcNow);

        dbContext.Users.Add(administrator);
        await dbContext.SaveChangesAsync();

        administratorId = administrator.Id;
        service = new RoleAdministrationService(dbContext, new AuditLogWriter(dbContext));
    }

    public async Task DisposeAsync()
    {
        await dbContext.DisposeAsync();
        await connection.DisposeAsync();
    }

    // ====================== Le domaine : un rôle système ne bouge pas ======================

    [Fact]
    public void A_system_role_refuses_every_mutation()
    {
        var role = new Role("system.sample", "Exemple", "Rôle semé", isSystem: true);

        Assert.Throws<InvalidOperationException>(() => role.Rename("Autre", "Autre chose"));
        Assert.Throws<InvalidOperationException>(() => role.Deactivate());
        Assert.Throws<InvalidOperationException>(() => role.Activate());
        Assert.Throws<InvalidOperationException>(() => role.RevokePermission(Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => role.ReplacePermissions([], DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ReplacePermissions_revokes_what_the_new_set_leaves_out()
    {
        var role = new Role("sample", "Exemple", "Rôle personnalisé");
        var now = DateTimeOffset.UtcNow;

        var kept = new Permission("sample.kept", "Gardée", "test", "Reste accordée.");
        var dropped = new Permission("sample.dropped", "Retirée", "test", "Doit disparaître.");

        role.ReplacePermissions([kept, dropped], now);
        Assert.Equal(2, role.Permissions.Count);

        role.ReplacePermissions([kept], now);

        Assert.Single(role.Permissions);
        Assert.Equal(kept.Id, role.Permissions.Single().PermissionId);
    }

    // ============================ Création d'un rôle ============================

    [Fact]
    public async Task Creating_a_role_refuses_a_key_reserved_for_a_system_role()
    {
        var result = await service.CreateAsync(
            new CreateRoleRequest(RoleCatalog.Reception, "Réception bis", "Copie déguisée"),
            Caller(),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ApplicationErrorType.Conflict, result.ErrorType);
    }

    [Fact]
    public async Task Creating_a_role_refuses_a_malformed_key()
    {
        foreach (var candidate in new[] { "Réception Nuit", "reception nuit", "-reception", "reception..nuit", "reception." })
        {
            var result = await service.CreateAsync(
                new CreateRoleRequest(candidate, "Libellé", "Description"),
                Caller(),
                CancellationToken.None);

            Assert.False(result.Succeeded, $"« {candidate} » aurait dû être refusée.");
            Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);
        }
    }

    /// <summary>
    /// Une clef inconnue fait tomber TOUTE la demande. Un rôle qui accorderait moins que ce qui a
    /// été demandé est la faute que personne ne remarque avant qu'un exploitant soit refusé sur un
    /// geste qu'on lui avait annoncé.
    /// </summary>
    [Fact]
    public async Task Creating_a_role_refuses_an_unknown_permission_wholesale()
    {
        var result = await service.CreateAsync(
            new CreateRoleRequest(
                "reception.nuit",
                "Réception de nuit",
                "Comptoir de nuit",
                [PermissionCatalog.LodgingRead, "permission.qui.nexiste.pas"]),
            Caller(),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);
        Assert.False(await dbContext.Roles.AnyAsync(role => role.Name == "reception.nuit"));
    }

    /// <summary>
    /// La duplication est la seule façon honnête de « modifier » un rôle système : la copie est
    /// modifiable, l'original reste intact.
    /// </summary>
    [Fact]
    public async Task Creating_a_role_can_copy_the_permissions_of_a_system_role()
    {
        var source = await service.GetAsync(RoleCatalog.Reception, CancellationToken.None);
        Assert.True(source.Succeeded);

        var result = await service.CreateAsync(
            new CreateRoleRequest(
                "reception.nuit",
                "Réception de nuit",
                "Comptoir de nuit",
                Permissions: null,
                CopyFromRoleName: RoleCatalog.Reception),
            Caller(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(source.Value!.Permissions.Order(StringComparer.Ordinal), result.Value!.Permissions);
        Assert.False(result.Value.Role.IsSystem);

        // L'original n'a pas bougé.
        var after = await service.GetAsync(RoleCatalog.Reception, CancellationToken.None);
        Assert.Equal(source.Value.Permissions, after.Value!.Permissions);
    }

    [Fact]
    public async Task Creating_a_role_refuses_a_key_that_is_already_taken()
    {
        var request = new CreateRoleRequest("reception.nuit", "Réception de nuit", "Comptoir de nuit", []);

        Assert.True((await service.CreateAsync(request, Caller(), CancellationToken.None)).Succeeded);

        var second = await service.CreateAsync(request, Caller(), CancellationToken.None);

        Assert.False(second.Succeeded);
        Assert.Equal(ApplicationErrorType.Conflict, second.ErrorType);
    }

    // ============================ Modifications ============================

    [Fact]
    public async Task Renaming_moves_the_label_but_never_the_key()
    {
        await CreateCustomRoleAsync("reception.nuit", [PermissionCatalog.LodgingRead]);

        var result = await service.UpdateAsync(
            "reception.nuit",
            new UpdateRoleRequest("Comptoir de nuit", "Arrivées tardives uniquement"),
            Caller(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("reception.nuit", result.Value!.Role.Name);
        Assert.Equal("Comptoir de nuit", result.Value.Role.DisplayName);
    }

    [Fact]
    public async Task Every_mutation_refuses_a_system_role()
    {
        var caller = Caller();

        var renamed = await service.UpdateAsync(
            RoleCatalog.Reception, new UpdateRoleRequest("Autre", "Autre"), caller, CancellationToken.None);

        var repermissioned = await service.SetPermissionsAsync(
            RoleCatalog.Reception, [], caller, CancellationToken.None);

        var retired = await service.SetActiveAsync(
            RoleCatalog.Reception, isActive: false, caller, CancellationToken.None);

        foreach (var result in new[] { renamed, repermissioned, retired })
        {
            Assert.False(result.Succeeded);
            Assert.Equal(ApplicationErrorType.Conflict, result.ErrorType);
        }
    }

    [Fact]
    public async Task Replacing_permissions_revokes_what_is_no_longer_checked()
    {
        await CreateCustomRoleAsync(
            "reception.nuit",
            [PermissionCatalog.LodgingRead, PermissionCatalog.CustomersRead]);

        var result = await service.SetPermissionsAsync(
            "reception.nuit",
            [PermissionCatalog.LodgingRead],
            Caller(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal([PermissionCatalog.LodgingRead], result.Value!.Permissions);
    }

    // ============================ Gardes anti-verrouillage ============================

    /// <summary>
    /// Le rôle personnalisé ci-dessous est le SEUL chemin actif d'un compte actif vers
    /// users.write - l'administrateur systeme mis à part, qui est ici désactivé pour que le rôle
    /// personnalisé soit vraiment le dernier. Le retirer du service laisserait l'installation
    /// sans personne pour administrer les comptes.
    /// </summary>
    [Fact]
    public async Task Retiring_the_last_active_holder_of_users_write_is_refused()
    {
        var role = await CreateCustomRoleAsync("delegue.comptes", [PermissionCatalog.UsersWrite]);
        await AssignToNewUserAsync("delegue", role.Role.Name);
        await DeactivateAsync(administratorId);

        var result = await service.SetActiveAsync(
            role.Role.Name, isActive: false, Caller(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);

        // Et rien n'a ete laisse a moitie applique.
        var after = await service.GetAsync(role.Role.Name, CancellationToken.None);
        Assert.True(after.Value!.Role.IsActive);
        Assert.Contains(PermissionCatalog.UsersWrite, after.Value.Permissions);
    }

    [Fact]
    public async Task Revoking_the_last_users_write_from_a_role_is_refused()
    {
        var role = await CreateCustomRoleAsync(
            "delegue.comptes",
            [PermissionCatalog.UsersWrite, PermissionCatalog.UsersRead]);

        await AssignToNewUserAsync("delegue", role.Role.Name);
        await DeactivateAsync(administratorId);

        var result = await service.SetPermissionsAsync(
            role.Role.Name, [PermissionCatalog.UsersRead], Caller(), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);

        var after = await service.GetAsync(role.Role.Name, CancellationToken.None);
        Assert.Contains(PermissionCatalog.UsersWrite, after.Value!.Permissions);
    }

    /// <summary>
    /// Garde NOMINATIVE, distincte de celle du dernier porteur : l'installation peut rester
    /// administrable par quelqu'un d'autre pendant que l'appelant, lui, s'est fermé la porte.
    /// </summary>
    [Fact]
    public async Task Stripping_the_caller_of_its_only_roles_write_is_refused()
    {
        var role = await CreateCustomRoleAsync(
            "delegue.roles",
            [PermissionCatalog.RolesWrite, PermissionCatalog.RolesRead]);

        var callerId = await AssignToNewUserAsync("delegue.roles", role.Role.Name);

        var result = await service.SetPermissionsAsync(
            role.Role.Name,
            [PermissionCatalog.RolesRead],
            new OperationContext(callerId, "delegue.roles", "127.0.0.1"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ApplicationErrorType.Validation, result.ErrorType);

        // Le meme geste, demande par quelqu'un d'autre, passe : la garde vise l'appelant, pas le role.
        var byAnother = await service.SetPermissionsAsync(
            role.Role.Name, [PermissionCatalog.RolesRead], Caller(), CancellationToken.None);

        Assert.True(byAnother.Succeeded, byAnother.Error);
    }

    // ============================ Audit ============================

    [Fact]
    public async Task Every_mutation_leaves_an_audit_entry_naming_what_changed()
    {
        await CreateCustomRoleAsync("reception.nuit", [PermissionCatalog.LodgingRead]);

        await service.SetPermissionsAsync(
            "reception.nuit", [PermissionCatalog.CustomersRead], Caller(), CancellationToken.None);

        await service.SetActiveAsync("reception.nuit", isActive: false, Caller(), CancellationToken.None);

        var actions = await dbContext.AuditLogs
            .Where(entry => entry.EntityName == "security.roles")
            .Select(entry => entry.Action)
            .ToArrayAsync();

        Assert.Contains("role.created", actions);
        Assert.Contains("role.permissions.replaced", actions);
        Assert.Contains("role.deactivated", actions);

        var replacement = await dbContext.AuditLogs
            .Where(entry => entry.Action == "role.permissions.replaced")
            .Select(entry => entry.DetailsJson)
            .SingleAsync();

        // La permission RETIREE est nommee : c'est la seule qui ne se voit nulle part ailleurs.
        Assert.Contains(PermissionCatalog.LodgingRead, replacement);
    }

    // ============================ Outils ============================

    private OperationContext Caller() => new(administratorId, "admin.roles", "127.0.0.1");

    private async Task<RoleDetailResponse> CreateCustomRoleAsync(string name, string[] permissions)
    {
        var result = await service.CreateAsync(
            new CreateRoleRequest(name, $"Rôle {name}", $"Rôle personnalisé {name}", permissions),
            Caller(),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);

        return result.Value!;
    }

    private async Task<Guid> AssignToNewUserAsync(string userName, string roleName)
    {
        var role = await dbContext.Roles.SingleAsync(entity => entity.Name == roleName);

        var user = new User(
            userName,
            $"{userName}@example.com",
            userName,
            new Pbkdf2PasswordHasher().Hash(Password),
            mustChangePassword: false);

        user.AssignRole(role, DateTimeOffset.UtcNow);

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        return user.Id;
    }

    private async Task DeactivateAsync(Guid userId)
    {
        var user = await dbContext.Users.SingleAsync(entity => entity.Id == userId);

        user.Deactivate();
        await dbContext.SaveChangesAsync();
    }
}
