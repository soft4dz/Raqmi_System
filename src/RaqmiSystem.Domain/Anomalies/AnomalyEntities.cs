using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Anomalies;

/// <summary>D'ou vient le signalement. Sert a savoir ou porter la correction, pas a classer.</summary>
public enum AnomalySource
{
    Client = 1,
    Collaborateur = 2,
    Controle = 3,
    Maintenance = 4,
    Autre = 5
}

/// <summary>Gravite declaree a la saisie. Trois niveaux : au-dela, personne ne les distingue.</summary>
public enum AnomalySeverity
{
    Mineure = 1,
    Majeure = 2,
    Critique = 3
}

/// <summary>Cycle de vie d'une anomalie.</summary>
public enum AnomalyStatus
{
    Declaree = 1,
    Affectee = 2,
    Corrigee = 3,
    Cloturee = 4,
    SansSuite = 5
}

/// <summary>
/// Une anomalie signalee : un fait constate qui ne va pas, qu'il ait ete trouve par un controle,
/// rapporte par un client ou remonte par un collaborateur.
///
/// CE QUE CE MODULE AJOUTE AUX CHECKLISTS (22.4), QUI ENREGISTRENT DEJA DES « NON CONFORME ».
/// Une checklist ne voit que ce qu'elle inspecte, quand elle est jouee. Une anomalie signalee
/// spontanement - un client qui se plaint du bruit, un serveur qui trouve une porte coupe-feu
/// bloquee - n'entre dans aucune grille d'inspection et n'a nulle part ou aller. Ce registre est
/// cet endroit, et il porte en plus ce qu'une reponse de checklist ne porte pas : un
/// responsable nomme, une correction datee, une verification par quelqu'un d'autre.
///
/// CORRIGER ET CLOTURER SONT DEUX GESTES, ET C'EST TOUT L'INTERET. Celui qui repare declare la
/// correction ; quelqu'un d'autre constate qu'elle tient et ferme la ligne. Les deux noms et les
/// deux dates sont conserves separement - c'est ce qu'un controleur regarde.
///
/// LE MODULE NE BLOQUE PAS le cas ou la meme personne fait les deux : dans un etablissement de
/// dix salaries ce serait ingerable, et un garde qu'on contourne en se preter un compte est pire
/// que pas de garde. La separation est portee par une CLE distincte (<c>quality.anomaly.close</c>)
/// et par la trace, pas par un refus.
///
/// UNE ANOMALIE NE SE SUPPRIME PAS. « Sans suite » existe, avec un motif obligatoire : effacer la
/// ligne effacerait le fait constate, et c'est precisement ce qu'un registre sert a empecher.
/// </summary>
public sealed class AnomalyReport : AuditableEntity
{
    public const int ReferenceMaxLength = 24;

    public const int TitleMaxLength = 200;

    public const int TextMaxLength = 4000;

    public const int NoteMaxLength = 2000;

    private AnomalyReport()
    {
    }

    public AnomalyReport(
        string hotelUnitCode,
        string reference,
        string title,
        string description,
        AnomalySource source,
        AnomalySeverity severity,
        string? location,
        DateOnly? dueOn,
        string? sourceReference,
        DateTimeOffset now,
        string actor)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Description = DomainText.Require(description, nameof(description), TextMaxLength);
        Source = DomainText.RequireDefined(source, nameof(source));
        Severity = DomainText.RequireDefined(severity, nameof(severity));
        Location = DomainText.Optional(location, nameof(location), 200);
        DueOn = dueOn;
        SourceReference = DomainText.Optional(sourceReference, nameof(sourceReference), 120);
        DeclaredAt = now;
        DeclaredBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Numero parlant, attribue par le service. C'est par lui qu'on en parle en reunion.</summary>
    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public AnomalySource Source { get; private set; }

    public AnomalySeverity Severity { get; private set; }

    public AnomalyStatus Status { get; private set; } = AnomalyStatus.Declaree;

    /// <summary>Ou, dans l'etablissement : « chambre 214 », « cuisine froide », « ponton A ».</summary>
    public string? Location { get; private set; }

    /// <summary>
    /// Reference LIBRE de l'origine - « checklist CH-2026-014 », « reclamation 233 ». Volontairement
    /// du texte et non une cle etrangere : rattacher en dur obligerait ce module a connaitre tous
    /// ceux qui peuvent produire une anomalie, et il n'y en a pas de liste fermee.
    /// </summary>
    public string? SourceReference { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public DateTimeOffset DeclaredAt { get; private set; }

    public string DeclaredBy { get; private set; } = string.Empty;

    public string? Assignee { get; private set; }

    public DateTimeOffset? AssignedAt { get; private set; }

    public string? CorrectionNote { get; private set; }

    public string? CorrectedBy { get; private set; }

    public DateTimeOffset? CorrectedAt { get; private set; }

    public string? ClosureNote { get; private set; }

    public string? ClosedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>
    /// Ouverte et deja depassee. Calcule a la lecture contre la date du jour, jamais stocke : une
    /// colonne « en retard » serait fausse des le lendemain de son ecriture.
    /// </summary>
    public bool IsLate(DateOnly today) => IsOpen && DueOn is { } due && due < today;

    public bool IsOpen => Status is AnomalyStatus.Declaree or AnomalyStatus.Affectee or AnomalyStatus.Corrigee;

    /// <summary>
    /// Confie l'anomalie a quelqu'un. Reaffecter est permis tant qu'elle n'est pas fermee - un
    /// depart, un conge, une erreur d'aiguillage arrivent - et la nouvelle affectation ecrase
    /// simplement la precedente.
    /// </summary>
    public void Assign(string assignee, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette anomalie est fermee : elle ne s'affecte plus.");
        }

        Assignee = DomainText.Require(assignee, nameof(assignee), 160);
        AssignedAt = now;

        if (Status == AnomalyStatus.Declaree)
        {
            Status = AnomalyStatus.Affectee;
        }
    }

    /// <summary>
    /// Declare la correction faite. Le compte rendu est obligatoire : « corrige » sans dire QUOI
    /// ne permet ni de verifier, ni de retrouver la cause si le defaut revient.
    /// </summary>
    public void Correct(string note, DateTimeOffset now, string actor)
    {
        if (Status is not (AnomalyStatus.Declaree or AnomalyStatus.Affectee))
        {
            throw new InvalidOperationException(Status == AnomalyStatus.Corrigee
                ? "Cette anomalie est deja corrigee : elle attend sa cloture."
                : "Cette anomalie est fermee.");
        }

        Status = AnomalyStatus.Corrigee;
        CorrectionNote = DomainText.Require(note, nameof(note), NoteMaxLength);
        CorrectedBy = DomainText.Require(actor, nameof(actor), 160);
        CorrectedAt = now;
    }

    /// <summary>
    /// Constate que la correction tient et ferme la ligne. N'est possible qu'APRES la correction :
    /// cloturer une anomalie que personne n'a declaree corrigee reviendrait a la faire disparaitre.
    /// </summary>
    public void Close(string note, DateTimeOffset now, string actor)
    {
        if (Status != AnomalyStatus.Corrigee)
        {
            throw new InvalidOperationException(
                "Seule une anomalie declaree corrigee se cloture : faites d'abord constater la correction.");
        }

        Status = AnomalyStatus.Cloturee;
        ClosureNote = DomainText.Require(note, nameof(note), NoteMaxLength);
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
        ClosedAt = now;
    }

    /// <summary>
    /// Ferme sans correction : doublon, fait non avere, hors perimetre. Le motif est obligatoire -
    /// c'est la seule trace qui expliquera, plus tard, pourquoi rien n'a ete fait.
    /// </summary>
    public void Dismiss(string reason, DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette anomalie est deja fermee.");
        }

        Status = AnomalyStatus.SansSuite;
        ClosureNote = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
        ClosedAt = now;
    }
}
