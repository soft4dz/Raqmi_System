using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Assets;

namespace RaqmiSystem.Application.Assets;

public sealed record FixedAssetResponse(
    Guid Id,
    string HotelUnitCode,
    string Code,
    string Label,
    string Category,
    DateOnly AcquiredOn,
    DateOnly CommissionedOn,
    decimal AcquisitionValue,
    int DurationYears,
    DepreciationMethod Method,
    FixedAssetStatus Status,
    DateOnly EndsOn,
    decimal AnnualDepreciation,
    decimal CumulatedDepreciation,
    decimal NetBookValue,
    DateOnly? DisposedOn,
    decimal? DisposalProceeds,
    string? DisposalReason,
    string? Note);

/// <summary>Une annuite du plan, telle que rendue par l'API. Calculee a chaque appel.</summary>
public sealed record DepreciationInstalmentResponse(
    int Year,
    DateOnly From,
    DateOnly To,
    decimal Amount,
    decimal Cumulated,
    decimal NetBookValue);

public sealed record CreateFixedAssetRequest(
    string HotelUnitCode,
    string Code,
    string Label,
    string Category,
    DateOnly AcquiredOn,
    DateOnly CommissionedOn,
    decimal AcquisitionValue,
    int DurationYears,
    string? Note = null);

/// <summary>
/// Sortie d'un bien. <paramref name="Scrapped"/> distingue la mise au rebut de la cession : un
/// rebut ne rapporte rien, et le prix doit alors etre absent plutot que zero.
/// </summary>
public sealed record DisposeFixedAssetRequest(
    DateOnly DisposedOn,
    string Reason,
    bool Scrapped,
    decimal? Proceeds = null);

/// <summary>
/// Registre des immobilisations et plan d'amortissement.
///
/// LE PLAN EST CALCULE A CHAQUE LECTURE, jamais stocke. Corriger une duree d'usage ou une date de
/// mise en service refait le plan entier ; des lignes ecrites en base seraient restees sur
/// l'ancien, sans que personne ne le voie.
///
/// CE SERVICE N'ECRIT AUCUNE ECRITURE COMPTABLE. Il tient le registre et rend la dotation ; la
/// saisie en comptabilite reste manuelle, comme pour tous les modules du produit aujourd'hui.
///
/// LIMITE DITE : la convention de prorata retenue est 30/360, et seul le LINEAIRE est livre. Le
/// degressif algerien depend de coefficients par duree que ce lot n'a pas verifies. La fiche du
/// module demande une validation comptable avant tout usage fiscal.
/// </summary>
public interface IFixedAssetService
{
    Task<ApplicationResult<IReadOnlyList<FixedAssetResponse>>> GetAsync(bool includeDisposed, CancellationToken ct);

    Task<ApplicationResult<FixedAssetResponse>> CreateAsync(
        CreateFixedAssetRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<FixedAssetResponse>> DisposeAsync(
        Guid assetId, DisposeFixedAssetRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Plan d'amortissement d'un bien, une ligne par exercice civil.</summary>
    Task<ApplicationResult<IReadOnlyList<DepreciationInstalmentResponse>>> GetScheduleAsync(
        Guid assetId, CancellationToken ct);
}
