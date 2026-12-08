using System.Net.Http;
using RaqmiSystem.Application.TechnicalMaintenance;

namespace RaqmiSystem.Desktop.Api;

public sealed partial class RaqmiApiClient
{
    private async Task<T> MaintenanceCall<T>(string url, HttpMethod method, string path, object? request = null)
    {
        EnsureAuthenticated();
        var response = await SendAsync(url, method, "/api/v1/technical-maintenance/" + path, request, includeAuthorization: true, CancellationToken.None);
        return await ReadResponseAsync<T>(response, CancellationToken.None);
    }
    public Task<IReadOnlyCollection<EquipmentResponse>> GetMaintenanceEquipmentAsync(string url, string unit) => MaintenanceCall<IReadOnlyCollection<EquipmentResponse>>(url, HttpMethod.Get, "equipment?hotelUnitCode=" + Uri.EscapeDataString(unit));
    public Task<IReadOnlyCollection<WorkOrderResponse>> GetMaintenanceOrdersAsync(string url, string unit) => MaintenanceCall<IReadOnlyCollection<WorkOrderResponse>>(url, HttpMethod.Get, "orders?hotelUnitCode=" + Uri.EscapeDataString(unit));
    public Task<EquipmentResponse> CreateMaintenanceEquipmentAsync(string url, CreateEquipmentRequest request) => MaintenanceCall<EquipmentResponse>(url, HttpMethod.Post, "equipment", request);
    public Task<EquipmentResponse> ScheduleMaintenanceEquipmentAsync(string url, Guid id, ScheduleEquipmentRequest request) => MaintenanceCall<EquipmentResponse>(url, HttpMethod.Put, $"equipment/{id}/schedule", request);
    public Task<WorkOrderResponse> CreateMaintenanceOrderAsync(string url, CreateWorkOrderRequest request) => MaintenanceCall<WorkOrderResponse>(url, HttpMethod.Post, "orders", request);
    public Task<WorkOrderResponse> AssignMaintenanceOrderAsync(string url, Guid id, AssignWorkOrderRequest request) => MaintenanceCall<WorkOrderResponse>(url, HttpMethod.Put, $"orders/{id}/assignment", request);
    public Task<WorkOrderResponse> TransitionMaintenanceOrderAsync(string url, Guid id, TransitionWorkOrderRequest request) => MaintenanceCall<WorkOrderResponse>(url, HttpMethod.Put, $"orders/{id}/status", request);
}
