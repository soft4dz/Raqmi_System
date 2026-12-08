using RaqmiSystem.Domain.Organization;

namespace RaqmiSystem.Application.Organization;

/// <param name="Sector">
/// Optionnel pour la compatibilité des clients existants : absent, l'établissement est
/// hôtelier - ce que tout appelant antérieur à la notion créait sans le dire.
/// </param>
/// <param name="DocumentPrefix">
/// Optionnel : préfixe des numéros de factures et d'avoirs de l'établissement
/// (<c>FAC-{préfixe}-2026-000001</c>), 1 à 8 lettres ou chiffres. Absent, il est dérivé du code.
/// </param>
public sealed record CreateHotelUnitRequest(
    string Code,
    string Name,
    HotelUnitType UnitType,
    int DisplayOrder = 0,
    BusinessSector? Sector = null,
    string? DocumentPrefix = null);
