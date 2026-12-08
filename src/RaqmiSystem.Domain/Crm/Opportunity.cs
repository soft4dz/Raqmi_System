using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Crm;

/// <summary>
/// Etapes du pipeline commercial. L'ordre des valeurs est celui de l'entonnoir : il sert au tri
/// et au calcul du taux de passage, pas seulement a nommer.
/// </summary>
public enum OpportunityStage
{
    Nouveau = 1,
    Qualifie = 2,
    Proposition = 3,
    Negociation = 4,
    Gagne = 5,
    Perdu = 6
}

/// <summary>
/// Une affaire en cours : un groupe a loger, un seminaire, un contrat corporate, un partenariat
/// agence.
///
/// CE QUE LE CRM (10.4) NE FAISAIT PAS. Il tient les clients ACQUIS - segments, fidelite,
/// campagnes, satisfaction. Il n'a aucune notion d'affaire non encore gagnee : rien n'y represente
/// un prospect qu'on relance, une proposition envoyee, une negociation en cours. C'est ce chainon
/// que ce module ajoute, en amont du client.
///
/// PERDU EXIGE UN MOTIF, ET C'EST LA SEULE CHOSE QUI REND UN PIPELINE UTILE. Un entonnoir qui
/// enregistre les affaires gagnees dit ce qu'on a fait ; un entonnoir qui enregistre POURQUOI on a
/// perdu dit ce qu'il faut changer. Le prix, le delai, la concurrence, l'absence de reponse ne se
/// corrigent pas au meme endroit.
///
/// GAGNE ET PERDU SONT TERMINAUX. Rouvrir une affaire close falsifierait le taux de conversion de
/// la periode ou elle a ete comptee ; une affaire qui repart est une NOUVELLE affaire, et c'est
/// aussi la verite commerciale.
/// </summary>
public sealed class Opportunity : AuditableEntity
{
    public const int ReferenceMaxLength = 24;

    public const int TitleMaxLength = 200;

    public const int NoteMaxLength = 1000;

    private Opportunity()
    {
    }

    public Opportunity(
        string? hotelUnitCode,
        string reference,
        string title,
        string prospectName,
        string? customerCode,
        decimal? estimatedAmount,
        DateOnly? expectedCloseOn,
        string owner,
        DateTimeOffset now)
    {
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        ProspectName = DomainText.Require(prospectName, nameof(prospectName), 200);
        CustomerCode = DomainText.OptionalCode(customerCode, nameof(customerCode), 40);
        Owner = DomainText.Require(owner, nameof(owner), 160);
        ExpectedCloseOn = expectedCloseOn;

        if (estimatedAmount is not null)
        {
            DomainText.RequirePositiveAmount(estimatedAmount.Value, nameof(estimatedAmount), 1_000_000_000m);
        }

        EstimatedAmount = estimatedAmount;
        StageChangedAt = now;
    }

    /// <summary>Unite pressentie, ou nul quand l'affaire porte sur plusieurs unites.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    /// <summary>Nom du prospect tel qu'il se presente, meme quand il est deja client.</summary>
    public string ProspectName { get; private set; } = string.Empty;

    /// <summary>
    /// Code du client quand il en est deja un. Volontairement un CODE et non une cle etrangere :
    /// une affaire naît souvent avant la fiche client, et exiger le client d'abord obligerait a
    /// creer des fiches pour des prospects qui ne signeront jamais.
    /// </summary>
    public string? CustomerCode { get; private set; }

    public decimal? EstimatedAmount { get; private set; }

    public DateOnly? ExpectedCloseOn { get; private set; }

    public string Owner { get; private set; } = string.Empty;

    public OpportunityStage Stage { get; private set; } = OpportunityStage.Nouveau;

    /// <summary>Date du dernier changement d'etape : elle donne l'age de l'affaire dans son etape.</summary>
    public DateTimeOffset StageChangedAt { get; private set; }

    /// <summary>Prochaine action prevue, en clair : « rappeler apres le comite du 12 ».</summary>
    public string? NextAction { get; private set; }

    public DateOnly? NextActionOn { get; private set; }

    public string? LostReason { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public bool IsOpen => Stage is not (OpportunityStage.Gagne or OpportunityStage.Perdu);

    /// <summary>
    /// Affaire ouverte dont la prochaine action est passee - ou qui n'en a aucune. C'est le seul
    /// vrai defaut d'un pipeline : une affaire que personne ne relance meurt sans qu'on le voie.
    /// Calcule a la lecture, jamais stocke.
    /// </summary>
    public bool IsStale(DateOnly today) =>
        IsOpen && (NextActionOn is null || NextActionOn.Value < today);

    /// <summary>
    /// Fait avancer - ou reculer - l'affaire dans l'entonnoir. Reculer est permis : une
    /// negociation qui retombe en proposition est un fait commercial courant, et l'interdire
    /// pousserait a fermer l'affaire pour en rouvrir une autre, ce qui fausserait tout.
    /// </summary>
    public void MoveTo(OpportunityStage stage, DateTimeOffset now)
    {
        DomainText.RequireDefined(stage, nameof(stage));

        if (!IsOpen)
        {
            throw new InvalidOperationException(
                "Cette affaire est close : une affaire qui repart est une nouvelle affaire.");
        }

        if (stage is OpportunityStage.Gagne or OpportunityStage.Perdu)
        {
            throw new ArgumentException(
                "Gagner ou perdre une affaire sont des gestes a part : ils demandent une date et, pour une perte, un motif.",
                nameof(stage));
        }

        if (stage == Stage)
        {
            return;
        }

        Stage = stage;
        StageChangedAt = now;
    }

    /// <summary>Planifie la prochaine relance. La vider est permis : l'affaire devient alors sans suite prevue.</summary>
    public void PlanNextAction(string? action, DateOnly? on)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette affaire est close.");
        }

        NextAction = DomainText.Optional(action, nameof(action), NoteMaxLength);
        NextActionOn = on;
    }

    public void Win(DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette affaire est deja close.");
        }

        Stage = OpportunityStage.Gagne;
        StageChangedAt = now;
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
        NextAction = null;
        NextActionOn = null;
    }

    /// <summary>Perd l'affaire. Le motif est obligatoire : c'est la seule information exploitable d'une perte.</summary>
    public void Lose(string reason, DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette affaire est deja close.");
        }

        Stage = OpportunityStage.Perdu;
        LostReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        StageChangedAt = now;
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
        NextAction = null;
        NextActionOn = null;
    }
}
