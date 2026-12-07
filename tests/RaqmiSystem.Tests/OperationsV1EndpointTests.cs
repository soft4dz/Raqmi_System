using System.Net;
using System.Net.Http.Json;
using RaqmiSystem.Application.Checklists;
using RaqmiSystem.Application.Pos;
using RaqmiSystem.Application.TechnicalMaintenance;
using RaqmiSystem.Domain.Checklists;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Pos;
using RaqmiSystem.Domain.TechnicalMaintenance;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Tests;

public sealed class OperationsV1EndpointTests(RaqmiApiFactory factory) : IClassFixture<RaqmiApiFactory>
{
    private const string Password = "Operations-Test-2026!";

    private async Task<HttpClient> Client(string? unit = null, string role = RoleCatalog.SystemAdministrator)
    {
        var name = "op" + Guid.NewGuid().ToString("N");
        var id = await factory.CreateUserAsync(name, name + "@example.com", name, Password, role);
        if (unit is not null) await factory.SetUserUnitsAsync(id, null, unit);
        return await factory.CreateAuthenticatedClientAsync(name, Password);
    }

    private async Task<string> Unit() => await factory.CreateHotelUnitAsync("O" + Guid.NewGuid().ToString("N")[..10], "Unité de test");

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>(RaqmiApiFactory.JsonOptions))!;
    }

    [Theory]
    [InlineData("/api/v1/pos/outlets")]
    [InlineData("/api/v1/technical-maintenance/equipment")]
    [InlineData("/api/v1/checklists/templates")]
    public async Task New_modules_require_authentication_and_dedicated_permissions(string path)
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        using var reader = await Client(role: RoleCatalog.Reader);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Pos_prices_preparation_and_stale_edits_are_checked_on_server()
    {
        using var client = await Client();
        var outlet = await Read<PosOutletResponse>(await client.PostAsJsonAsync("/api/v1/pos/outlets", new CreatePosOutletRequest(await Unit(), "Restaurant", 10)));
        var product = await Read<PosProductResponse>(await client.PostAsJsonAsync($"/api/v1/pos/outlets/{outlet.Id}/products", new CreatePosProductRequest("Plat", 450.50m, PosStation.Kitchen, 19m), RaqmiApiFactory.JsonOptions));
        var order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/outlets/{outlet.Id}/orders", new OpenPosOrderRequest(1)));

        // Le numero de ticket est alloue des l'ouverture : c'est lui qui sert de reference a la
        // tresorerie, au stock et au folio, il doit donc exister avant la premiere ligne.
        Assert.StartsWith("T-", order.TicketNumber, StringComparison.Ordinal);

        var originalVersion = order.Version;
        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines", new AddPosLineRequest(product.Id, 2, "Sans sel", order.Version)));
        Assert.Equal(901m, order.Total);
        Assert.Equal(901m, order.Balance);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines", new AddPosLineRequest(product.Id, 1, null, originalVersion))).StatusCode);

        var lineId = order.Lines.Single().Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines/{lineId}/status", new PosLineTransitionRequest(order.Version, PosLineStatus.Ready), RaqmiApiFactory.JsonOptions)).StatusCode);
        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/send", new ServePosOrderRequest(order.Version)));
        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines/{lineId}/status", new PosLineTransitionRequest(order.Version, PosLineStatus.InPreparation), RaqmiApiFactory.JsonOptions));
        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines/{lineId}/status", new PosLineTransitionRequest(order.Version, PosLineStatus.Ready), RaqmiApiFactory.JsonOptions));
        Assert.Equal(PosLineStatus.Ready, order.Lines.Single().Status);

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/pos/outlets/{outlet.Id}/orders", new OpenPosOrderRequest(1))).StatusCode);

        order = await Read<PosOrderResponse>(await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/serve", new ServePosOrderRequest(order.Version)));
        Assert.Equal(PosOrderStatus.Served, order.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/pos/orders/{order.Id}/lines", new AddPosLineRequest(product.Id, 1, null, order.Version))).StatusCode);

        // Le service est termine mais le ticket n'est PAS regle : la table reste occupee, et une
        // seconde ouverture doit encore etre refusee. C'est la difference que le module avait
        // perdue quand un ticket servi valait un ticket clos.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/pos/outlets/{outlet.Id}/orders", new OpenPosOrderRequest(1))).StatusCode);

        var persisted = await Read<PosOrderResponse[]>(await client.GetAsync($"/api/v1/pos/outlets/{outlet.Id}/orders"));
        Assert.Equal(901m, persisted.Single(x => x.Id == order.Id).Total);
    }

    [Fact]
    public async Task All_three_modules_hide_other_hotels_in_lists_and_id_operations()
    {
        var allowed = await Unit(); var forbidden = await Unit();
        using var admin = await Client(); using var limited = await Client(allowed);
        var outlet = await Read<PosOutletResponse>(await admin.PostAsJsonAsync("/api/v1/pos/outlets", new CreatePosOutletRequest(forbidden, "Bar", 2)));
        var equipment = await Read<EquipmentResponse>(await admin.PostAsJsonAsync("/api/v1/technical-maintenance/equipment", new CreateEquipmentRequest(forbidden, "CLIM", "Climatiseur", "Hall", null, null)));
        var template = await Read<ChecklistTemplateResponse>(await admin.PostAsJsonAsync("/api/v1/checklists/templates", new CreateChecklistTemplateRequest(forbidden, "Sécurité", [new("Issue dégagée", true)])));
        Assert.Empty(await Read<PosOutletResponse[]>(await limited.GetAsync("/api/v1/pos/outlets")));
        Assert.Empty(await Read<EquipmentResponse[]>(await limited.GetAsync("/api/v1/technical-maintenance/equipment")));
        Assert.Empty(await Read<ChecklistTemplateResponse[]>(await limited.GetAsync("/api/v1/checklists/templates")));
        Assert.Equal(HttpStatusCode.NotFound, (await limited.GetAsync($"/api/v1/pos/outlets/{outlet.Id}/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limited.PutAsJsonAsync($"/api/v1/technical-maintenance/equipment/{equipment.Id}/schedule", new ScheduleEquipmentRequest(30, new(2026, 10, 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await limited.PostAsJsonAsync("/api/v1/checklists/runs", new StartChecklistRequest(template.Id, "Hall"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await limited.PostAsJsonAsync("/api/v1/pos/outlets", new CreatePosOutletRequest(forbidden, "Refus", 0))).StatusCode);
    }

    [Fact]
    public async Task Preventive_work_requires_assignment_and_resolution_and_advances_schedule()
    {
        using var client = await Client();
        var equipment = await Read<EquipmentResponse>(await client.PostAsJsonAsync("/api/v1/technical-maintenance/equipment", new CreateEquipmentRequest(await Unit(), "POMPE", "Pompe", "Sous-sol", 30, new(2026, 9, 1))));
        var request = new CreateWorkOrderRequest(equipment.Id, "Révision", MaintenancePriority.Normal, true, new(2026, 9, 9));
        var order = await Read<WorkOrderResponse>(await client.PostAsJsonAsync("/api/v1/technical-maintenance/orders", request, RaqmiApiFactory.JsonOptions));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/technical-maintenance/orders", request, RaqmiApiFactory.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/status", new TransitionWorkOrderRequest(WorkOrderStatus.Completed, "Fait", order.Version), RaqmiApiFactory.JsonOptions)).StatusCode);
        order = await Read<WorkOrderResponse>(await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/assignment", new AssignWorkOrderRequest("Technicien", order.Version)));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/assignment", new AssignWorkOrderRequest("Autre", order.Version - 1))).StatusCode);
        order = await Read<WorkOrderResponse>(await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/status", new TransitionWorkOrderRequest(WorkOrderStatus.InProgress, null, order.Version), RaqmiApiFactory.JsonOptions));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/status", new TransitionWorkOrderRequest(WorkOrderStatus.Completed, "", order.Version), RaqmiApiFactory.JsonOptions)).StatusCode);
        order = await Read<WorkOrderResponse>(await client.PutAsJsonAsync($"/api/v1/technical-maintenance/orders/{order.Id}/status", new TransitionWorkOrderRequest(WorkOrderStatus.Completed, "Filtre remplacé", order.Version), RaqmiApiFactory.JsonOptions));
        Assert.Equal(WorkOrderStatus.Completed, order.Status);
        var persisted = await Read<EquipmentResponse[]>(await client.GetAsync("/api/v1/technical-maintenance/equipment"));
        Assert.Equal(BusinessClock.Today().AddDays(30), persisted.Single(x => x.Id == equipment.Id).NextMaintenanceDate);
    }

    [Fact]
    public async Task Checklist_requires_answers_and_keeps_discrepancies_after_completion()
    {
        using var client = await Client();
        var template = await Read<ChecklistTemplateResponse>(await client.PostAsJsonAsync("/api/v1/checklists/templates", new CreateChecklistTemplateRequest(await Unit(), "Contrôle cuisine", [new("Température", true)])));
        var run = await Read<ChecklistRunResponse>(await client.PostAsJsonAsync("/api/v1/checklists/runs", new StartChecklistRequest(template.Id, "Chambre froide")));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/complete", new CompleteChecklistRequest(run.Revision))).StatusCode);
        var answerId = run.Answers.Single().Id;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/answers/{answerId}", new AnswerChecklistRequest(ChecklistAnswer.NonConforme, null, run.Revision), RaqmiApiFactory.JsonOptions)).StatusCode);
        var original = run.Revision;
        run = await Read<ChecklistRunResponse>(await client.PutAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/answers/{answerId}", new AnswerChecklistRequest(ChecklistAnswer.NonConforme, "Température élevée", run.Revision), RaqmiApiFactory.JsonOptions));
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/complete", new CompleteChecklistRequest(original))).StatusCode);
        run = await Read<ChecklistRunResponse>(await client.PostAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/complete", new CompleteChecklistRequest(run.Revision)));
        Assert.Equal(1, run.OpenDiscrepancies);
        run = await Read<ChecklistRunResponse>(await client.PostAsJsonAsync($"/api/v1/checklists/runs/{run.Id}/answers/{answerId}/resolve", new ResolveChecklistRequest("Réglage vérifié", run.Revision)));
        Assert.Equal(0, run.OpenDiscrepancies);
        Assert.Equal(ChecklistAnswer.NonConforme, run.Answers.Single().Answer);
        Assert.NotNull(run.Answers.Single().ResolvedBy);
    }
}
