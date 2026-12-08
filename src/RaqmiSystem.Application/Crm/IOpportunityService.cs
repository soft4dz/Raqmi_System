using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Crm;

namespace RaqmiSystem.Application.Crm;

public sealed record OpportunityResponse(
    Guid Id,
    string Reference,
    string? HotelUnitCode,
    string Title,
    string ProspectName,
    string? CustomerCode,
    decimal? EstimatedAmount,
    DateOnly? ExpectedCloseOn,
    string Owner,
    OpportunityStage Stage,
    DateTimeOffset StageChangedAt,
    int DaysInStage,
    string? NextAction,
    DateOnly? NextActionOn,
    string? LostReason,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    bool IsStale);

public sealed record CreateOpportunityRequest(
    string Title,
    string ProspectName,
    string Owner,
    string? HotelUnitCode = null,
    string? CustomerCode = null,
    decimal? EstimatedAmount = null,
    DateOnly? ExpectedCloseOn = null);

public sealed record MoveOpportunityRequest(OpportunityStage Stage);

public sealed record PlanNextActionRequest(string? Action, DateOnly? On);

public sealed record LoseOpportunityRequest(string Reason);

/// <summary>
/// Pipeline de prospection : les affaires AVANT qu'elles ne deviennent des clients.
///
/// CE QUE LE MODULE 10.4 NE COUVRAIT PAS. Le CRM tient les clients acquis - segments, fidelite,
/// campagnes, satisfaction. Aucune de ses entites ne represente une affaire en cours, une
/// proposition envoyee, une negociation. C'est le chainon amont, et il manquait entierement.
///
/// PERDU EXIGE UN MOTIF. Un entonnoir qui n'enregistre que les affaires gagnees dit ce qu'on a
/// fait ; celui qui enregistre pourquoi on a perdu dit ce qu'il faut changer.
///
/// GAGNE ET PERDU SONT TERMINAUX : rouvrir une affaire close falsifierait le taux de conversion de
/// la periode ou elle a ete comptee. Une affaire qui repart est une nouvelle affaire.
///
/// LIMITE DITE : ce module ne cree AUCUNE fiche client a la signature, et n'ouvre aucune
/// reservation ni allotement. Gagner une affaire la marque gagnee ; la suite se fait dans les
/// modules 10.4, 10 et 10.6, a la main.
/// </summary>
public interface IOpportunityService
{
    Task<ApplicationResult<IReadOnlyList<OpportunityResponse>>> GetAsync(bool includeClosed, CancellationToken ct);

    Task<ApplicationResult<OpportunityResponse>> CreateAsync(
        CreateOpportunityRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<OpportunityResponse>> MoveAsync(
        Guid opportunityId, MoveOpportunityRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<OpportunityResponse>> PlanNextActionAsync(
        Guid opportunityId, PlanNextActionRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<OpportunityResponse>> WinAsync(
        Guid opportunityId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<OpportunityResponse>> LoseAsync(
        Guid opportunityId, LoseOpportunityRequest request, OperationContext actor, CancellationToken ct);
}
