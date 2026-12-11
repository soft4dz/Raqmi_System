using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Quality;

/// <summary>Par où la réclamation est arrivée.</summary>
public enum ComplaintSource
{
    Reception = 1,
    Telephone = 2,
    Courriel = 3,
    AvisEnLigne = 4,
    QuestionnaireSejour = 5,
    Autre = 6
}

/// <summary>Ce sur quoi porte la réclamation. Le SUJET, pas la cause.</summary>
public enum ComplaintCategory
{
    Chambre = 1,
    Proprete = 2,
    Restauration = 3,
    Bruit = 4,
    Accueil = 5,
    Facturation = 6,
    Equipement = 7,
    Autre = 8
}

/// <summary>
/// Pourquoi c'est arrive. LA CAUSE N'EST PAS LE SUJET : « bruit » dit ce dont le client se plaint,
/// « procedure absente » dit ce qu'il faut changer pour que ca cesse. Deux listes distinctes, parce
/// qu'une seule ne repondrait qu'a la premiere question.
/// </summary>
public enum ComplaintRootCause
{
    DefautEquipement = 1,
    ErreurHumaine = 2,
    ProcedureAbsente = 3,
    ProcedureNonSuivie = 4,
    SousEffectif = 5,
    Prestataire = 6,
    AttenteNonTenue = 7,
    HorsControle = 8,
    Autre = 9
}

/// <summary>Cycle de vie d'une reclamation.</summary>
public enum ComplaintStatus
{
    Recue = 1,
    Affectee = 2,
    Resolue = 3,
    Cloturee = 4,
    SansSuite = 5
}

/// <summary>
/// Une reclamation client.
///
/// DEUX HORLOGES, ET C'EST LE SUJET DU MODULE. Un client a qui on repond en vingt minutes et qu'on
/// depanne en trois jours n'a pas vecu la meme chose qu'un client laisse sans nouvelles pendant
/// trois jours puis depanne. Ne mesurer que la resolution masque exactement le pire des deux :
/// <see cref="FirstRespondedAt"/> et <see cref="ResolvedAt"/> sont donc deux dates distinctes, et
/// « en attente de premiere reponse » est l'etat que l'ecran met en avant.
///
/// UNE RECLAMATION SE FERME AVEC UNE CAUSE, PAS SEULEMENT UNE REPONSE. C'est ce qui separe ce
/// module d'une boite de reception : sans cause, on traite cent fois le meme incident sans jamais
/// voir qu'il est le meme. La cause est donc OBLIGATOIRE a la cloture - comme le motif d'une
/// affaire perdue, et pour la meme raison.
///
/// LE GESTE COMMERCIAL EST ENREGISTRE, PAS FACTURE. Savoir ce que les reclamations coutent est
/// precisement ce qu'un module qualite doit dire ; poser la remise sur la note serait un autre
/// geste, avec d'autres droits, et il n'est pas livre.
/// </summary>
public sealed class CustomerComplaint : AuditableEntity
{
    public const int ReferenceMaxLength = 24;

    public const int TitleMaxLength = 200;

    public const int TextMaxLength = 4000;

    public const int NoteMaxLength = 2000;

    private CustomerComplaint()
    {
    }

    public CustomerComplaint(
        string hotelUnitCode,
        string reference,
        string title,
        string description,
        ComplaintSource source,
        ComplaintCategory category,
        string? customerCode,
        Guid? reservationId,
        string? reservationNumber,
        DateTimeOffset now,
        string actor)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Description = DomainText.Require(description, nameof(description), TextMaxLength);
        Source = DomainText.RequireDefined(source, nameof(source));
        Category = DomainText.RequireDefined(category, nameof(category));
        CustomerCode = DomainText.OptionalCode(customerCode, nameof(customerCode), 40);
        ReservationId = reservationId;
        ReservationNumber = DomainText.OptionalCode(reservationNumber, nameof(reservationNumber), 24);
        ReceivedAt = now;
        ReceivedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Reference { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string Description { get; private set; } = string.Empty;

    public ComplaintSource Source { get; private set; }

    public ComplaintCategory Category { get; private set; }

    /// <summary>Client concerne, quand il en est un : une reclamation peut venir d'un passant.</summary>
    public string? CustomerCode { get; private set; }

    public Guid? ReservationId { get; private set; }

    public string? ReservationNumber { get; private set; }

    public ComplaintStatus Status { get; private set; } = ComplaintStatus.Recue;

    public DateTimeOffset ReceivedAt { get; private set; }

    public string ReceivedBy { get; private set; } = string.Empty;

    public string? Assignee { get; private set; }

    public DateTimeOffset? AssignedAt { get; private set; }

    /// <summary>Premiere reponse FAITE AU CLIENT. La date qui compte le plus pour lui.</summary>
    public DateTimeOffset? FirstRespondedAt { get; private set; }

    public string? FirstResponseBy { get; private set; }

    public string? FirstResponseNote { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public string? ResolvedBy { get; private set; }

    public string? Resolution { get; private set; }

    public ComplaintRootCause? RootCause { get; private set; }

    public string? RootCauseNote { get; private set; }

    /// <summary>Geste commercial consenti. ENREGISTRE, jamais pose sur une note.</summary>
    public decimal? GestureAmount { get; private set; }

    public string? GestureNote { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public string? ClosureNote { get; private set; }

    /// <summary>Numero de l'anomalie ouverte depuis cette reclamation, quand quelqu'un l'a demande.</summary>
    public string? AnomalyReference { get; private set; }

    public bool IsOpen => Status is ComplaintStatus.Recue or ComplaintStatus.Affectee or ComplaintStatus.Resolue;

    /// <summary>Le client attend-il encore sa premiere reponse ?</summary>
    public bool IsAwaitingFirstResponse => FirstRespondedAt is null && IsOpen;

    /// <summary>Heures ecoulees jusqu'a la premiere reponse, ou depuis la reception si elle n'est pas venue.</summary>
    public double HoursToFirstResponse(DateTimeOffset now) =>
        Math.Round(((FirstRespondedAt ?? now) - ReceivedAt).TotalHours, 1);

    /// <summary>Heures jusqu'a la resolution, ou depuis la reception tant qu'elle n'est pas venue.</summary>
    public double HoursToResolution(DateTimeOffset now) =>
        Math.Round(((ResolvedAt ?? now) - ReceivedAt).TotalHours, 1);

    public void Assign(string assignee, DateTimeOffset now)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette reclamation est fermee : elle ne s'affecte plus.");
        }

        Assignee = DomainText.Require(assignee, nameof(assignee), 160);
        AssignedAt = now;

        if (Status == ComplaintStatus.Recue)
        {
            Status = ComplaintStatus.Affectee;
        }
    }

    /// <summary>
    /// Enregistre la premiere reponse faite au client. NE SE REECRIT PAS : c'est une date de
    /// performance, et la corriger a posteriori reviendrait a effacer un delai reel.
    /// </summary>
    public void RecordFirstResponse(string note, DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette reclamation est fermee.");
        }

        if (FirstRespondedAt is not null)
        {
            throw new InvalidOperationException(
                "La premiere reponse est deja enregistree : elle ne se reecrit pas.");
        }

        FirstRespondedAt = now;
        FirstResponseBy = DomainText.Require(actor, nameof(actor), 160);
        FirstResponseNote = DomainText.Require(note, nameof(note), NoteMaxLength);
    }

    /// <summary>
    /// Declare la reclamation traitee. La CAUSE est obligatoire : c'est elle qui fera qu'on ne
    /// traitera pas cent fois le meme incident sans voir qu'il est le meme.
    /// </summary>
    public void Resolve(
        string resolution,
        ComplaintRootCause rootCause,
        string? rootCauseNote,
        decimal? gestureAmount,
        string? gestureNote,
        DateTimeOffset now,
        string actor)
    {
        if (Status is not (ComplaintStatus.Recue or ComplaintStatus.Affectee))
        {
            throw new InvalidOperationException(Status == ComplaintStatus.Resolue
                ? "Cette reclamation est deja resolue : elle attend sa cloture."
                : "Cette reclamation est fermee.");
        }

        if (gestureAmount is not null)
        {
            DomainText.RequirePositiveAmount(gestureAmount.Value, nameof(gestureAmount), 10_000_000m);
        }

        Status = ComplaintStatus.Resolue;
        Resolution = DomainText.Require(resolution, nameof(resolution), NoteMaxLength);
        RootCause = DomainText.RequireDefined(rootCause, nameof(rootCause));
        RootCauseNote = DomainText.Optional(rootCauseNote, nameof(rootCauseNote), NoteMaxLength);
        GestureAmount = gestureAmount;
        GestureNote = DomainText.Optional(gestureNote, nameof(gestureNote), NoteMaxLength);
        ResolvedAt = now;
        ResolvedBy = DomainText.Require(actor, nameof(actor), 160);

        // Resoudre vaut premiere reponse quand personne n'en avait note : on a bien parle au
        // client pour lui dire que c'etait regle. Ne pas le faire laisserait un delai de reponse
        // qui court eternellement sur une reclamation traitee.
        FirstRespondedAt ??= now;
        FirstResponseBy ??= ResolvedBy;
        FirstResponseNote ??= Resolution;
    }

    /// <summary>Ferme la boucle : quelqu'un d'autre constate que la reponse a tenu.</summary>
    public void Close(string note, DateTimeOffset now, string actor)
    {
        if (Status != ComplaintStatus.Resolue)
        {
            throw new InvalidOperationException(
                "Seule une reclamation resolue se cloture : traitez-la d'abord.");
        }

        Status = ComplaintStatus.Cloturee;
        ClosureNote = DomainText.Require(note, nameof(note), NoteMaxLength);
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Ferme sans traitement : doublon, fait non avere, hors perimetre. Le motif est obligatoire,
    /// et la reclamation reste lisible - une reclamation effacee est une reclamation qui n'a
    /// jamais existe, ce qu'aucun client n'accepterait.
    /// </summary>
    public void Dismiss(string reason, DateTimeOffset now, string actor)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("Cette reclamation est deja fermee.");
        }

        Status = ComplaintStatus.SansSuite;
        ClosureNote = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Rattache l'anomalie ouverte depuis cette reclamation. Une seule : la seconde signifierait
    /// que le lien n'est pas fiable, et le registre des anomalies porte deja sa propre reference
    /// d'origine.
    /// </summary>
    public void LinkAnomaly(string anomalyReference)
    {
        if (AnomalyReference is not null)
        {
            throw new InvalidOperationException(
                $"Une anomalie ({AnomalyReference}) a deja ete ouverte depuis cette reclamation.");
        }

        AnomalyReference = DomainText.RequireCode(anomalyReference, nameof(anomalyReference), 24);
    }
}
