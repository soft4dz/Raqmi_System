using RaqmiSystem.Domain.Common;

namespace RaqmiSystem.Domain.Alerts;

/// <summary>
/// Un fait signalé à quelqu'un : « la réclamation REC-2026-0007 vous est affectée ».
///
/// STOCKEE, CONTRAIREMENT A UNE ALERTE D'ECHEANCE. Et la distinction est le coeur du module :
///
///   - une ALERTE decrit un ETAT (« ce préavis tombe dans 12 jours »). Elle se RECALCULE a chaque
///     ouverture de la boite, donc elle disparait d'elle-meme quand la cause disparait - un contrat
///     denonce cesse d'alerter sans que personne ait a effacer quoi que ce soit ;
///   - une NOTIFICATION decrit un FAIT PASSE (« on vous a affecte ceci »). Elle ne se recalcule pas :
///     le fait a eu lieu, et il reste vrai meme si l'affectation change ensuite.
///
/// Confondre les deux obligerait a inventer une invalidation - « effacer les alertes devenues
/// fausses » - qu'AUCUNE TACHE DE FOND ne pourrait executer : il n'y a pas un IHostedService dans
/// tout le produit.
///
/// LE DESTINATAIRE EST UN NOM, pas un identifiant d'utilisateur. C'est la convention de tout le
/// depot : les anomalies, les reclamations et les contrats nomment leur porteur par la chaine
/// d'acteur (<c>OperationContext.UserName</c>). Inventer ici une resolution vers un compte ferait
/// diverger la notification de ce que l'ecran d'origine affiche.
/// </summary>
public sealed class Notification : AuditableEntity
{
    public const int TitleMaxLength = 200;

    public const int BodyMaxLength = 2000;

    private Notification()
    {
    }

    public Notification(
        string recipient,
        string title,
        string body,
        AlertSeverity severity,
        AlertSourceKind sourceKind,
        Guid? sourceId,
        string? sourceReference,
        string? hotelUnitCode,
        DateTimeOffset now,
        string actor)
    {
        Recipient = DomainText.Require(recipient, nameof(recipient), 160);
        Title = DomainText.Require(title, nameof(title), TitleMaxLength);
        Body = DomainText.Require(body, nameof(body), BodyMaxLength);
        Severity = DomainText.RequireDefined(severity, nameof(severity));
        SourceKind = DomainText.RequireDefined(sourceKind, nameof(sourceKind));
        SourceId = sourceId;
        SourceReference = DomainText.OptionalCode(sourceReference, nameof(sourceReference), 40);
        HotelUnitCode = DomainText.OptionalCode(hotelUnitCode, nameof(hotelUnitCode), 32);
        RaisedAt = now;
        RaisedBy = DomainText.Require(actor, nameof(actor), 160);
    }

    public string Recipient { get; private set; } = string.Empty;

    public string Title { get; private set; } = string.Empty;

    public string Body { get; private set; } = string.Empty;

    public AlertSeverity Severity { get; private set; }

    public AlertSourceKind SourceKind { get; private set; }

    public Guid? SourceId { get; private set; }

    public string? SourceReference { get; private set; }

    /// <summary>Unite concernee, ou nul quand le fait porte sur le groupe.</summary>
    public string? HotelUnitCode { get; private set; }

    public DateTimeOffset RaisedAt { get; private set; }

    /// <summary>Qui a provoque le fait. « Système » quand c'est le produit lui-meme.</summary>
    public string RaisedBy { get; private set; } = string.Empty;

    public DateTimeOffset? ReadAt { get; private set; }

    public bool IsRead => ReadAt is not null;

    /// <summary>
    /// Marque la notification lue. IDEMPOTENT : ouvrir deux fois sa boite ne doit pas produire
    /// deux dates de lecture differentes, et la seconde ecraserait la premiere - donc la vraie.
    /// </summary>
    public void MarkRead(DateTimeOffset now)
    {
        ReadAt ??= now;
    }
}

/// <summary>
/// « Cette alerte, je l'ai vue : ne me la remets pas. »
///
/// POURQUOI CETTE TABLE EXISTE. Une alerte d'echeance est RECALCULEE a chaque ouverture : elle n'a
/// pas de ligne ou poser un etat « lue ». Sans ce registre d'ecartements, un responsable verrait
/// indefiniment la meme alerte sur un contrat dont il a deja decide de ne rien faire - et une boite
/// dont on ne peut rien retirer est une boite que personne ne regarde.
///
/// LA CLE D'ALERTE DOIT ETRE STABLE d'un calcul a l'autre, sinon l'ecartement ne retrouverait
/// jamais son alerte. C'est le service qui la fabrique, a partir de la source et de l'objet - pas
/// du texte affiche, qui change avec le nombre de jours restants.
/// </summary>
public sealed class AlertDismissal : AuditableEntity
{
    public const int KeyMaxLength = 120;

    private AlertDismissal()
    {
    }

    public AlertDismissal(string userName, string alertKey, DateOnly? snoozedUntil, DateTimeOffset now)
    {
        UserName = DomainText.Require(userName, nameof(userName), 160);
        AlertKey = DomainText.Require(alertKey, nameof(alertKey), KeyMaxLength);
        SnoozedUntil = snoozedUntil;
        DismissedAt = now;
    }

    public string UserName { get; private set; } = string.Empty;

    public string AlertKey { get; private set; } = string.Empty;

    public DateTimeOffset DismissedAt { get; private set; }

    /// <summary>
    /// Nul = ecartee pour de bon. Une date = « rappelle-moi a partir de ce jour ».
    ///
    /// LE REPORT EXISTE PARCE QUE L'ECARTEMENT DEFINITIF EST DANGEREUX : sur une echeance legale,
    /// ecarter pour toujours revient a s'aveugler soi-meme. Le report rend le geste reversible dans
    /// le temps, ce qui est ce qu'un exploitant veut faire neuf fois sur dix.
    /// </summary>
    public DateOnly? SnoozedUntil { get; private set; }

    /// <summary>L'alerte doit-elle rester cachee ce jour-la ?</summary>
    public bool HidesOn(DateOnly today) => SnoozedUntil is null || today < SnoozedUntil.Value;

    /// <summary>Repousse - ou rend definitif - un ecartement deja pose.</summary>
    public void Renew(DateOnly? snoozedUntil, DateTimeOffset now)
    {
        SnoozedUntil = snoozedUntil;
        DismissedAt = now;
    }
}

/// <summary>
/// Le reglage d'une nature de source : prevenir ou non, et combien de jours a l'avance.
///
/// UN REGLAGE PAR NATURE, ET PAS UN SEUL POUR TOUT. Un preavis de denonciation se prepare des
/// semaines a l'avance - il faut rediger, faire signer, envoyer en recommande - alors qu'une
/// anomalie en retard se traite le jour meme. Un delai unique serait faux pour les deux.
///
/// LE REGLAGE EST DE PORTEE GROUPE. Le rendre par unite multiplierait les ecrans de parametrage
/// pour un gain nul : le delai qu'il faut pour denoncer un contrat ne depend pas de l'hotel.
/// </summary>
public sealed class AlertPreference : AuditableEntity
{
    /// <summary>Plafond : au-dela, l'alerte arrive si tot qu'elle devient du bruit permanent.</summary>
    public const int MaxLeadDays = 365;

    private AlertPreference()
    {
    }

    public AlertPreference(AlertSourceKind sourceKind, bool isEnabled, int leadDays, DateTimeOffset now, string actor)
    {
        SourceKind = DomainText.RequireDefined(sourceKind, nameof(sourceKind));
        IsEnabled = isEnabled;
        LeadDays = Bound(leadDays);
        MarkCreated(DomainText.Require(actor, nameof(actor), 160), now);
    }

    public AlertSourceKind SourceKind { get; private set; }

    public bool IsEnabled { get; private set; }

    /// <summary>Nombre de jours de prevenance avant l'echeance.</summary>
    public int LeadDays { get; private set; }

    public void Update(bool isEnabled, int leadDays, DateTimeOffset now, string actor)
    {
        IsEnabled = isEnabled;
        LeadDays = Bound(leadDays);
        MarkUpdated(DomainText.Require(actor, nameof(actor), 160), now);
    }

    private static int Bound(int leadDays) => leadDays switch
    {
        < 0 => throw new ArgumentOutOfRangeException(
            nameof(leadDays), "Un délai de prévenance ne se compte pas en jours négatifs."),
        > MaxLeadDays => throw new ArgumentOutOfRangeException(
            nameof(leadDays), $"Au-delà de {MaxLeadDays} jours, l'alerte serait permanente."),
        _ => leadDays
    };

    /// <summary>
    /// Les delais par defaut, appliques tant que personne n'a regle.
    ///
    /// CHACUN EST JUSTIFIE PAR LE GESTE QU'IL FAUT PREPARER, pas par une symetrie d'affichage :
    /// denoncer un contrat demande des semaines, rappeler un client demande une heure.
    /// </summary>
    public static int DefaultLeadDays(AlertSourceKind kind) => kind switch
    {
        // Rediger, faire signer, envoyer en recommande : un mois n'est pas de trop.
        AlertSourceKind.SupplierContract => 30,

        // Une mise en conformite demande souvent un achat ou un travaux.
        AlertSourceKind.RegulatoryDeadline => 21,

        // Le temps de relancer les destinataires qui n'ont pas accuse reception.
        AlertSourceKind.Instruction => 7,

        // Une anomalie se traite dans la semaine de son echeance.
        AlertSourceKind.Anomaly => 3,

        // Une relance commerciale se prepare la veille, pas trois semaines avant.
        AlertSourceKind.Opportunity => 2,

        // La conservation se compte en annees : prevenir un trimestre avant laisse le temps de
        // decider si on garde ou si on detruit - decision qui, elle, reste manuelle.
        AlertSourceKind.Document => 90,

        // Un client sans reponse ne se compte pas en jours : la source travaille en HEURES.
        AlertSourceKind.Complaint => 1,

        _ => 7
    };
}
