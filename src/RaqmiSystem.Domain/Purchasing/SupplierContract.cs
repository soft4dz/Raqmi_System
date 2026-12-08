using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Purchasing;

/// <summary>Ce qui se passe a l'echeance du contrat.</summary>
public enum ContractRenewal
{
    /// <summary>Le contrat s'arrete a son terme, sans rien faire.</summary>
    Aucune = 1,

    /// <summary>Il se reconduit tout seul si personne ne le denonce avant le preavis.</summary>
    Tacite = 2,

    /// <summary>Il ne se reconduit que par un accord ecrit des deux parties.</summary>
    Expresse = 3
}

/// <summary>Cycle de vie d'un contrat fournisseur.</summary>
public enum SupplierContractStatus
{
    Brouillon = 1,
    EnCours = 2,
    Termine = 3,
    Resilie = 4
}

/// <summary>
/// Un contrat passe avec un fournisseur : blanchisserie, maintenance ascenseurs, denrees,
/// securite, telecoms.
///
/// LA RECONDUCTION TACITE EST LA RAISON D'ETRE DU MODULE. Un contrat qui se reconduit tout seul
/// coute une annee de plus a chaque fois que personne n'a pense a le denoncer dans le delai de
/// preavis - c'est la fuite d'argent la plus banale et la plus silencieuse d'un etablissement.
/// <see cref="NoticeDeadline"/> donne la date apres laquelle il est trop tard, et
/// <see cref="IsNoticeDue"/> dit qu'on y est. Les deux sont CALCULES : une colonne « a denoncer »
/// serait fausse le lendemain de son ecriture.
///
/// LE FOURNISSEUR EST LU, JAMAIS ECRIT. Ce module s'appuie sur le referentiel du module 12
/// (Achats) et n'y touche pas : il ne cree pas de fournisseur, n'en modifie aucun, et n'emet
/// aucun bon de commande.
///
/// CE QU'IL NE FAIT PAS : ni facturation, ni rapprochement des factures recues au contrat, ni
/// suivi des engagements consommes. Le montant annuel est indicatif et sert a trier, pas a
/// comptabiliser.
/// </summary>
public sealed class SupplierContract : AuditableEntity
{
    public const int ReferenceMaxLength = 40;

    public const int SubjectMaxLength = 300;

    public const int NoteMaxLength = 1000;

    /// <summary>Preavis maximal admis, en jours. Un an de preavis n'est plus un preavis.</summary>
    public const int MaximumNoticeDays = 365;

    private SupplierContract()
    {
    }

    public SupplierContract(
        Guid supplierId,
        string? hotelUnitCode,
        string reference,
        string subject,
        DateOnly startDate,
        DateOnly endDate,
        ContractRenewal renewal,
        int noticeDays,
        decimal? annualAmount,
        string? note)
    {
        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Le fournisseur est requis.", nameof(supplierId));
        }

        if (endDate <= startDate)
        {
            throw new ArgumentException("La fin du contrat doit suivre son debut.", nameof(endDate));
        }

        if (noticeDays < 0 || noticeDays > MaximumNoticeDays)
        {
            throw new ArgumentException(
                $"Le preavis doit etre compris entre 0 et {MaximumNoticeDays} jours.", nameof(noticeDays));
        }

        // Un preavis plus long que le contrat lui-meme serait deja expire a la signature : la
        // saisie est fautive, et l'accepter afficherait une alerte le jour meme.
        if (noticeDays > 0 && startDate.AddDays(noticeDays) > endDate)
        {
            throw new ArgumentException(
                "Le preavis est plus long que le contrat : il serait deja echu a la signature.", nameof(noticeDays));
        }

        if (annualAmount is not null)
        {
            DomainText.RequirePositiveAmount(annualAmount.Value, nameof(annualAmount), 1_000_000_000m);
        }

        SupplierId = supplierId;
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        Reference = DomainText.RequireCode(reference, nameof(reference), ReferenceMaxLength);
        Subject = DomainText.Require(subject, nameof(subject), SubjectMaxLength);
        StartDate = startDate;
        EndDate = endDate;
        Renewal = DomainText.RequireDefined(renewal, nameof(renewal));
        NoticeDays = noticeDays;
        AnnualAmount = annualAmount;
        Note = DomainText.Optional(note, nameof(note), NoteMaxLength);
    }

    public Guid SupplierId { get; private set; }

    /// <summary>Unite concernee, ou nul quand le contrat couvre le groupe entier.</summary>
    public string? HotelUnitCode { get; private set; }

    public string Reference { get; private set; } = string.Empty;

    /// <summary>Objet du contrat, en clair : « blanchisserie du linge de chambre ».</summary>
    public string Subject { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public ContractRenewal Renewal { get; private set; }

    /// <summary>Delai de denonciation avant le terme, en jours.</summary>
    public int NoticeDays { get; private set; }

    public decimal? AnnualAmount { get; private set; }

    public string? Note { get; private set; }

    public SupplierContractStatus Status { get; private set; } = SupplierContractStatus.Brouillon;

    public DateOnly? TerminatedOn { get; private set; }

    public string? ClosureReason { get; private set; }

    /// <summary>
    /// Dernier jour utile pour denoncer le contrat. Nul hors reconduction tacite : sans
    /// reconduction, laisser courir le terme suffit, il n'y a rien a denoncer.
    /// </summary>
    public DateOnly? NoticeDeadline =>
        Renewal == ContractRenewal.Tacite ? EndDate.AddDays(-NoticeDays) : null;

    /// <summary>
    /// Le preavis court-il aujourd'hui ? Vrai entre la date limite de denonciation et le terme,
    /// sur un contrat en cours et a reconduction tacite. C'est le seul signal du module.
    /// </summary>
    public bool IsNoticeDue(DateOnly today) =>
        Status == SupplierContractStatus.EnCours
        && NoticeDeadline is { } deadline
        && today >= deadline
        && today <= EndDate;

    /// <summary>Jours restants avant la date limite de denonciation, negatif une fois passee.</summary>
    public int? DaysToNotice(DateOnly today) =>
        NoticeDeadline is { } deadline && Status == SupplierContractStatus.EnCours
            ? deadline.DayNumber - today.DayNumber
            : null;

    /// <summary>Met le contrat en vigueur. Un brouillon n'alerte sur aucun preavis.</summary>
    public void Activate()
    {
        if (Status != SupplierContractStatus.Brouillon)
        {
            throw new InvalidOperationException("Seul un brouillon s'active.");
        }

        Status = SupplierContractStatus.EnCours;
    }

    /// <summary>
    /// Le contrat est alle a son terme. Distinct de la resiliation : un contrat arrive a echeance
    /// n'est pas un contrat rompu, et un fournisseur ne se juge pas pareil dans les deux cas.
    /// </summary>
    public void End(DateOnly endedOn, string reason)
    {
        if (Status != SupplierContractStatus.EnCours)
        {
            throw new InvalidOperationException("Ce contrat n'est pas en cours.");
        }

        Status = SupplierContractStatus.Termine;
        TerminatedOn = endedOn;
        ClosureReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
    }

    /// <summary>
    /// Rupture avant le terme. Le motif est obligatoire : c'est ce qu'on relira avant de
    /// retravailler un jour avec ce fournisseur.
    /// </summary>
    public void Terminate(DateOnly terminatedOn, string reason)
    {
        if (Status is not (SupplierContractStatus.EnCours or SupplierContractStatus.Brouillon))
        {
            throw new InvalidOperationException("Ce contrat est deja clos.");
        }

        if (terminatedOn < StartDate)
        {
            throw new ArgumentException(
                "La resiliation ne peut pas preceder le debut du contrat.", nameof(terminatedOn));
        }

        Status = SupplierContractStatus.Resilie;
        TerminatedOn = terminatedOn;
        ClosureReason = DomainText.Require(reason, nameof(reason), NoteMaxLength);
    }
}
