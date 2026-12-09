namespace RaqmiSystem.Application.HumanResources;

public sealed record IncomeTaxRulesResponse(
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
