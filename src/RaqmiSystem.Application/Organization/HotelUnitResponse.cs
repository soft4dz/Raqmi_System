using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Application.Organization;

/// <param name="DocumentPrefix">Préfixe de numérotation choisi, nul s'il est dérivé du code.</param>
/// <param name="EffectiveDocumentPrefix">Préfixe réellement porté par les numéros de factures et d'avoirs.</param>
public sealed record HotelUnitResponse(
    Guid Id,
    string Code,
    string Name,
    HotelUnitType UnitType,
    BusinessSector Sector,
    int DisplayOrder,
    bool IsActive,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy,
    string? DocumentPrefix = null,
    string EffectiveDocumentPrefix = "");
