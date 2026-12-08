using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Fiscalite;

/// <summary>
/// BAREME DU DROIT DE TIMBRE DE QUITTANCE applique aux factures reglees en especes (P1-3).
///
/// Regle en vigueur (Code du timbre consolide 2026, art. 100-I, modifie en dernier lieu par
/// l'article 46 de la loi de finances pour 2025) : les titres qui constatent un paiement sont
/// assujettis a un droit fixe PAR TRANCHE DE 100 DA OU FRACTION DE TRANCHE :
/// <list type="bullet">
///   <item>somme superieure a 300 DA et n'excedant pas 30 000 DA : 1 DA par tranche ;</item>
///   <item>somme superieure a 30 000 DA et n'excedant pas 100 000 DA : 1,5 DA par tranche ;</item>
///   <item>au-dela de 100 000 DA : 2 DA par tranche ;</item>
///   <item>le droit du ne peut etre inferieur a 5 DA. Plus aucun plafond (l'ancien plafond a ete supprime par la LF 2025).</item>
/// </list>
/// Sont exonerees les quittances de sommes reglees par cheque ou virement (art. 258), par depot
/// d'especes en banque (art. 258 quater) et par moyen de paiement electronique (art. 258 quinquies,
/// cree par l'art. 47 LF 2025) : seul le reglement EN ESPECES porte le droit.
///
/// Le bareme est PARAMETRABLE (une loi de finances le change regulierement) : ligne unique, sur le
/// meme modele que <see cref="SifecConfig"/>. Tant qu'aucun administrateur ne l'a enregistre, le
/// bareme par defaut ci-dessus s'applique (<see cref="CreateDefault"/>).
///
/// Lecture retenue, A FAIRE VALIDER par un expert-comptable : le taux de la tranche dans laquelle
/// tombe la SOMME ENTIERE s'applique a toutes ses tranches de 100 DA (bareme « a taux unique par
/// palier », non marginal) ; la somme est le montant TTC regle ; le droit est garde au centime.
/// </summary>
public sealed class StampDutySchedule : AuditableEntity
{
    public const string SingletonKeyValue = "GLOBAL";

    public const string DefaultLegalReference =
        "Code du timbre, art. 100-I (modifié par l'art. 46 LF 2025) ; exonération des paiements électroniques : art. 258 quinquies.";

    public const int LegalReferenceMaxLength = 300;

    public static readonly Guid SingletonId = new("5e77e1f0-0000-4000-8000-000000000003");

    private StampDutySchedule()
    {
    }

    public string SingletonKey { get; private set; } = SingletonKeyValue;

    /// <summary>Faux : aucun droit n'est plus calcule sur les nouveaux reglements en especes.</summary>
    public bool IsEnabled { get; private set; } = true;

    /// <summary>Somme jusqu'a laquelle (incluse) aucun droit n'est du : 300 DA.</summary>
    public decimal ExemptionThreshold { get; private set; } = 300m;

    /// <summary>Taille de la tranche : 100 DA ; toute fraction de tranche compte pour une tranche.</summary>
    public decimal TrancheSize { get; private set; } = 100m;

    /// <summary>Plafond (inclus) du premier palier : 30 000 DA.</summary>
    public decimal FirstBracketCeiling { get; private set; } = 30_000m;

    /// <summary>Droit par tranche du premier palier : 1 DA.</summary>
    public decimal FirstBracketRate { get; private set; } = 1m;

    /// <summary>Plafond (inclus) du deuxieme palier : 100 000 DA.</summary>
    public decimal SecondBracketCeiling { get; private set; } = 100_000m;

    /// <summary>Droit par tranche du deuxieme palier : 1,5 DA.</summary>
    public decimal SecondBracketRate { get; private set; } = 1.5m;

    /// <summary>Droit par tranche au-dela du deuxieme palier : 2 DA.</summary>
    public decimal AboveRate { get; private set; } = 2m;

    /// <summary>Minimum de perception : 5 DA.</summary>
    public decimal MinimumDuty { get; private set; } = 5m;

    /// <summary>Plafond du droit ; null = pas de plafond (regle en vigueur depuis la LF 2025).</summary>
    public decimal? MaximumDuty { get; private set; }

    /// <summary>Texte de reference imprime sur la facture a cote du droit.</summary>
    public string LegalReference { get; private set; } = DefaultLegalReference;

    public static StampDutySchedule CreateDefault()
    {
        return new StampDutySchedule { Id = SingletonId, SingletonKey = SingletonKeyValue };
    }

    public void Update(
        bool isEnabled,
        decimal exemptionThreshold,
        decimal trancheSize,
        decimal firstBracketCeiling,
        decimal firstBracketRate,
        decimal secondBracketCeiling,
        decimal secondBracketRate,
        decimal aboveRate,
        decimal minimumDuty,
        decimal? maximumDuty,
        string? legalReference)
    {
        if (exemptionThreshold < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(exemptionThreshold), exemptionThreshold, "Le seuil d'exoneration ne peut pas etre negatif.");
        }

        if (trancheSize <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(trancheSize), trancheSize, "La tranche doit etre strictement positive.");
        }

        if (firstBracketCeiling < exemptionThreshold)
        {
            throw new ArgumentException("Le plafond du premier palier ne peut pas etre inferieur au seuil d'exoneration.", nameof(firstBracketCeiling));
        }

        if (secondBracketCeiling < firstBracketCeiling)
        {
            throw new ArgumentException("Le plafond du deuxieme palier ne peut pas etre inferieur a celui du premier.", nameof(secondBracketCeiling));
        }

        if (firstBracketRate < 0m || secondBracketRate < 0m || aboveRate < 0m)
        {
            throw new ArgumentException("Un droit par tranche ne peut pas etre negatif.", nameof(firstBracketRate));
        }

        if (minimumDuty < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumDuty), minimumDuty, "Le minimum de perception ne peut pas etre negatif.");
        }

        if (maximumDuty is not null && maximumDuty < minimumDuty)
        {
            throw new ArgumentException("Le plafond du droit ne peut pas etre inferieur au minimum de perception.", nameof(maximumDuty));
        }

        var reference = string.IsNullOrWhiteSpace(legalReference) ? DefaultLegalReference : legalReference.Trim();

        if (reference.Length > LegalReferenceMaxLength)
        {
            throw new ArgumentException($"La reference legale ne peut pas depasser {LegalReferenceMaxLength} caracteres.", nameof(legalReference));
        }

        IsEnabled = isEnabled;
        ExemptionThreshold = exemptionThreshold;
        TrancheSize = trancheSize;
        FirstBracketCeiling = firstBracketCeiling;
        FirstBracketRate = firstBracketRate;
        SecondBracketCeiling = secondBracketCeiling;
        SecondBracketRate = secondBracketRate;
        AboveRate = aboveRate;
        MinimumDuty = minimumDuty;
        MaximumDuty = maximumDuty;
        LegalReference = reference;
    }

    /// <summary>
    /// Droit du sur un NOUVEAU reglement en especes de <paramref name="amount"/> : zero quand le
    /// bareme est desactive.
    /// </summary>
    public decimal ComputeForCashPayment(decimal amount)
    {
        return IsEnabled ? ComputeDuty(amount) : 0m;
    }

    /// <summary>
    /// Application brute du bareme, qu'il soit active ou non : sert aussi a la contre-passation par
    /// un avoir d'un droit deja percu (le droit restant est celui que porterait la somme nette).
    /// </summary>
    public decimal ComputeDuty(decimal amount)
    {
        if (amount <= ExemptionThreshold || amount <= 0m)
        {
            return 0m;
        }

        var tranches = decimal.Ceiling(amount / TrancheSize);

        var rate = amount <= FirstBracketCeiling
            ? FirstBracketRate
            : amount <= SecondBracketCeiling
                ? SecondBracketRate
                : AboveRate;

        var duty = Math.Max(tranches * rate, MinimumDuty);

        if (MaximumDuty is decimal maximum)
        {
            duty = Math.Min(duty, maximum);
        }

        return decimal.Round(duty, 2, MidpointRounding.AwayFromZero);
    }
}
