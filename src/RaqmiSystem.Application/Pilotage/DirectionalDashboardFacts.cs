using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Domain.Revenue;

namespace RaqmiSystem.Application.Pilotage;

/// <summary>Une unite du perimetre lu (deja restreint au perimetre de l'appelant et au filtre).</summary>
public sealed record DirectionalUnitInfo(string Code, string Name, bool IsActive);

/// <summary>
/// Une recette journaliere, TOUS statuts : l'etat de saisie (pastille), le provisoire (soumis)
/// et les alertes du jour en ont besoin. Le CA valide, lui, est lu dans les faits du moteur KPI.
/// </summary>
public sealed record DirectionalEntryFact(
    string HotelUnitCode,
    DateOnly BusinessDate,
    decimal Total,
    DailyRevenueStatus Status);

/// <summary>
/// Tout ce que le calculateur directionnel relit, rapatrie par le service :
/// - <see cref="Recent"/> : les faits du moteur KPI sur <see cref="DirectionalWindows.RecentLoad"/>
///   (periode, comparaison courte, mois du budget, serie de 30 jours et sa superposition J-7) ;
/// - <see cref="PreviousYear"/> : les memes faits sur <see cref="DirectionalWindows.PreviousYearLoad"/> ;
/// - <see cref="Entries"/> : les recettes de tous statuts sur la fenetre proche ;
/// - <see cref="RejectedEntries"/> : les recettes Rejetees datees au plus tard a la date, toutes
///   anciennetes (une recette rejetee reste due tant qu'elle n'est pas resoumise) ;
/// - <see cref="ClosedDays"/> : les clotures de la periode.
/// Les faits peuvent deborder du perimetre : le calculateur ne lit que les unites de
/// <see cref="Units"/>.
/// </summary>
public sealed record DirectionalDashboardFacts(
    IReadOnlyCollection<DirectionalUnitInfo> Units,
    KpiFactSet Recent,
    KpiFactSet PreviousYear,
    IReadOnlyCollection<DirectionalEntryFact> Entries,
    IReadOnlyCollection<DirectionalEntryFact> RejectedEntries,
    IReadOnlyCollection<GroupClosedDayFact> ClosedDays);
