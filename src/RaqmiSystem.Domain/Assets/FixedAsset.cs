using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Assets;

/// <summary>
/// Mode d'amortissement. UN SEUL est livre - le lineaire - et l'enumeration ne ment pas en
/// annoncant les autres : le degressif algerien depend de coefficients par duree que ce lot n'a
/// pas verifies, et une valeur declaree ici serait comprise comme disponible.
/// </summary>
public enum DepreciationMethod
{
    Lineaire = 1
}

/// <summary>Cycle de vie d'une immobilisation.</summary>
public enum FixedAssetStatus
{
    EnService = 1,
    Cedee = 2,
    MiseAuRebut = 3
}

/// <summary>Une annuite du plan d'amortissement, calculee et jamais stockee.</summary>
public sealed record DepreciationInstalment(
    int Year,
    DateOnly From,
    DateOnly To,
    decimal Base,
    decimal Amount,
    decimal Cumulated,
    decimal NetBookValue);

/// <summary>
/// Une immobilisation : un bien durable inscrit a l'actif, amorti sur sa duree d'usage.
///
/// LE PLAN D'AMORTISSEMENT SE CALCULE, IL NE SE STOCKE PAS. Ecrire une ligne par annuite en base
/// creerait une seconde verite : le jour ou quelqu'un corrige la duree d'usage ou la date de mise
/// en service - ce qui arrive, une immobilisation se saisit souvent avant que la facture soit
/// definitive - les lignes ecrites resteraient sur l'ancien plan et personne ne le verrait. Le
/// plan est donc derive de quatre champs, comme « en retard » est derive d'une date.
///
/// L'AMORTISSEMENT COURT DE LA MISE EN SERVICE, PAS DE L'ACQUISITION. Un climatiseur acheté en
/// mars et posé en juin s'amortit a partir de juin : c'est l'usage qui consomme le bien.
///
/// CONVENTION DE PRORATA : jours reels sur une annee de 360 jours (mois de 30 jours), la pratique
/// courante du lineaire. Elle est ecrite ici plutot que devinee, et signalee dans la fiche du
/// module comme demandant une validation par un comptable avant usage fiscal.
///
/// CE MODULE N'ECRIT AUCUNE ECRITURE COMPTABLE. Il tient le registre et rend le plan ; la dotation
/// aux amortissements se saisit dans le module 5.2 comme tout le reste, parce qu'aucun module du
/// produit n'alimente aujourd'hui la comptabilite.
/// </summary>
public sealed class FixedAsset : AuditableEntity
{
    public const int CodeMaxLength = 30;

    public const int LabelMaxLength = 160;

    public const int NoteMaxLength = 500;

    /// <summary>Duree d'usage admise, en annees. Au-dela de 40 ans il ne s'agit plus d'un bien amortissable.</summary>
    public const int MaximumDurationYears = 40;

    private const int DaysPerYear = 360;

    private const int DaysPerMonth = 30;

    private FixedAsset()
    {
    }

    public FixedAsset(
        string hotelUnitCode,
        string code,
        string label,
        string category,
        DateOnly acquiredOn,
        DateOnly commissionedOn,
        decimal acquisitionValue,
        int durationYears,
        DepreciationMethod method,
        string? note)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Code = DomainText.RequireCode(code, nameof(code), CodeMaxLength);
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        Category = DomainText.Require(category, nameof(category), 80);
        AcquisitionValue = DomainText.RequirePositiveAmount(acquisitionValue, nameof(acquisitionValue), 1_000_000_000m);
        Method = DomainText.RequireDefined(method, nameof(method));
        Note = DomainText.Optional(note, nameof(note), NoteMaxLength);

        if (commissionedOn < acquiredOn)
        {
            throw new ArgumentException(
                "La mise en service ne peut pas preceder l'acquisition.", nameof(commissionedOn));
        }

        if (durationYears < 1 || durationYears > MaximumDurationYears)
        {
            throw new ArgumentException(
                $"La duree d'usage doit etre comprise entre 1 et {MaximumDurationYears} ans.", nameof(durationYears));
        }

        AcquiredOn = acquiredOn;
        CommissionedOn = commissionedOn;
        DurationYears = durationYears;
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Label { get; private set; } = string.Empty;

    /// <summary>Famille du bien : « Mobilier », « Materiel de cuisine », « Vehicule »…</summary>
    public string Category { get; private set; } = string.Empty;

    public DateOnly AcquiredOn { get; private set; }

    /// <summary>Date de mise en service : c'est d'elle que court l'amortissement.</summary>
    public DateOnly CommissionedOn { get; private set; }

    public decimal AcquisitionValue { get; private set; }

    public int DurationYears { get; private set; }

    public DepreciationMethod Method { get; private set; }

    public string? Note { get; private set; }

    public FixedAssetStatus Status { get; private set; } = FixedAssetStatus.EnService;

    public DateOnly? DisposedOn { get; private set; }

    /// <summary>Prix de cession. Nul pour une mise au rebut : le bien n'a rien rapporte.</summary>
    public decimal? DisposalProceeds { get; private set; }

    public string? DisposalReason { get; private set; }

    /// <summary>Annuite pleine du lineaire.</summary>
    public decimal AnnualDepreciation => decimal.Round(AcquisitionValue / DurationYears, 2);

    /// <summary>Fin theorique du plan, sans tenir compte d'une cession anticipee.</summary>
    public DateOnly EndsOn => CommissionedOn.AddYears(DurationYears);

    /// <summary>
    /// Amortissement cumule a une date. Borne par la valeur d'acquisition - un bien ne s'amortit
    /// pas au-dela de ce qu'il a coute - et arrete a la date de sortie quand il y en a une.
    /// </summary>
    public decimal CumulatedDepreciationOn(DateOnly date)
    {
        var stop = DisposedOn is { } disposed && disposed < date ? disposed : date;

        if (stop <= CommissionedOn)
        {
            return 0m;
        }

        var days = Math.Min(ElapsedDays(CommissionedOn, stop), DurationYears * DaysPerYear);
        var amount = AcquisitionValue * days / (DurationYears * DaysPerYear);

        return decimal.Round(Math.Min(amount, AcquisitionValue), 2);
    }

    /// <summary>Valeur nette comptable a une date : ce qu'il reste a amortir.</summary>
    public decimal NetBookValueOn(DateOnly date) =>
        decimal.Round(AcquisitionValue - CumulatedDepreciationOn(date), 2);

    /// <summary>
    /// Plan d'amortissement, une ligne par exercice civil. La premiere et la derniere annee sont
    /// au prorata ; la derniere ligne absorbe l'arrondi pour que le cumul tombe EXACTEMENT sur la
    /// valeur d'acquisition - un plan qui laisse 0,01 DA non amorti ne se solde jamais.
    /// </summary>
    public IReadOnlyList<DepreciationInstalment> Schedule()
    {
        var lines = new List<DepreciationInstalment>();

        var last = DisposedOn is { } disposed && disposed < EndsOn ? disposed : EndsOn;

        if (last <= CommissionedOn)
        {
            return lines;
        }

        var total = CumulatedDepreciationOn(last);
        var cumulated = 0m;

        for (var year = CommissionedOn.Year; year <= last.Year; year++)
        {
            var from = year == CommissionedOn.Year ? CommissionedOn : new DateOnly(year, 1, 1);
            var to = year == last.Year ? last : new DateOnly(year + 1, 1, 1);

            if (to <= from)
            {
                continue;
            }

            var openingCumulated = cumulated;
            var closingCumulated = year == last.Year
                ? total
                : decimal.Round(
                    AcquisitionValue * Math.Min(ElapsedDays(CommissionedOn, to), DurationYears * DaysPerYear)
                    / (DurationYears * DaysPerYear),
                    2);

            cumulated = closingCumulated;

            lines.Add(new DepreciationInstalment(
                year,
                from,
                to.AddDays(-1),
                AcquisitionValue,
                decimal.Round(closingCumulated - openingCumulated, 2),
                closingCumulated,
                decimal.Round(AcquisitionValue - closingCumulated, 2)));
        }

        return lines;
    }

    /// <summary>
    /// Sortie du bien : cession contre un prix, ou mise au rebut. Datee, parce que c'est cette
    /// date qui arrete le plan et fixe la valeur nette comptable a comparer au prix de cession.
    /// </summary>
    public void Dispose(DateOnly disposedOn, decimal? proceeds, string reason, bool scrapped)
    {
        if (Status != FixedAssetStatus.EnService)
        {
            throw new InvalidOperationException("Ce bien est deja sorti de l'actif.");
        }

        if (disposedOn < CommissionedOn)
        {
            throw new ArgumentException(
                "La sortie ne peut pas preceder la mise en service.", nameof(disposedOn));
        }

        if (scrapped && proceeds is not null)
        {
            throw new ArgumentException(
                "Une mise au rebut ne rapporte rien : ne saisissez pas de prix de cession.", nameof(proceeds));
        }

        if (!scrapped)
        {
            // Une cession a zero dinar existe (don, reprise) : seul le negatif est refuse.
            if (proceeds is null || proceeds < 0m || decimal.Round(proceeds.Value, 2) != proceeds)
            {
                throw new ArgumentException(
                    "Le prix de cession doit etre un montant positif ou nul, a deux decimales.", nameof(proceeds));
            }
        }

        Status = scrapped ? FixedAssetStatus.MiseAuRebut : FixedAssetStatus.Cedee;
        DisposedOn = disposedOn;
        DisposalProceeds = scrapped ? null : proceeds;
        DisposalReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
    }

    /// <summary>Jours ecoules en convention 30/360, celle du prorata lineaire.</summary>
    private static int ElapsedDays(DateOnly from, DateOnly to)
    {
        var months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        var days = Math.Min(to.Day, DaysPerMonth) - Math.Min(from.Day, DaysPerMonth);

        return Math.Max((months * DaysPerMonth) + days, 0);
    }
}
