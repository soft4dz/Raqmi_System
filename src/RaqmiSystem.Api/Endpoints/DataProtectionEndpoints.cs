using RaqmiSystem.Application.DataProtection;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Protection des donnees : registre des traitements et registre des consentements.
/// </summary>
internal static class DataProtectionEndpoints
{
    public static RouteGroupBuilder MapDataProtectionEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/data-protection").WithTags("Protection des donnees");

        group.MapGet("/activities", async (bool? includeInactive, IDataProtectionService service, CancellationToken ct) =>
            (await service.GetActivitiesAsync(includeInactive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyRead);

        group.MapPost("/activities", async (CreateProcessingActivityRequest request, IDataProtectionService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateActivityAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyManage);

        group.MapPost("/activities/{id:guid}/deactivate", async (Guid id, IDataProtectionService service, HttpContext http, CancellationToken ct) =>
            (await service.DeactivateActivityAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyManage);

        group.MapGet("/consents", async (string? activityCode, bool? onlyActive, IDataProtectionService service, CancellationToken ct) =>
            (await service.GetConsentsAsync(activityCode, onlyActive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyRead);

        group.MapPost("/consents", async (CreateConsentRequest request, IDataProtectionService service, HttpContext http, CancellationToken ct) =>
            (await service.RecordConsentAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyManage);

        group.MapPost("/consents/{id:guid}/withdraw", async (Guid id, WithdrawConsentRequest request, IDataProtectionService service, HttpContext http, CancellationToken ct) =>
            (await service.WithdrawConsentAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PrivacyManage);

        return api;
    }
}
