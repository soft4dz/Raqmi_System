using RaqmiSystem.Application.Directives;
using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Decisions et instructions de direction.
///
/// ACCUSER RECEPTION A SA PROPRE CLE, et c'est le point du module : tout le monde doit pouvoir
/// accuser reception d'une consigne, personne ne doit pouvoir en diffuser une sans en avoir le
/// droit. Donner les deux a la meme cle rendrait la diffusion aussi banale que la lecture.
/// </summary>
internal static class DirectiveEndpoints
{
    public static RouteGroupBuilder MapDirectiveEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/instructions").WithTags("Instructions de direction");

        group.MapGet("", async (bool? includeClosed, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.GetInstructionsAsync(includeClosed ?? false, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionRead);

        group.MapPost("", async (CreateInstructionRequest request, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionManage);

        group.MapPut("/{id:guid}", async (Guid id, ReviseInstructionRequest request, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.ReviseAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionManage);

        group.MapPost("/{id:guid}/issue", async (Guid id, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.IssueAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionManage);

        group.MapPost("/{id:guid}/acknowledge", async (Guid id, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.AcknowledgeAsync(id, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionAcknowledge);

        group.MapPost("/{id:guid}/close", async (Guid id, CloseInstructionRequest request, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.CloseAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionManage);

        group.MapPost("/{id:guid}/cancel", async (Guid id, CancelInstructionRequest request, IDirectiveService service, HttpContext http, CancellationToken ct) =>
            (await service.CancelAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.InstructionManage);

        return api;
    }
}
