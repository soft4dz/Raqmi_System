using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Compliance;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Conformite hoteliere : registre des voyageurs, taxe de sejour, frequentation.
///
/// TROIS CLES. Tenir le registre est un geste de RECEPTION, repete a chaque arrivee. Liquider la
/// taxe TOUCHE LA NOTE D'UN CLIENT et merite sa propre cle. Definir le bareme est une decision de
/// direction, prise une fois par exercice : la donner au comptoir laisserait rerouter le montant
/// que paient tous les clients.
/// </summary>
internal static class HotelComplianceEndpoints
{
    public static RouteGroupBuilder MapHotelComplianceEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/compliance").WithTags("Conformite hoteliere");

        // ---------------------------------------------------- Registre des voyageurs

        group.MapGet("/register/{hotelUnitCode}/{businessDate}", async (
                string hotelUnitCode, DateOnly businessDate, bool? onlyIncomplete,
                IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetRegisterStatusAsync(hotelUnitCode, businessDate, onlyIncomplete ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapGet("/reservations/{reservationId:guid}/records", async (
                Guid reservationId, IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetRecordsAsync(reservationId, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapPost("/records", async (
                CreatePoliceRecordRequest request, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateRecordAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterManage);

        group.MapPut("/records/{id:guid}", async (
                Guid id, AmendPoliceRecordRequest request, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.AmendRecordAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterManage);

        group.MapPost("/records/{id:guid}/cancellation", async (
                Guid id, CancelPoliceRecordRequest request, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.CancelRecordAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterManage);

        // LES SORTIES DU REGISTRE ont leur propre cle : imprimer une fiche ou exporter une journee
        // met des pieces d'identite sur papier ou dans un fichier. Chaque sortie est tracee.
        group.MapGet("/records/{id:guid}/form", async (
                Guid id, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            File(await service.RenderPoliceFormAsync(id, http.ToOperationContext(), ct)))
            .RequireAuthorization(PermissionCatalog.PoliceRegisterExport);

        group.MapGet("/register/{hotelUnitCode}/{day}/export", async (
                string hotelUnitCode, DateOnly day, string? format,
                IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
        {
            var parsed = string.IsNullOrWhiteSpace(format) || format.Equals("pdf", StringComparison.OrdinalIgnoreCase)
                ? ComplianceExportFormat.Pdf
                : format.Equals("csv", StringComparison.OrdinalIgnoreCase)
                    ? ComplianceExportFormat.Csv
                    : (ComplianceExportFormat)0;

            return File(await service.ExportDailyRegisterAsync(hotelUnitCode, day, parsed, http.ToOperationContext(), ct));
        }).RequireAuthorization(PermissionCatalog.PoliceRegisterExport);

        // ---------------------------------------------------------- Taxe de sejour

        group.MapGet("/tourist-tax/tariffs", async (
                bool? includeInactive, IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetTariffsAsync(includeInactive ?? false, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapPost("/tourist-tax/tariffs", async (
                CreateTouristTaxTariffRequest request, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateTariffAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TouristTaxConfigure);

        group.MapGet("/tourist-tax/legal-scale", (IHotelComplianceService service) =>
            Results.Ok(service.GetLegalScale()))
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapPost("/tourist-tax/tariffs/legal", async (
                CreateLegalTouristTaxTariffRequest request, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateLegalTariffAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TouristTaxConfigure);

        group.MapGet("/tourist-tax/declaration", async (
                DateOnly from, DateOnly to, string? hotelUnitCode, IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetTouristTaxDeclarationAsync(from, to, hotelUnitCode, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapGet("/tourist-tax/declaration/export", async (
                DateOnly from, DateOnly to, string? hotelUnitCode,
                IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            File(await service.ExportTouristTaxDeclarationAsync(from, to, hotelUnitCode, http.ToOperationContext(), ct)))
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        group.MapPost("/tourist-tax/reservations/{reservationId:guid}", async (
                Guid reservationId, IHotelComplianceService service, HttpContext http, CancellationToken ct) =>
            (await service.AssessTouristTaxAsync(reservationId, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.TouristTaxAssess);

        group.MapGet("/tourist-tax/assessments", async (
                DateOnly from, DateOnly to, IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetAssessmentsAsync(from, to, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        // ---------------------------------------------------------- Frequentation

        group.MapGet("/frequency/nationalities", async (
                DateOnly from, DateOnly to, IHotelComplianceService service, CancellationToken ct) =>
            (await service.GetNationalityFrequencyAsync(from, to, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.PoliceRegisterRead);

        return api;
    }

    private static IResult File(ApplicationResult<ComplianceFile> result) =>
        result is { Succeeded: true, Value: { } file }
            ? Results.File(file.Content, file.ContentType, file.FileName)
            : result.ToHttpResult();
}
