using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Directives;

public enum InstructionStatus
{
    Draft = 1,
    Issued = 2,
    Closed = 3,
    Cancelled = 4
}

public enum InstructionPriority
{
    Normal = 1,
    Important = 2,
    Urgent = 3
}

/// <summary>
/// Une instruction de direction : la note qu'un dirigeant adresse a ses equipes et dont il veut
/// savoir qui l'a lue.
///
/// LE BROUILLON N'EST PAS UNE COMMODITE, C'EST LA REGLE. Une instruction se redige, se relit,
/// puis se DIFFUSE ; une fois diffusee son texte est fige. Laisser modifier le corps d'une
/// instruction deja lue et accusee reception rendrait les accuses mensongers : chacun aurait
/// accuse reception d'un texte qui n'est plus celui qu'il a lu. C'est le meme principe qu'une
/// facture emise.
///
/// LA CLOTURE EXIGE UN COMPTE RENDU. Une instruction fermee sans dire ce qui a ete fait ne se
/// distingue pas d'une instruction oubliee.
/// </summary>
public sealed class DirectionInstruction : AuditableEntity
{
    public const int TitleMaxLength = 200;

    public const int BodyMaxLength = 8000;

    public const int NoteMaxLength = 2000;

    private readonly List<InstructionAcknowledgement> acknowledgements = [];

    private DirectionInstruction()
    {
    }

    public DirectionInstruction(string? hotelUnitCode, string title, string body, InstructionPriority priority, DateOnly? dueOn)
    {
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Body = DomainText.Require(body, nameof(body), BodyMaxLength);
        Priority = DomainText.RequireDefined(priority, nameof(priority));
        DueOn = dueOn;
    }

    /// <summary>Unite visee, ou nul quand l'instruction s'adresse au groupe entier.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public InstructionPriority Priority { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public InstructionStatus Status { get; private set; } = InstructionStatus.Draft;

    public DateTimeOffset? IssuedAt { get; private set; }

    public string? IssuedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public string? ClosedBy { get; private set; }

    public string? ClosureNote { get; private set; }

    public IReadOnlyList<InstructionAcknowledgement> Acknowledgements => acknowledgements;

    public int AcknowledgementCount => acknowledgements.Count;

    /// <summary>En retard : diffusee, non close, et l'echeance est passee.</summary>
    public bool IsLate(DateOnly today) => Status == InstructionStatus.Issued && DueOn is { } due && due < today;

    /// <summary>Modification du fond : possible tant que rien n'est diffuse, et seulement alors.</summary>
    public void Revise(string title, string body, InstructionPriority priority, DateOnly? dueOn)
    {
        if (Status != InstructionStatus.Draft)
        {
            throw new InvalidOperationException(
                "Cette instruction est deja diffusee : son texte est fige. Cloturez-la et diffusez-en une nouvelle.");
        }

        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Body = DomainText.Require(body, nameof(body), BodyMaxLength);
        Priority = DomainText.RequireDefined(priority, nameof(priority));
        DueOn = dueOn;
    }

    public void Issue(DateTimeOffset now, string actor)
    {
        if (Status != InstructionStatus.Draft)
        {
            throw new InvalidOperationException("Seul un brouillon se diffuse.");
        }

        Status = InstructionStatus.Issued;
        IssuedAt = now;
        IssuedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Accuse de reception. Refuse avant diffusion - on n'accuse pas reception d'un brouillon -
    /// et une seule fois par personne : l'unicite est aussi garantie en base, parce que deux
    /// clics rapides sur le meme bouton ne doivent pas gonfler le compteur de lecteurs.
    /// </summary>
    public InstructionAcknowledgement Acknowledge(string actor, DateTimeOffset now)
    {
        if (Status != InstructionStatus.Issued)
        {
            throw new InvalidOperationException(Status == InstructionStatus.Draft
                ? "Cette instruction n'est pas encore diffusee."
                : "Cette instruction est close : elle n'attend plus d'accuse de reception.");
        }

        var normalized = DomainText.Require(actor, nameof(actor), 160);

        if (acknowledgements.Any(current => string.Equals(current.Actor, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Vous avez deja accuse reception de cette instruction.");
        }

        var acknowledgement = new InstructionAcknowledgement(Id, normalized, now);
        acknowledgements.Add(acknowledgement);

        return acknowledgement;
    }

    public void Close(string note, DateTimeOffset now, string actor)
    {
        if (Status != InstructionStatus.Issued)
        {
            throw new InvalidOperationException("Seule une instruction diffusee se cloture.");
        }

        Status = InstructionStatus.Closed;
        ClosureNote = DomainText.Require(note, nameof(note), NoteMaxLength);
        ClosedAt = now;
        ClosedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Annulation d'un brouillon jamais diffuse. Une instruction diffusee ne s'annule pas : elle
    /// se cloture avec un compte rendu, parce que des gens l'ont deja lue et appliquee.
    /// </summary>
    public void Cancel(string reason)
    {
        if (Status != InstructionStatus.Draft)
        {
            throw new InvalidOperationException(
                "Une instruction diffusee ne s'annule pas : cloturez-la en disant ce qui a ete decide.");
        }

        Status = InstructionStatus.Cancelled;
        ClosureNote = DomainText.Require(reason, nameof(reason), NoteMaxLength);
    }
}

/// <summary>Un accuse de reception nominatif et date.</summary>
public sealed class InstructionAcknowledgement
{
    private InstructionAcknowledgement()
    {
    }

    internal InstructionAcknowledgement(Guid instructionId, string actor, DateTimeOffset acknowledgedAt)
    {
        InstructionId = instructionId;
        Actor = actor;
        AcknowledgedAt = acknowledgedAt;
    }

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid InstructionId { get; private set; }

    public string Actor { get; private set; } = string.Empty;

    public DateTimeOffset AcknowledgedAt { get; private set; }
}
