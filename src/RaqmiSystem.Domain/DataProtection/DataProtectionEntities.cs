using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.DataProtection;

/// <summary>
/// Ce qui autorise l'etablissement a traiter la donnee. Le consentement n'est qu'une base parmi
/// d'autres, et c'est important : une fiche police est traitee au titre d'une OBLIGATION LEGALE,
/// pas d'un consentement, et demander l'accord du client pour elle serait faux.
/// </summary>
public enum ProcessingLegalBasis
{
    Consent = 1,
    Contract = 2,
    LegalObligation = 3,
    LegitimateInterest = 4
}

/// <summary>
/// Une activite de traitement inscrite au registre : « fichier clients », « fiches de police »,
/// « videosurveillance », « campagnes marketing ».
///
/// <see cref="RetentionMonths"/> EST OBLIGATOIRE, et c'est le champ qui fait tout le travail. Un
/// registre qui ne dit pas combien de temps la donnee est conservee ne sert a rien : c'est
/// precisement la question posee en controle, et la seule qui oblige a decider quelque chose.
/// </summary>
public sealed class ProcessingActivity : AuditableEntity
{
    public const int CodeMaxLength = 40;

    public const int NameMaxLength = 200;

    public const int TextMaxLength = 2000;

    private ProcessingActivity()
    {
    }

    public ProcessingActivity(
        string code,
        string name,
        string purpose,
        ProcessingLegalBasis legalBasis,
        string dataCategories,
        string? recipients,
        int retentionMonths,
        string owner,
        string? hotelUnitCode)
    {
        Code = DomainText.RequireCode(code, nameof(code), CodeMaxLength);
        Name = DomainText.Require(name, nameof(name), NameMaxLength);
        Purpose = DomainText.Require(purpose, nameof(purpose), TextMaxLength);
        LegalBasis = DomainText.RequireDefined(legalBasis, nameof(legalBasis));
        DataCategories = DomainText.Require(dataCategories, nameof(dataCategories), TextMaxLength);
        Recipients = DomainText.Optional(recipients, nameof(recipients), TextMaxLength);
        RetentionMonths = RequireRetention(retentionMonths);
        Owner = DomainText.Require(owner, nameof(owner), 160);
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    /// <summary>Finalite : a quoi sert la donnee. En clair, pas en jargon.</summary>
    public string Purpose { get; private set; } = string.Empty;

    public ProcessingLegalBasis LegalBasis { get; private set; }

    /// <summary>Categories de donnees traitees : identite, coordonnees, sejour, paiement...</summary>
    public string DataCategories { get; private set; } = string.Empty;

    /// <summary>Destinataires : qui recoit la donnee, en interne comme en externe.</summary>
    public string? Recipients { get; private set; }

    /// <summary>Duree de conservation en mois. De 1 mois a 50 ans.</summary>
    public int RetentionMonths { get; private set; }

    public string Owner { get; private set; } = string.Empty;

    /// <summary>Unite concernee, ou nul quand le traitement vaut pour le groupe entier.</summary>
    public string? HotelUnitCode { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Vrai quand ce traitement repose sur le consentement : c'est LE cas ou un consentement
    /// retire doit faire cesser le traitement, et le seul ou le registre des consentements a un
    /// sens. Les autres bases ne se retirent pas.
    /// </summary>
    public bool RequiresConsent => LegalBasis == ProcessingLegalBasis.Consent;

    public void Update(
        string name,
        string purpose,
        ProcessingLegalBasis legalBasis,
        string dataCategories,
        string? recipients,
        int retentionMonths,
        string owner)
    {
        Name = DomainText.Require(name, nameof(name), NameMaxLength);
        Purpose = DomainText.Require(purpose, nameof(purpose), TextMaxLength);
        LegalBasis = DomainText.RequireDefined(legalBasis, nameof(legalBasis));
        DataCategories = DomainText.Require(dataCategories, nameof(dataCategories), TextMaxLength);
        Recipients = DomainText.Optional(recipients, nameof(recipients), TextMaxLength);
        RetentionMonths = RequireRetention(retentionMonths);
        Owner = DomainText.Require(owner, nameof(owner), 160);
    }

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;

    private static int RequireRetention(int months)
    {
        if (months is < 1 or > 600)
        {
            throw new ArgumentException("La duree de conservation doit etre comprise entre 1 et 600 mois.", nameof(months));
        }

        return months;
    }
}

/// <summary>
/// Le consentement d'une personne pour un traitement donne.
///
/// LE RETRAIT N'EFFACE PAS LE CONSENTEMENT, IL LE DATE. Supprimer la ligne au retrait rendrait
/// l'etablissement incapable de prouver qu'il avait le droit de traiter la donnee AVANT ce
/// retrait - c'est-a-dire exactement la periode sur laquelle on lui demandera des comptes. Le
/// consentement retire reste donc, avec ses deux dates.
/// </summary>
public sealed class ConsentRecord : AuditableEntity
{
    public const int SubjectMaxLength = 80;

    public const int ChannelMaxLength = 80;

    private ConsentRecord()
    {
    }

    public ConsentRecord(
        string activityCode,
        string subjectReference,
        string subjectName,
        string channel,
        DateOnly givenOn,
        string? hotelUnitCode)
    {
        ActivityCode = DomainText.RequireCode(activityCode, nameof(activityCode), ProcessingActivity.CodeMaxLength);
        SubjectReference = DomainText.RequireCode(subjectReference, nameof(subjectReference), SubjectMaxLength);
        SubjectName = DomainText.Require(subjectName, nameof(subjectName), ProcessingActivity.NameMaxLength);
        Channel = DomainText.Require(channel, nameof(channel), ChannelMaxLength);
        GivenOn = givenOn;
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
    }

    public string ActivityCode { get; private set; } = string.Empty;

    /// <summary>Reference de la personne : code client, numero de dossier, adresse courriel.</summary>
    public string SubjectReference { get; private set; } = string.Empty;

    public string SubjectName { get; private set; } = string.Empty;

    /// <summary>Comment le consentement a ete recueilli : comptoir, formulaire web, courriel.</summary>
    public string Channel { get; private set; } = string.Empty;

    public DateOnly GivenOn { get; private set; }

    public DateOnly? WithdrawnOn { get; private set; }

    public string? WithdrawalNote { get; private set; }

    public string? HotelUnitCode { get; private set; }

    public bool IsActive => WithdrawnOn is null;

    /// <summary>
    /// Retire le consentement. La date ne peut pas preceder celle du recueil - un consentement
    /// retire avant d'avoir ete donne n'existe pas - et le retrait ne se rejoue pas.
    /// </summary>
    public void Withdraw(DateOnly withdrawnOn, string? note)
    {
        if (WithdrawnOn is not null)
        {
            throw new InvalidOperationException("Ce consentement est deja retire.");
        }

        if (withdrawnOn < GivenOn)
        {
            throw new ArgumentException("Le retrait ne peut pas preceder le recueil du consentement.", nameof(withdrawnOn));
        }

        WithdrawnOn = withdrawnOn;
        WithdrawalNote = DomainText.Optional(note, nameof(note), ProcessingActivity.TextMaxLength);
    }
}
