using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Compliance;

/// <summary>Pièce d'identité présentée à l'arrivée.</summary>
public enum IdentityDocumentKind
{
    CarteIdentite = 1,
    Passeport = 2,
    PermisConduire = 3,
    TitreSejour = 4,
    Autre = 5
}

/// <summary>
/// Une fiche du registre des voyageurs - la « fiche de police ».
///
/// C'EST UNE OBLIGATION LEGALE, PAS UN CONFORT. Un etablissement d'hebergement tient le registre
/// des personnes qu'il loge et le presente sur demande. C'est d'ailleurs l'exemple que porte le
/// module 23.2 : une fiche de police se traite au titre d'une OBLIGATION LEGALE, jamais du
/// consentement - demander l'accord du client pour elle serait faux, et son refus ne dispenserait
/// de rien.
///
/// UNE FICHE NE S'EFFACE PAS, ELLE SE CORRIGE OU S'ANNULE AVEC UN MOTIF. Un numero de passeport
/// mal saisi se rectifie ; une personne finalement absente s'annule en le disant. Supprimer la
/// ligne ferait disparaitre du registre quelqu'un qui a dormi la - exactement ce qu'un registre
/// sert a empecher.
///
/// LA NATIONALITE PAIE DEUX FOIS : elle est exigee par le registre, et c'est elle qui alimente la
/// frequentation par nationalite que le tourisme demande. Une seule saisie, deux usages.
/// </summary>
public sealed class PoliceRecord : AuditableEntity
{
    public const int NameMaxLength = 120;

    public const int DocumentNumberMaxLength = 60;

    public const int TextMaxLength = 200;

    public const int NoteMaxLength = 500;

    private PoliceRecord()
    {
    }

    public PoliceRecord(
        Guid reservationId,
        string hotelUnitCode,
        string reservationNumber,
        string lastName,
        string firstName,
        DateOnly birthDate,
        string nationality,
        IdentityDocumentKind documentKind,
        string documentNumber,
        DateOnly arrivedOn,
        DateOnly? departedOn,
        string? birthPlace,
        string? residence,
        string? comingFrom,
        bool isPrimary,
        DateOnly today)
    {
        ReservationId = reservationId;
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        ReservationNumber = DomainText.RequireCode(reservationNumber, nameof(reservationNumber), 24);
        LastName = DomainText.Require(lastName, nameof(lastName), NameMaxLength);
        FirstName = DomainText.Require(firstName, nameof(firstName), NameMaxLength);

        // Une date de naissance dans le futur n'est pas une faute de frappe rattrapable plus tard :
        // elle rendrait le registre invalide le jour ou on le presente.
        if (birthDate >= today)
        {
            throw new ArgumentException("La date de naissance doit etre dans le passe.", nameof(birthDate));
        }

        BirthDate = birthDate;
        Nationality = DomainText.Require(nationality, nameof(nationality), 80);
        DocumentKind = DomainText.RequireDefined(documentKind, nameof(documentKind));
        DocumentNumber = DomainText.Require(documentNumber, nameof(documentNumber), DocumentNumberMaxLength);

        if (departedOn is { } departure && departure < arrivedOn)
        {
            throw new ArgumentException("Le depart ne peut pas preceder l'arrivee.", nameof(departedOn));
        }

        ArrivedOn = arrivedOn;
        DepartedOn = departedOn;
        BirthPlace = DomainText.Optional(birthPlace, nameof(birthPlace), TextMaxLength);
        Residence = DomainText.Optional(residence, nameof(residence), TextMaxLength);
        ComingFrom = DomainText.Optional(comingFrom, nameof(comingFrom), TextMaxLength);
        IsPrimary = isPrimary;
    }

    public Guid ReservationId { get; private set; }

    public string HotelUnitCode { get; private set; } = string.Empty;

    /// <summary>Numero du sejour, recopie : le registre se relit sans jointure des annees apres.</summary>
    public string ReservationNumber { get; private set; } = string.Empty;

    public string LastName { get; private set; } = string.Empty;

    public string FirstName { get; private set; } = string.Empty;

    public DateOnly BirthDate { get; private set; }

    public string? BirthPlace { get; private set; }

    public string Nationality { get; private set; } = string.Empty;

    public IdentityDocumentKind DocumentKind { get; private set; }

    public string DocumentNumber { get; private set; } = string.Empty;

    /// <summary>Residence habituelle declaree.</summary>
    public string? Residence { get; private set; }

    /// <summary>Provenance declaree a l'arrivee.</summary>
    public string? ComingFrom { get; private set; }

    public DateOnly ArrivedOn { get; private set; }

    public DateOnly? DepartedOn { get; private set; }

    /// <summary>La personne au nom de qui le sejour est enregistre.</summary>
    public bool IsPrimary { get; private set; }

    public bool IsCancelled { get; private set; }

    public string? CancellationReason { get; private set; }

    /// <summary>Nombre de fois que la fiche a ete rectifiee. Une rectification se voit.</summary>
    public int AmendmentCount { get; private set; }

    public DateTimeOffset? AmendedAt { get; private set; }

    public string? AmendedBy { get; private set; }

    /// <summary>
    /// Rectifie une fiche : numero de passeport mal lu, nom mal orthographie. La correction est
    /// COMPTEE et datee - un registre dont les lignes changent sans laisser de trace ne vaut rien
    /// devant un controle.
    /// </summary>
    public void Amend(
        string lastName,
        string firstName,
        DateOnly birthDate,
        string nationality,
        IdentityDocumentKind documentKind,
        string documentNumber,
        string? birthPlace,
        string? residence,
        string? comingFrom,
        DateOnly? departedOn,
        DateOnly today,
        DateTimeOffset now,
        string actor)
    {
        if (IsCancelled)
        {
            throw new InvalidOperationException("Cette fiche est annulee : elle ne se rectifie plus.");
        }

        if (birthDate >= today)
        {
            throw new ArgumentException("La date de naissance doit etre dans le passe.", nameof(birthDate));
        }

        if (departedOn is { } departure && departure < ArrivedOn)
        {
            throw new ArgumentException("Le depart ne peut pas preceder l'arrivee.", nameof(departedOn));
        }

        LastName = DomainText.Require(lastName, nameof(lastName), NameMaxLength);
        FirstName = DomainText.Require(firstName, nameof(firstName), NameMaxLength);
        BirthDate = birthDate;
        Nationality = DomainText.Require(nationality, nameof(nationality), 80);
        DocumentKind = DomainText.RequireDefined(documentKind, nameof(documentKind));
        DocumentNumber = DomainText.Require(documentNumber, nameof(documentNumber), DocumentNumberMaxLength);
        BirthPlace = DomainText.Optional(birthPlace, nameof(birthPlace), TextMaxLength);
        Residence = DomainText.Optional(residence, nameof(residence), TextMaxLength);
        ComingFrom = DomainText.Optional(comingFrom, nameof(comingFrom), TextMaxLength);
        DepartedOn = departedOn;

        AmendmentCount++;
        AmendedAt = now;
        AmendedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    /// <summary>
    /// Annule une fiche saisie a tort - la personne n'est finalement pas venue, ou la ligne fait
    /// doublon. Le motif est obligatoire : c'est la seule chose qui expliquera, devant un
    /// controle, pourquoi le registre porte une ligne barree.
    /// </summary>
    public void Cancel(string reason, DateTimeOffset now, string actor)
    {
        if (IsCancelled)
        {
            throw new InvalidOperationException("Cette fiche est deja annulee.");
        }

        IsCancelled = true;
        CancellationReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
        AmendedAt = now;
        AmendedBy = DomainText.Require(actor, nameof(actor), 160);
    }
}
