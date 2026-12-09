namespace RaqmiSystem.Domain.HumanResources;

/// <summary>
/// Le détail de l'IRG d'un mois, tel qu'un contrôleur le refait à la main : impôt issu du barème,
/// abattement retranché de cet impôt, lissage éventuel, et le montant retenu sur le bulletin.
/// </summary>
/// <param name="BeforeAbatement">IRG issu du barème progressif, avant abattement.</param>
/// <param name="Abatement">Abattement sur l'impôt (40 % borné), jamais supérieur à l'impôt.</param>
/// <param name="Smoothed">Vrai quand la formule de lissage a remplacé l'impôt après abattement.</param>
/// <param name="Amount">IRG retenu sur le bulletin.</param>
public sealed record IncomeTaxResult(
    decimal BeforeAbatement,
    decimal Abatement,
    bool Smoothed,
    decimal Amount)
{
    public static IncomeTaxResult Zero { get; } = new(0m, 0m, false, 0m);
}
