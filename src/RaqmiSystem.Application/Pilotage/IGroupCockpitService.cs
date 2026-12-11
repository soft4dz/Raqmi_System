using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Le cockpit du PDG (haut de l'ecran 24.2) : chiffres-cles en barres de comparaison,
/// atterrissage, carte des unites, faits marquants, decisions en attente et mix segments /
/// canaux. Lecture pure, restreinte au PERIMETRE D'UNITES de l'appelant (un filtre hors
/// perimetre rend « introuvable »).
/// </summary>
public interface IGroupCockpitService
{
    Task<ApplicationResult<GroupCockpitResponse>> GetCockpitAsync(
        CockpitPeriodKind period,
        DateOnly? reference,
        string? hotelUnitCode,
        IUnitScope scope,
        CancellationToken cancellationToken);
}

/// <summary>Rend le cockpit deja calcule (et deja filtre par droits) en note du comite d'une page A4.</summary>
public interface IGroupCockpitNoteExporter
{
    GroupCockpitNoteFile Render(GroupCockpitResponse cockpit, DateTimeOffset generatedAt);
}
