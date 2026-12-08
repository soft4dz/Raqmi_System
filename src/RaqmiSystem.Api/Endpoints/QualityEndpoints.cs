using RaqmiSystem.Application.Quality;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Domain.Quality;
using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Api.Endpoints;

/// <summary>
/// Qualite et reclamations clients.
///
/// TROIS CLES, comme au journal des anomalies et pour la meme raison. Enregistrer, affecter,
/// repondre et traiter relevent de <c>quality.complaint.manage</c> ; CLOTURER - constater que la
/// reponse a tenu - releve d'une cle distincte. Le geste qui ferme la boucle n'est pas celui qui la
/// parcourt.
///
/// OUVRIR UNE ANOMALIE EXIGE LES DEUX CLES. La route ecrit dans le registre 22.6 ; ne demander que
/// la cle « reclamations » ouvrirait un chemin pour inscrire une anomalie sans jamais avoir recu le
/// droit d'en inscrire une.
///
/// Le perimetre d'unite n'est pas porte ici : ces routes designent leurs objets par Guid, c'est
/// <c>QualityService</c> qui filtre chacune de ses requetes sur le perimetre du jeton.
/// </summary>
internal static class QualityEndpoints
{
    public static RouteGroupBuilder MapQualityEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/complaints").WithTags("Qualité");

        group.MapGet("", async (
            bool? includeClosed,
            ComplaintCategory? category,
            IQualityService service,
            CancellationToken ct) =>
            (await service.GetAsync(includeClosed ?? false, category, ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintRead);

        group.MapGet("/statistics", async (
            DateOnly? from,
            DateOnly? to,
            IQualityService service,
            CancellationToken ct) =>
        {
            // Par defaut les trente derniers jours : une periode assez large pour qu'une tendance
            // se voie, assez courte pour qu'elle parle encore du mois en cours.
            var end = to ?? BusinessClock.Today();
            var start = from ?? end.AddDays(-29);

            return (await service.GetStatisticsAsync(start, end, ct)).ToHttpResult();
        }).RequireAuthorization(PermissionCatalog.ComplaintRead);

        group.MapPost("", async (
            CreateComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.CreateAsync(request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintManage);

        group.MapPost("/{id:guid}/assignment", async (
            Guid id,
            AssignComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.AssignAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintManage);

        group.MapPost("/{id:guid}/response", async (
            Guid id,
            RespondComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.RespondAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintManage);

        group.MapPost("/{id:guid}/resolution", async (
            Guid id,
            ResolveComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.ResolveAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintManage);

        group.MapPost("/{id:guid}/closure", async (
            Guid id,
            CloseComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.CloseAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintClose);

        group.MapPost("/{id:guid}/dismissal", async (
            Guid id,
            DismissComplaintRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.DismissAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintClose);

        group.MapPost("/{id:guid}/anomaly", async (
            Guid id,
            OpenComplaintAnomalyRequest request,
            IQualityService service,
            HttpContext http,
            CancellationToken ct) =>
            (await service.OpenAnomalyAsync(id, request, http.ToOperationContext(), ct)).ToHttpResult())
            .RequireAuthorization(PermissionCatalog.ComplaintManage, PermissionCatalog.AnomalyManage);

        return api;
    }
}
