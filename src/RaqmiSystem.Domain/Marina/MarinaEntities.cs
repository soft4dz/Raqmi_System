using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Marina;

/// <summary>Cycle de vie d'un contrat d'amarrage.</summary>
public enum BerthAssignmentStatus
{
    Active = 1,
    Ended = 2,
    Cancelled = 3
}

/// <summary>
/// Un emplacement du port : l'unite physique qui se loue.
///
/// LES TROIS COTES SONT LA RAISON D'ETRE DE CETTE ENTITE. Un emplacement n'est pas une case
/// interchangeable : il a une longueur, une largeur et une profondeur d'eau. Y placer un bateau
/// trop long, trop large ou trop profond n'est pas une erreur de gestion, c'est un bateau qui
/// touche le fond ou qui empeche son voisin d'entrer. C'est l'equivalent marina de la survente
/// d'une chambre, et c'est pour cela que la verification vit dans le domaine
/// (<see cref="Accepts"/>) et non dans un ecran.
/// </summary>
public sealed class Berth : AuditableEntity
{
    public const int CodeMaxLength = 20;

    public const int LabelMaxLength = 120;

    private Berth()
    {
    }

    public Berth(
        string hotelUnitCode,
        string code,
        string label,
        decimal maxLengthMeters,
        decimal maxBeamMeters,
        decimal maxDraftMeters,
        decimal monthlyRate)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Code = DomainText.RequireCode(code, nameof(code), CodeMaxLength);
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        MaxLengthMeters = DomainText.RequirePositiveAmount(maxLengthMeters, nameof(maxLengthMeters), 200m);
        MaxBeamMeters = DomainText.RequirePositiveAmount(maxBeamMeters, nameof(maxBeamMeters), 60m);
        MaxDraftMeters = DomainText.RequirePositiveAmount(maxDraftMeters, nameof(maxDraftMeters), 30m);
        MonthlyRate = DomainText.RequirePositiveAmount(monthlyRate, nameof(monthlyRate), 100_000_000m);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public string Label { get; private set; } = string.Empty;

    /// <summary>Longueur hors tout admissible, en metres.</summary>
    public decimal MaxLengthMeters { get; private set; }

    /// <summary>Largeur (bau) admissible, en metres.</summary>
    public decimal MaxBeamMeters { get; private set; }

    /// <summary>Tirant d'eau admissible, en metres : la profondeur disponible sous le bateau.</summary>
    public decimal MaxDraftMeters { get; private set; }

    public decimal MonthlyRate { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// L'emplacement accepte-t-il ce bateau ? Les trois cotes doivent passer : un seul depassement
    /// suffit a refuser. Rend le motif exact du refus plutot qu'un booleen muet, parce que le
    /// capitainerie doit savoir LEQUEL des trois bloque.
    /// </summary>
    public string? Accepts(Vessel vessel)
    {
        if (vessel.LengthMeters > MaxLengthMeters)
        {
            return $"Le bateau mesure {vessel.LengthMeters:0.##} m de long ; l'emplacement {Code} en admet {MaxLengthMeters:0.##}.";
        }

        if (vessel.BeamMeters > MaxBeamMeters)
        {
            return $"Le bateau mesure {vessel.BeamMeters:0.##} m de large ; l'emplacement {Code} en admet {MaxBeamMeters:0.##}.";
        }

        if (vessel.DraftMeters > MaxDraftMeters)
        {
            return $"Le bateau tire {vessel.DraftMeters:0.##} m d'eau ; l'emplacement {Code} en admet {MaxDraftMeters:0.##}.";
        }

        return null;
    }

    public void Update(string label, decimal maxLengthMeters, decimal maxBeamMeters, decimal maxDraftMeters, decimal monthlyRate)
    {
        Label = DomainText.Require(label, nameof(label), LabelMaxLength);
        MaxLengthMeters = DomainText.RequirePositiveAmount(maxLengthMeters, nameof(maxLengthMeters), 200m);
        MaxBeamMeters = DomainText.RequirePositiveAmount(maxBeamMeters, nameof(maxBeamMeters), 60m);
        MaxDraftMeters = DomainText.RequirePositiveAmount(maxDraftMeters, nameof(maxDraftMeters), 30m);
        MonthlyRate = DomainText.RequirePositiveAmount(monthlyRate, nameof(monthlyRate), 100_000_000m);
    }

    public void Deactivate() => IsActive = false;

    public void Reactivate() => IsActive = true;
}

/// <summary>
/// Un bateau. Son immatriculation est son identite : elle est unique et ne change pas, la ou le
/// nom et le proprietaire peuvent changer sans que le bateau cesse d'etre le meme.
/// </summary>
public sealed class Vessel : AuditableEntity
{
    public const int RegistrationMaxLength = 40;

    public const int NameMaxLength = 120;

    private Vessel()
    {
    }

    public Vessel(
        string hotelUnitCode,
        string registration,
        string name,
        string ownerName,
        decimal lengthMeters,
        decimal beamMeters,
        decimal draftMeters,
        string? ownerPhone)
    {
        HotelUnitCode = DomainText.RequireCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Registration = DomainText.RequireCode(registration, nameof(registration), RegistrationMaxLength);
        Name = DomainText.Require(name, nameof(name), NameMaxLength);
        OwnerName = DomainText.Require(ownerName, nameof(ownerName), NameMaxLength);
        LengthMeters = DomainText.RequirePositiveAmount(lengthMeters, nameof(lengthMeters), 200m);
        BeamMeters = DomainText.RequirePositiveAmount(beamMeters, nameof(beamMeters), 60m);
        DraftMeters = DomainText.RequirePositiveAmount(draftMeters, nameof(draftMeters), 30m);
        OwnerPhone = DomainText.Optional(ownerPhone, nameof(ownerPhone), 40);
    }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public string Registration { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string OwnerName { get; private set; } = string.Empty;

    public string? OwnerPhone { get; private set; }

    public decimal LengthMeters { get; private set; }

    public decimal BeamMeters { get; private set; }

    public decimal DraftMeters { get; private set; }

    public void Update(string name, string ownerName, string? ownerPhone, decimal lengthMeters, decimal beamMeters, decimal draftMeters)
    {
        Name = DomainText.Require(name, nameof(name), NameMaxLength);
        OwnerName = DomainText.Require(ownerName, nameof(ownerName), NameMaxLength);
        OwnerPhone = DomainText.Optional(ownerPhone, nameof(ownerPhone), 40);
        LengthMeters = DomainText.RequirePositiveAmount(lengthMeters, nameof(lengthMeters), 200m);
        BeamMeters = DomainText.RequirePositiveAmount(beamMeters, nameof(beamMeters), 60m);
        DraftMeters = DomainText.RequirePositiveAmount(draftMeters, nameof(draftMeters), 30m);
    }
}

/// <summary>
/// Le contrat d'amarrage : un bateau occupe un emplacement sur une periode, a un tarif fige.
///
/// LE TARIF EST COPIE, PAS RELU. Il est fige a la signature depuis l'emplacement ; changer la
/// grille du port demain ne doit pas reecrire un contrat en cours, exactement comme une ligne de
/// facture ne relit pas le prix de l'article.
///
/// LE CHEVAUCHEMENT EST LE VRAI RISQUE. Deux contrats actifs sur le meme emplacement aux memes
/// dates, c'est deux bateaux a la meme place. <see cref="Overlaps"/> le decrit ici ; la garantie
/// contre deux saisies SIMULTANEES vit dans le service, qui lit et ecrit en transaction
/// Serializable. Un index unique ne peut pas exprimer le chevauchement general - il faudrait une
/// contrainte d'exclusion PostgreSQL sur un intervalle, hors de portee d'EF et de SQLite ; il
/// ferme seulement le cas de deux contrats demarrant le meme jour. Voir
/// <c>BerthAssignmentConfiguration</c>.
/// </summary>
public sealed class BerthAssignment : AuditableEntity
{
    public const int NotesMaxLength = 500;

    private BerthAssignment()
    {
    }

    public BerthAssignment(Berth berth, Vessel vessel, DateOnly fromDate, DateOnly toDate, string? notes)
    {
        if (berth.HotelUnitCode != vessel.HotelUnitCode)
        {
            throw new ArgumentException("Le bateau et l'emplacement n'appartiennent pas a la meme unite.", nameof(vessel));
        }

        if (!berth.IsActive)
        {
            throw new InvalidOperationException($"L'emplacement {berth.Code} est desactive.");
        }

        if (berth.Accepts(vessel) is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }

        if (toDate <= fromDate)
        {
            throw new ArgumentException("La date de fin doit etre posterieure a la date de debut.", nameof(toDate));
        }

        BerthId = berth.Id;
        VesselId = vessel.Id;
        HotelUnitCode = berth.HotelUnitCode;
        FromDate = fromDate;
        ToDate = toDate;
        MonthlyRate = berth.MonthlyRate;
        Notes = DomainText.Optional(notes, nameof(notes), NotesMaxLength);
    }

    public Guid BerthId { get; private set; }

    public Guid VesselId { get; private set; }

    public string HotelUnitCode { get; private set; } = string.Empty;

    public DateOnly FromDate { get; private set; }

    public DateOnly ToDate { get; private set; }

    /// <summary>Tarif mensuel fige a la signature.</summary>
    public decimal MonthlyRate { get; private set; }

    public string? Notes { get; private set; }

    public BerthAssignmentStatus Status { get; private set; } = BerthAssignmentStatus.Active;

    public DateOnly? EndedOn { get; private set; }

    public string? ClosureReason { get; private set; }

    /// <summary>Vrai quand deux contrats se recouvrent d'au moins un jour.</summary>
    public bool Overlaps(DateOnly fromDate, DateOnly toDate)
    {
        return FromDate < toDate && fromDate < ToDate;
    }

    /// <summary>
    /// Fin normale du contrat, a une date qui ne peut pas preceder son debut. Le depart anticipe
    /// est legitime - un plaisancier part avant terme - mais il est DATE, pour que la facturation
    /// au prorata ait une borne et que l'emplacement se libere a une date connue.
    /// </summary>
    public void End(DateOnly endedOn, string reason)
    {
        if (Status != BerthAssignmentStatus.Active)
        {
            throw new InvalidOperationException("Ce contrat n'est plus actif.");
        }

        if (endedOn < FromDate)
        {
            throw new ArgumentException("La date de fin ne peut pas preceder le debut du contrat.", nameof(endedOn));
        }

        Status = BerthAssignmentStatus.Ended;
        EndedOn = endedOn;
        ClosureReason = DomainText.Require(reason, nameof(reason), NotesMaxLength);
    }

    /// <summary>
    /// Annulation d'un contrat qui n'a jamais commence. Refusee des que la periode a debute : un
    /// bateau qui a occupe la place a consomme le service, il se termine, il ne s'efface pas.
    /// </summary>
    public void Cancel(DateOnly today, string reason)
    {
        if (Status != BerthAssignmentStatus.Active)
        {
            throw new InvalidOperationException("Ce contrat n'est plus actif.");
        }

        if (today >= FromDate)
        {
            throw new InvalidOperationException(
                "Ce contrat a deja commence : il se termine avec une date de depart, il ne s'annule pas.");
        }

        Status = BerthAssignmentStatus.Cancelled;
        ClosureReason = DomainText.Require(reason, nameof(reason), NotesMaxLength);
    }
}
