using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Regulatory;

/// <summary>
/// Ce que l'etablissement a DECIDE d'un texte. <c>ToAssess</c> est l'etat par defaut et il est
/// volontairement inconfortable : un texte enregistre et jamais qualifie doit se voir dans une
/// liste de choses a faire, pas dormir en paraissant traite.
/// </summary>
public enum RegulatoryImpact
{
    ToAssess = 1,
    Applicable = 2,
    NotApplicable = 3
}

/// <summary>Avancement d'une echeance de mise en conformite.</summary>
public enum ComplianceDeadlineStatus
{
    Open = 1,
    Done = 2,
    Waived = 3
}

/// <summary>
/// Un texte reglementaire suivi par l'etablissement : loi, decret, arrete, circulaire, note de
/// l'administration fiscale.
///
/// CE QUE CE MODULE EST, ET CE QU'IL N'EST PAS. Il ne va chercher aucun texte tout seul : il n'y
/// a ni abonnement, ni collecte automatique du Journal officiel. C'est un REGISTRE de veille -
/// quelqu'un enregistre le texte, quelqu'un le qualifie, quelqu'un porte les echeances qu'il
/// cree. Le pretendre automatique ferait croire a un exploitant qu'il est couvert par le logiciel,
/// ce qui est exactement l'inverse du service rendu.
/// </summary>
public sealed class RegulatoryText : AuditableEntity
{
    public const int ReferenceMaxLength = 80;

    public const int TitleMaxLength = 300;

    public const int SourceMaxLength = 120;

    public const int SummaryMaxLength = 4000;

    private RegulatoryText()
    {
    }

    public RegulatoryText(string reference, string title, string source, DateOnly publishedOn, string? summary, string? url)
    {
        Reference = DomainText.Require(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Source = DomainText.Require(source, nameof(source), SourceMaxLength);
        PublishedOn = publishedOn;
        Summary = DomainText.Optional(summary, nameof(summary), SummaryMaxLength);
        Url = DomainText.Optional(url, nameof(url), 500);
    }

    /// <summary>Reference officielle du texte (numero de loi, de decret, de circulaire).</summary>
    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    /// <summary>Source : JORADP, DGI, ministere, organisme professionnel...</summary>
    public string Source { get; private set; } = string.Empty;

    public DateOnly PublishedOn { get; private set; }

    public string? Summary { get; private set; }

    public string? Url { get; private set; }

    public RegulatoryImpact Impact { get; private set; } = RegulatoryImpact.ToAssess;

    /// <summary>Motif de la qualification : obligatoire des qu'on tranche, jamais devinable apres coup.</summary>
    public string? ImpactNote { get; private set; }

    public DateTimeOffset? AssessedAt { get; private set; }

    public string? AssessedBy { get; private set; }

    public bool IsArchived { get; private set; }

    /// <summary>
    /// Qualifie le texte. Le motif est OBLIGATOIRE, y compris - et surtout - pour un « non
    /// applicable » : c'est la seule trace qui permettra, dans deux ans, de savoir pourquoi
    /// l'etablissement a decide que ce texte ne le concernait pas.
    /// </summary>
    public void Assess(RegulatoryImpact impact, string note, DateTimeOffset now, string actor)
    {
        DomainText.RequireDefined(impact, nameof(impact));

        if (impact == RegulatoryImpact.ToAssess)
        {
            throw new ArgumentException("Qualifier un texte, c'est trancher : applicable ou non applicable.", nameof(impact));
        }

        Impact = impact;
        ImpactNote = DomainText.Require(note, nameof(note), SummaryMaxLength);
        AssessedAt = now;
        AssessedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Archive un texte devenu sans objet. Refuse tant qu'il n'a pas ete qualifie : archiver
    /// l'inqualifie reviendrait a faire disparaitre du registre une decision jamais prise.
    /// </summary>
    public void Archive()
    {
        if (Impact == RegulatoryImpact.ToAssess)
        {
            throw new InvalidOperationException("Qualifiez le texte avant de l'archiver : un texte non qualifie n'a pas ete traite.");
        }

        IsArchived = true;
    }

    public void Restore() => IsArchived = false;
}

/// <summary>
/// Une echeance de mise en conformite portee par un texte : « declarer avant le 31 janvier »,
/// « afficher le nouveau bareme au 1er mars ».
///
/// <see cref="Owner"/> est obligatoire. Une echeance sans porteur est une echeance que personne
/// ne tient ; c'est le defaut le plus courant des registres de conformite, et il se corrige a la
/// saisie, pas en reunion.
/// </summary>
public sealed class ComplianceDeadline : AuditableEntity
{
    public const int LabelMaxLength = 300;

    public const int NoteMaxLength = 2000;

    private ComplianceDeadline()
    {
    }

    public ComplianceDeadline(Guid regulatoryTextId, string? hotelUnitCode, string label, DateOnly dueOn, string owner)
    {
        RegulatoryTextId = regulatoryTextId;
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        DueOn = dueOn;
        Owner = DomainText.Require(owner, nameof(owner), 160);
    }

    public Guid RegulatoryTextId { get; private set; }

    /// <summary>Unite concernee, ou nul quand l'echeance vaut pour le groupe entier.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Label { get; private set; } = string.Empty;

    public DateOnly DueOn { get; private set; }

    public string Owner { get; private set; } = string.Empty;

    public ComplianceDeadlineStatus Status { get; private set; } = ComplianceDeadlineStatus.Open;

    public DateOnly? SettledOn { get; private set; }

    public string? SettlementNote { get; private set; }

    /// <summary>
    /// En retard : ouverte et deja depassee. Calcule a la lecture contre la date du jour, jamais
    /// stocke - une colonne « en retard » serait fausse des le lendemain de son ecriture.
    /// </summary>
    public bool IsLate(DateOnly today) => Status == ComplianceDeadlineStatus.Open && DueOn < today;

    /// <summary>
    /// Solde l'echeance. <paramref name="waived"/> distingue « fait » de « ecarte » : les deux
    /// ferment la ligne, mais un controleur doit pouvoir compter les echeances ECARTEES a part.
    /// Le compte rendu est obligatoire dans les deux cas.
    /// </summary>
    public void Settle(bool waived, DateOnly settledOn, string note)
    {
        if (Status != ComplianceDeadlineStatus.Open)
        {
            throw new InvalidOperationException("Cette echeance est deja soldee.");
        }

        Status = waived ? ComplianceDeadlineStatus.Waived : ComplianceDeadlineStatus.Done;
        SettledOn = settledOn;
        SettlementNote = DomainText.Require(note, nameof(note), NoteMaxLength);
    }

    public void Reopen(string reason)
    {
        if (Status == ComplianceDeadlineStatus.Open)
        {
            throw new InvalidOperationException("Cette echeance est deja ouverte.");
        }

        Status = ComplianceDeadlineStatus.Open;
        SettledOn = null;
        SettlementNote = DomainText.Require(reason, nameof(reason), NoteMaxLength);
    }
}
