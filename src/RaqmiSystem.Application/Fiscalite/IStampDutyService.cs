using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Fiscalite;

/// <summary>
/// Bareme du droit de timbre de quittance sur les reglements en especes (Code du timbre,
/// art. 100-I). Le bareme est parametrable ; tant qu'aucun n'est enregistre, celui de la loi de
/// finances 2025 s'applique (<see cref="StampDutyScheduleResponse.IsConfigured"/> = faux).
/// Le calcul lui-meme vit dans le domaine (StampDutySchedule) : la facturation l'applique a
/// l'emission d'une facture payable en especes, au reglement en especes et a l'avoir.
/// </summary>
public interface IStampDutyService
{
    Task<StampDutyScheduleResponse> GetScheduleAsync(CancellationToken cancellationToken);

    Task<ApplicationResult<StampDutyScheduleResponse>> SaveScheduleAsync(
        SaveStampDutyScheduleRequest request,
        OperationContext context,
        CancellationToken cancellationToken);

    /// <summary>Droit que porterait un reglement en especes de <paramref name="amount"/> DA.</summary>
    Task<ApplicationResult<StampDutySimulationResponse>> SimulateAsync(decimal amount, CancellationToken cancellationToken);
}

public sealed record StampDutyScheduleResponse(
    bool IsConfigured,
    bool IsEnabled,
    decimal ExemptionThreshold,
    decimal TrancheSize,
    decimal FirstBracketCeiling,
    decimal FirstBracketRate,
    decimal SecondBracketCeiling,
    decimal SecondBracketRate,
    decimal AboveRate,
    decimal MinimumDuty,
    decimal? MaximumDuty,
    string LegalReference,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy);

public sealed record SaveStampDutyScheduleRequest(
    bool IsEnabled,
    decimal ExemptionThreshold,
    decimal TrancheSize,
    decimal FirstBracketCeiling,
    decimal FirstBracketRate,
    decimal SecondBracketCeiling,
    decimal SecondBracketRate,
    decimal AboveRate,
    decimal MinimumDuty,
    decimal? MaximumDuty,
    string? LegalReference);

public sealed record StampDutySimulationResponse(decimal Amount, decimal StampDuty, decimal TotalToPay, string LegalReference);
