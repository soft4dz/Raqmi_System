namespace RaqmiSystem.Application.Revenue;

/// <summary>
/// Saisie des recettes de toutes les unites pour une date.
/// <para><see cref="GrandTotal"/> additionne les recettes de TOUS statuts, brouillons et rejetees
/// comprises : c'est le volume saisi, pas du chiffre d'affaires. Les deux montants qui se lisent
/// comme tel sont <see cref="ValidatedTotal"/> (le realise, regle du budget et du PDG) et
/// <see cref="SubmittedTotal"/> (soumis, en attente de controle : provisoire).</para>
/// </summary>
public sealed record UnitDashboardResponse(
    DateOnly BusinessDate,
    IReadOnlyCollection<UnitDashboardRow> Units,
    int TotalUnits,
    int UnitsWithEntry,
    int UnitsMissing,
    int UnitsPendingValidation,
    decimal GrandTotal,
    decimal ValidatedTotal = 0m,
    decimal SubmittedTotal = 0m);
