namespace RaqmiSystem.Application.HumanResources;

/// <summary>
/// Règles IRG de l'article 104 du CIDTA saisies avec un jeu de paramètres de paie : abattement
/// sur l'impôt, exonération, lissage du régime général et du régime particulier (travailleurs
/// handicapés, retraités). Toutes les valeurs à 0 désactivent ces règles. Voir
/// docs/modules/paie-irg-controle.md pour les valeurs de la loi de finances 2022.
/// </summary>
public sealed record IncomeTaxRulesRequest(
    decimal BaseRoundingStep,
    decimal TaxAbatementRate,
    decimal TaxAbatementMinimum,
    decimal TaxAbatementMaximum,
    decimal ExemptionThreshold,
    decimal SmoothingUpperBound,
    decimal SmoothingMultiplier,
    decimal SmoothingDeduction,
    decimal SpecialSmoothingUpperBound,
    decimal SpecialSmoothingMultiplier,
    decimal SpecialSmoothingDeduction);
