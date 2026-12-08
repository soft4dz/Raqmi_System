using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;
using RaqmiSystem.Domain.Approvals;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Tests;

/// <summary>
/// « Mes délégations » (module 1.9) de bout en bout : routage, liaison JSON et authentification
/// JWT réels (<see cref="RaqmiApiFactory"/>), base SQLite en mémoire.
///
/// Le circuit de cette base n'a qu'une étape, qui exige le rôle « direction » : un responsable
/// d'unité ne la décide qu'avec une délégation d'un directeur. Chaque test crée ses comptes et
/// ouvre ses propres demandes.
///
/// Ce qui compte : une délégation n'ouvre une étape que pendant sa période et tant qu'elle n'est
/// pas révoquée ; la décision nomme les deux comptes ; le rôle prêté ne se redélègue pas ; et
/// l'auteur d'une demande ne la valide jamais, ni en propre, ni par délégation, ni par un autre
/// qui déciderait pour son compte (décision 4).
/// </summary>
public sealed class ApprovalDelegationEndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Mes-Delegations-Passphrase-42!";

    private const string Route = "/api/v1/approvals/delegations";

    private const string CircuitCode = "CIRC-DELEGATION";

    private static DateOnly Today => BusinessClock.Today();

    [Fact]
    public async Task Le_delegataire_decide_pour_le_compte_du_delegant_et_la_decision_porte_les_deux_noms()
    {
        var opener = await AccountAsync(RoleCatalog.ExploitationControl);
        var director = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);

        var instanceId = await OpenAsync(opener);

        // Sans délégation, l'étape « direction » n'est pas à lui.
        Assert.DoesNotContain(await PendingAsync(deputy), pending => pending.Id == instanceId);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(deputy, instanceId)).StatusCode);

        var created = await CreateAsync(director, new CreateApprovalDelegationRequest(
            deputy.UserName, RoleCatalog.Direction, Today, Today.AddDays(6), "Congé annuel"));

        Assert.Equal(ApprovalDelegationStatus.Active, created.Status);
        Assert.Equal(director.UserName, created.DelegatorUserName);
        Assert.Equal(deputy.UserName, created.DelegateUserName);
        Assert.True(created.CanRevoke);

        // La file du délégataire nomme le délégant.
        var pending = Assert.Single(await PendingAsync(deputy), item => item.Id == instanceId);
        Assert.Equal(director.UserName, pending.DecidableOnBehalfOf);

        var response = await ApproveAsync(deputy, instanceId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var decided = await response.Content.ReadFromJsonAsync<ApprovalInstanceResponse>(RaqmiApiFactory.JsonOptions);
        Assert.Equal(ApprovalInstanceStatus.Approved, decided!.Status);

        var decision = Assert.Single(decided.Decisions);
        Assert.Equal(deputy.UserName, decision.DecidedBy);
        Assert.Equal(director.UserName, decision.OnBehalfOf);

        // Le délégataire a été prévenu, et la création comme la décision sont tracées.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        Assert.True(await db.Set<Notification>().AnyAsync(notification =>
            notification.Recipient == deputy.UserName && notification.SourceId == created.Id));

        Assert.True(await db.AuditLogs.AnyAsync(entry =>
            entry.Action == "approvals.delegation.created" && entry.EntityId == created.Id.ToString()));

        var decisionAudit = await db.AuditLogs.SingleAsync(entry =>
            entry.Action == "approvals.instance.step_approved" && entry.EntityId == instanceId.ToString());
        Assert.Contains(director.UserName, decisionAudit.DetailsJson);
        Assert.Contains(created.Id.ToString(), decisionAudit.DetailsJson);

        // La décision relue depuis la base garde le délégant.
        var stored = await db.Set<ApprovalDecision>().SingleAsync(current => current.InstanceId == instanceId);
        Assert.Equal(director.UserName, stored.OnBehalfOf);
    }

    [Fact]
    public async Task Une_delegation_a_venir_ou_revoquee_n_ouvre_rien()
    {
        var opener = await AccountAsync(RoleCatalog.ExploitationControl);
        var director = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);

        var instanceId = await OpenAsync(opener);

        // À venir : rien encore.
        var upcoming = await CreateAsync(director, new CreateApprovalDelegationRequest(
            deputy.UserName, RoleCatalog.Direction, Today.AddDays(1), Today.AddDays(3), null));
        Assert.Equal(ApprovalDelegationStatus.Upcoming, upcoming.Status);

        Assert.DoesNotContain(await PendingAsync(deputy), pending => pending.Id == instanceId);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(deputy, instanceId)).StatusCode);

        // Active aujourd'hui (les jours ne recouvrent pas la précédente), puis révoquée.
        var active = await CreateAsync(director, new CreateApprovalDelegationRequest(
            deputy.UserName, RoleCatalog.Direction, Today, Today, null));
        Assert.Contains(await PendingAsync(deputy), pending => pending.Id == instanceId);

        var revoked = await director.Client.PostAsync($"{Route}/{active.Id}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        var revokedBody = await revoked.Content.ReadFromJsonAsync<ApprovalDelegationResponse>(RaqmiApiFactory.JsonOptions);
        Assert.Equal(ApprovalDelegationStatus.Revoked, revokedBody!.Status);
        Assert.Equal(director.UserName, revokedBody.RevokedBy);
        Assert.False(revokedBody.CanRevoke);

        Assert.DoesNotContain(await PendingAsync(deputy), pending => pending.Id == instanceId);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(deputy, instanceId)).StatusCode);

        // Une fois suffit.
        Assert.Equal(HttpStatusCode.Conflict, (await director.Client.PostAsync($"{Route}/{active.Id}/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task L_auteur_d_une_demande_ne_la_valide_ni_en_propre_ni_par_delegation()
    {
        // Un directeur qui peut aussi ouvrir des demandes (approvals.write par le contrôle).
        var director = await AccountAsync(RoleCatalog.Direction, RoleCatalog.ExploitationControl);
        var otherDirector = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager, RoleCatalog.ExploitationControl);

        // 1. En propre : il a le rôle, mais c'est sa demande.
        var own = await OpenAsync(director);

        Assert.DoesNotContain(await PendingAsync(director), pending => pending.Id == own);

        var direct = await ApproveAsync(director, own);
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);
        Assert.Contains("ouvert cette demande", await direct.Content.ReadAsStringAsync());

        // 2. Pour son compte : son délégataire ne valide pas ce que le délégant a ouvert.
        await CreateAsync(director, new CreateApprovalDelegationRequest(deputy.UserName, null, Today, Today.AddDays(2), null));

        Assert.DoesNotContain(await PendingAsync(deputy), pending => pending.Id == own);

        var onBehalf = await ApproveAsync(deputy, own);
        Assert.Equal(HttpStatusCode.BadRequest, onBehalf.StatusCode);
        Assert.Contains("pour son compte", await onBehalf.Content.ReadAsStringAsync());

        // 3. Par délégation : le délégataire n'en valide pas davantage une demande qu'il a ouverte.
        var deputyOwn = await OpenAsync(deputy);

        Assert.DoesNotContain(await PendingAsync(deputy), pending => pending.Id == deputyOwn);

        var asDelegate = await ApproveAsync(deputy, deputyOwn);
        Assert.Equal(HttpStatusCode.BadRequest, asDelegate.StatusCode);
        Assert.Contains("ouvert cette demande", await asDelegate.Content.ReadAsStringAsync());

        // Un autre décideur, lui, la valide.
        Assert.Contains(await PendingAsync(otherDirector), pending => pending.Id == own);
        Assert.Equal(HttpStatusCode.OK, (await ApproveAsync(otherDirector, own)).StatusCode);
    }

    [Fact]
    public async Task Un_role_recu_par_delegation_ne_se_redelegue_pas()
    {
        var opener = await AccountAsync(RoleCatalog.ExploitationControl);
        var director = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);
        var third = await AccountAsync(RoleCatalog.UnitManager);

        await CreateAsync(director, new CreateApprovalDelegationRequest(deputy.UserName, RoleCatalog.Direction, Today, Today.AddDays(5), null));

        // Le rôle reçu n'est pas « détenu en propre » : il ne se délègue pas nommément.
        var named = await PostAsync(deputy, new CreateApprovalDelegationRequest(third.UserName, RoleCatalog.Direction, Today, Today.AddDays(5), null));
        Assert.Equal(HttpStatusCode.BadRequest, named.StatusCode);
        Assert.Contains("pas ce r", await named.Content.ReadAsStringAsync());

        // « Tous mes rôles » ne prête que les rôles détenus en propre : responsable d'unité, pas direction.
        await CreateAsync(deputy, new CreateApprovalDelegationRequest(third.UserName, null, Today, Today.AddDays(5), null));

        var instanceId = await OpenAsync(opener);

        Assert.DoesNotContain(await PendingAsync(third), pending => pending.Id == instanceId);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApproveAsync(third, instanceId)).StatusCode);
    }

    [Fact]
    public async Task Les_regles_de_creation_sont_dites_au_delegant()
    {
        var director = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);
        var cashier = await AccountAsync(RoleCatalog.Cashier);

        async Task<string> RefusedAsync(Account who, CreateApprovalDelegationRequest request, HttpStatusCode expected = HttpStatusCode.BadRequest)
        {
            var response = await PostAsync(who, request);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"{response.StatusCode} : {body}");
            return body;
        }

        Assert.Contains("soi-m", await RefusedAsync(director, new(director.UserName, null, Today, Today, null)));
        Assert.Contains("90 jours", await RefusedAsync(director, new(deputy.UserName, null, Today, Today.AddDays(90), null)));
        Assert.Contains("commencer dans le pass", await RefusedAsync(director, new(deputy.UserName, null, Today.AddDays(-1), Today, null)));
        Assert.Contains("ne peut pas d", await RefusedAsync(director, new(cashier.UserName, null, Today, Today, null)));
        Assert.Contains("actif", await RefusedAsync(director, new("personne-" + Guid.NewGuid().ToString("N")[..6], null, Today, Today, null)));
        Assert.Contains("aucun r", await RefusedAsync(cashier, new(deputy.UserName, null, Today, Today, null)));
        Assert.Contains("pas ce r", await RefusedAsync(deputy, new(director.UserName, RoleCatalog.Direction, Today, Today, null)));

        // Deux fois les mêmes jours pour le même rôle : la seconde est refusée.
        await CreateAsync(director, new(deputy.UserName, RoleCatalog.Direction, Today, Today.AddDays(3), null));
        Assert.Contains("couvre d", await RefusedAsync(director, new(deputy.UserName, null, Today.AddDays(3), Today.AddDays(4), null), HttpStatusCode.Conflict));

        // Rien n'a été écrit pour les refus.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
        Assert.Equal(1, await db.Set<ApprovalDelegation>().CountAsync(delegation => delegation.DelegatorUserId == director.Id));
    }

    [Fact]
    public async Task Le_delegataire_doit_voir_toutes_les_unites_du_delegant()
    {
        var unit = await factory.CreateHotelUnitAsync("DLG" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Hôtel des délégations");

        var director = await AccountAsync(RoleCatalog.Direction);
        var restricted = await AccountAsync(RoleCatalog.UnitManager);
        await factory.SetUserUnitsAsync(restricted.Id, null, unit);

        // Le directeur est global, le responsable ne voit qu'une unité : refusé.
        var refused = await PostAsync(director, new(restricted.UserName, null, Today, Today, null));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("toutes les unit", await refused.Content.ReadAsStringAsync());

        // Un directeur restreint à la même unité, lui, peut la lui confier.
        var unitDirector = await AccountAsync(RoleCatalog.Direction);
        await factory.SetUserUnitsAsync(unitDirector.Id, null, unit);

        await CreateAsync(unitDirector, new(restricted.UserName, null, Today, Today, null));
    }

    [Fact]
    public async Task Agir_pour_un_absent_demande_la_permission_de_gerer_les_delegations()
    {
        var admin = await AccountAsync(RoleCatalog.SystemAdministrator);
        var absent = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);
        var stranger = await AccountAsync(RoleCatalog.UnitManager);

        // Sans la clé : 403, avant toute lecture.
        var forbidden = await PostAsync(deputy, new(deputy.UserName, null, Today, Today.AddDays(1), null, absent.UserName));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // L'administrateur crée la délégation de l'absent.
        var created = await CreateAsync(admin, new(deputy.UserName, null, Today, Today.AddDays(1), "Arrêt maladie", absent.UserName));
        Assert.Equal(absent.UserName, created.DelegatorUserName);
        Assert.Equal(admin.UserName, created.CreatedBy);

        // Le délégant la voit comme donnée, le délégataire comme reçue, un tiers ne la voit pas.
        Assert.Contains((await GetAsync(absent)).Delegations, delegation => delegation.Id == created.Id && delegation.CanRevoke);
        Assert.Contains((await GetAsync(deputy)).Delegations, delegation => delegation.Id == created.Id && !delegation.CanRevoke);
        Assert.DoesNotContain((await GetAsync(stranger)).Delegations, delegation => delegation.Id == created.Id);

        var adminView = await GetAsync(admin);
        Assert.True(adminView.CanManageOthers);
        Assert.Contains(adminView.Delegations, delegation => delegation.Id == created.Id && delegation.CanRevoke);
        Assert.Contains(adminView.Delegators, option => option.UserName == absent.UserName && option.DeciderRoles.Contains(RoleCatalog.Direction));

        // Le tiers ne la trouve pas, le délégataire ne la révoque pas, l'administrateur si.
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.PostAsync($"{Route}/{created.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await deputy.Client.PostAsync($"{Route}/{created.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.Client.PostAsync($"{Route}/{created.Id}/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task L_ecran_recoit_ses_choix_selon_ce_que_le_compte_peut_deleguer()
    {
        var director = await AccountAsync(RoleCatalog.Direction);
        var deputy = await AccountAsync(RoleCatalog.UnitManager);
        var cashier = await AccountAsync(RoleCatalog.Cashier);

        var mine = await GetAsync(director);

        Assert.False(mine.CanManageOthers);
        Assert.Equal(ApprovalDelegation.MaxDays, mine.MaxDays);
        Assert.Equal(Today, mine.Today);
        Assert.Equal(director.UserName, mine.CurrentUserName);

        var self = Assert.Single(mine.Delegators);
        Assert.Equal(director.UserName, self.UserName);
        Assert.Equal([RoleCatalog.Direction], self.DeciderRoles);

        // Les délégataires proposés décident ; la caisse n'y est pas.
        Assert.Contains(mine.Delegates, option => option.UserName == deputy.UserName);
        Assert.DoesNotContain(mine.Delegates, option => option.UserName == cashier.UserName);

        // Sans rôle de validation : rien à déléguer, et la liste des décideurs ne lui est pas montrée.
        var cashierView = await GetAsync(cashier);
        Assert.Empty(cashierView.Delegators);
        Assert.Empty(cashierView.Delegates);
    }

    [Fact]
    public async Task Sans_jeton_les_routes_repondent_401()
    {
        using var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(
            Route, new CreateApprovalDelegationRequest("x", null, Today, Today, null), RaqmiApiFactory.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync($"{Route}/{Guid.NewGuid()}/revoke", null)).StatusCode);
    }

    // ------------------------------------------------------------------ outils

    private sealed record Account(Guid Id, string UserName, HttpClient Client);

    private async Task<Account> AccountAsync(params string[] roleNames)
    {
        var login = "dlg" + Guid.NewGuid().ToString("N")[..12];

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

            var user = new User(login, login + "@example.com", "Compte " + login, hasher.Hash(Password), mustChangePassword: false);

            foreach (var roleName in roleNames)
            {
                user.AssignRole(await db.Roles.SingleAsync(role => role.Name == roleName), DateTimeOffset.UtcNow);
            }

            db.Users.Add(user);
            await db.SaveChangesAsync();

            return new Account(user.Id, login, await factory.CreateAuthenticatedClientAsync(login, Password));
        }
    }

    /// <summary>Ouvre une demande sur le circuit « direction » de cette base, au nom du compte.</summary>
    private async Task<Guid> OpenAsync(Account opener)
    {
        await EnsureCircuitAsync();

        var response = await opener.Client.PostAsJsonAsync(
            "/api/v1/approvals/instances",
            new OpenApprovalInstanceRequest(ApprovalSubjectType.PaymentOrder, Guid.NewGuid().ToString()),
            RaqmiApiFactory.JsonOptions);

        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        var instance = await response.Content.ReadFromJsonAsync<ApprovalInstanceResponse>(RaqmiApiFactory.JsonOptions);

        return instance!.Id;
    }

    private async Task EnsureCircuitAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RaqmiDbContext>();

        if (await db.Set<ApprovalCircuit>().AnyAsync(circuit => circuit.Code == CircuitCode))
        {
            return;
        }

        var circuit = new ApprovalCircuit(CircuitCode, "Signature de la direction", ApprovalSubjectType.PaymentOrder);
        circuit.ReplaceSteps([new ApprovalStep("Signature de la direction", RoleCatalog.Direction)]);
        circuit.Activate();
        circuit.MarkCreated("tests", DateTimeOffset.UtcNow);

        db.Add(circuit);
        await db.SaveChangesAsync();
    }

    private static async Task<HttpResponseMessage> ApproveAsync(Account decider, Guid instanceId) =>
        await decider.Client.PostAsJsonAsync(
            $"/api/v1/approvals/instances/{instanceId}/approve",
            new DecideApprovalRequest(null),
            RaqmiApiFactory.JsonOptions);

    private static async Task<ApprovalInstanceResponse[]> PendingAsync(Account decider)
    {
        var pending = await decider.Client.GetFromJsonAsync<ApprovalInstanceResponse[]>(
            "/api/v1/approvals/instances/pending",
            RaqmiApiFactory.JsonOptions);

        return pending!;
    }

    private static async Task<ApprovalDelegationsResponse> GetAsync(Account account)
    {
        var response = await account.Client.GetAsync(Route);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<ApprovalDelegationsResponse>(RaqmiApiFactory.JsonOptions))!;
    }

    private static Task<HttpResponseMessage> PostAsync(Account account, CreateApprovalDelegationRequest request) =>
        account.Client.PostAsJsonAsync(Route, request, RaqmiApiFactory.JsonOptions);

    private static async Task<ApprovalDelegationResponse> CreateAsync(Account account, CreateApprovalDelegationRequest request)
    {
        var response = await PostAsync(account, request);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<ApprovalDelegationResponse>(RaqmiApiFactory.JsonOptions))!;
    }
}
