using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Alerts;

namespace RaqmiSystem.Application.Alerts;

/// <summary>
/// Une alerte d'echeance : DERIVEE, jamais stockee.
///
/// Elle est recalculee a chaque ouverture de la boite, ce qui lui donne une propriete qu'une ligne
/// en base n'aurait pas : elle DISPARAIT D'ELLE-MEME quand sa cause disparait. Un contrat denonce,
/// une anomalie cloturee, un client rappele cessent d'alerter sans que personne ait a effacer quoi
/// que ce soit - et c'est indispensable ici, parce qu'aucune tache de fond n'existe dans le produit
/// pour faire ce menage.
/// </summary>
/// <param name="Key">
/// Identifiant STABLE d'un calcul a l'autre : c'est lui qui permet de retrouver un ecartement.
/// Fabrique a partir de la source et de l'objet, JAMAIS du texte affiche - celui-ci change avec le
/// nombre de jours restants, et l'ecartement serait perdu des le lendemain.
/// </param>
/// <param name="TabIndex">L'onglet qui montre l'objet, pour que l'alerte mene quelque part.</param>
public sealed record Alert(
    string Key,
    AlertSourceKind SourceKind,
    AlertSeverity Severity,
    string Title,
    string Detail,
    Guid? SourceId,
    string? SourceReference,
    string? HotelUnitCode,
    DateOnly? DueOn,
    int? DaysRemaining,
    int TabIndex);

public sealed record NotificationResponse(
    Guid Id,
    string Recipient,
    string Title,
    string Body,
    AlertSeverity Severity,
    AlertSourceKind SourceKind,
    Guid? SourceId,
    string? SourceReference,
    string? HotelUnitCode,
    DateTimeOffset RaisedAt,
    string RaisedBy,
    DateTimeOffset? ReadAt);

/// <summary>
/// La boite : ce qui est calcule et ce qui est stocke, rendus SEPAREMENT.
///
/// Les fusionner en une seule liste ferait perdre la distinction qui compte : une notification
/// s'efface d'un clic parce qu'on l'a lue ; une alerte ne s'efface pas, elle s'ecarte - et elle
/// revient si la cause persiste apres le report.
/// </summary>
public sealed record AlertInboxResponse(
    IReadOnlyList<Alert> Alerts,
    IReadOnlyList<NotificationResponse> Notifications,
    int UrgentCount,
    int UnreadCount);

public sealed record AlertPreferenceResponse(AlertSourceKind SourceKind, bool IsEnabled, int LeadDays);

public sealed record UpdateAlertPreferenceRequest(bool IsEnabled, int LeadDays);

/// <summary>Ecarte une alerte, definitivement ou jusqu'a une date.</summary>
public sealed record DismissAlertRequest(string AlertKey, DateOnly? SnoozedUntil = null);

/// <summary>
/// Ce qu'un module demande quand il veut prevenir quelqu'un.
///
/// PAS DE CANAL, PAS DE DESTINATAIRE TECHNIQUE : juste un nom, celui qu'affiche deja l'ecran
/// d'origine. Le produit n'a ni SMTP, ni SMS, ni passerelle - la notification se depose dans la
/// boite du destinataire, et c'est la seule promesse que ce module peut tenir.
/// </summary>
public sealed record NotifyRequest(
    string Recipient,
    string Title,
    string Body,
    AlertSeverity Severity,
    AlertSourceKind SourceKind,
    Guid? SourceId = null,
    string? SourceReference = null,
    string? HotelUnitCode = null);

/// <summary>
/// Alertes et notifications (module 25.2).
///
/// DEUX NATURES, UNE BOITE. Les alertes d'echeance sont CALCULEES a la demande depuis les modules
/// qui portent les dates ; les notifications d'evenement sont STOCKEES parce qu'un fait passe ne se
/// recalcule pas.
///
/// AUCUN CANAL EXTERNE. Le produit n'envoie ni courriel, ni SMS : il n'y a pas une ligne de SMTP
/// dans tout le depot, et en ajouter une supposerait une configuration, des identifiants, une file
/// d'envoi et un service de fond - dont aucun n'existe. La boite dans l'application est ce que ce
/// module peut tenir, et c'est ecrit partout ou il est cite.
///
/// AUCUN ORDONNANCEUR. Rien ne « se declenche » a une heure : la boite calcule quand on l'ouvre.
/// C'est une limite, et c'est aussi ce qui rend les alertes toujours justes.
/// </summary>
public interface IAlertService
{
    /// <summary>La boite de l'appelant : ses alertes visibles et ses notifications.</summary>
    Task<ApplicationResult<AlertInboxResponse>> GetInboxAsync(
        bool includeDismissed, bool includeRead, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<AlertInboxResponse>> DismissAsync(
        DismissAlertRequest request, OperationContext actor, CancellationToken ct);

    /// <summary>Remet une alerte ecartee dans la boite.</summary>
    Task<ApplicationResult<AlertInboxResponse>> RestoreAsync(
        string alertKey, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<NotificationResponse>> MarkReadAsync(
        Guid notificationId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<int>> MarkAllReadAsync(OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<AlertPreferenceResponse>>> GetPreferencesAsync(CancellationToken ct);

    Task<ApplicationResult<AlertPreferenceResponse>> UpdatePreferenceAsync(
        AlertSourceKind sourceKind, UpdateAlertPreferenceRequest request, OperationContext actor, CancellationToken ct);
}

/// <summary>
/// Le port que les AUTRES modules appellent pour prevenir quelqu'un.
///
/// DELIBEREMENT HORS HTTP, comme <c>ILodgingService.PostModuleFolioChargeAsync</c> : deposer une
/// notification n'est pas un geste d'utilisateur, c'est une consequence d'un geste metier. L'exposer
/// en route ouvrirait un moyen d'ecrire dans la boite de n'importe qui, sans qu'aucun fait ne se
/// soit produit.
///
/// IL NE LEVE JAMAIS. Une notification qui echoue ne doit pas faire echouer l'affectation qu'elle
/// annonce : le metier passe d'abord, le signalement est un confort.
/// </summary>
public interface INotificationDispatcher
{
    Task NotifyAsync(NotifyRequest request, OperationContext actor, CancellationToken ct);
}

/// <summary>
/// Une source d'alertes : un module qui porte des dates et sait dire ce qui approche.
///
/// UNE IMPLEMENTATION PAR MODULE, enregistrees en lot - meme patron que les moteurs d'extraction de
/// la GED. Chacune connait SES dates et SA regle ; les rassembler dans une classe unique aurait
/// donne un fichier ou la regle des contrats et celle des reclamations se seraient melangees, alors
/// qu'elles n'ont rien a voir (l'une compte des jours, l'autre des heures).
///
/// CHAQUE SOURCE FILTRE SUR SON PROPRE PERIMETRE. Une alerte n'a pas a etre visible de quelqu'un qui
/// n'a pas acces a l'objet dont elle parle - c'est le service qui verifie la permission de lecture,
/// la source qui verifie l'unite.
/// </summary>
public interface IAlertSource
{
    AlertSourceKind Kind { get; }

    /// <summary>La permission de LECTURE du module d'origine. Sans elle, l'alerte n'est pas rendue.</summary>
    string ReadPermission { get; }

    /// <summary>Ce qui approche ou ce qui est en retard, au jour donne.</summary>
    Task<IReadOnlyList<Alert>> ScanAsync(DateOnly today, int leadDays, CancellationToken ct);
}
