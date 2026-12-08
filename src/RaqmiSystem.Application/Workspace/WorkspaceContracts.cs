using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Application.Workspace;

/// <summary>D'ou vient une tache qui m'est confiee.</summary>
public enum WorkspaceTaskKind
{
    /// <summary>Journal des anomalies (22.6) : une anomalie qui m'est affectee.</summary>
    Anomaly = 1,

    /// <summary>Reclamations clients (18) : une reclamation qui m'est affectee.</summary>
    Complaint = 2,

    /// <summary>Housekeeping (10.2) : une chambre a faire.</summary>
    Housekeeping = 3,

    /// <summary>Gestion documentaire (27) : une piece que je detiens et que je bloque.</summary>
    DocumentCheckedOut = 4
}

/// <summary>Une ligne de « mes taches ».</summary>
public sealed record WorkspaceTask(
    WorkspaceTaskKind Kind,
    Guid Id,
    string Reference,
    string Title,
    string Detail,
    DateOnly? DueOn,
    bool IsLate,
    string? HotelUnitCode,
    int TabIndex);

/// <summary>Une demande d'approbation : celles que j'ai ouvertes, celles qui m'attendent.</summary>
public sealed record WorkspaceRequest(
    Guid Id,
    string CircuitLabel,
    string SubjectReference,
    string Status,
    string? CurrentStepLabel,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    bool IsMine,
    bool AwaitsMyDecision);

/// <summary>Une piece que j'ai deposee.</summary>
public sealed record WorkspaceDocument(
    Guid Id,
    string Reference,
    string Title,
    string? FileName,
    DateTimeOffset DepositedAt,
    bool IsCheckedOutByMe);

/// <summary>Une de mes actions, telle que le journal l'a enregistree.</summary>
public sealed record WorkspaceActivity(
    string Action,
    string EntityName,
    string? EntityId,
    DateTimeOffset OccurredAt);

/// <summary>Qui je suis, pour le produit.</summary>
public sealed record WorkspaceProfile(
    string UserName,
    string DisplayName,
    string Email,
    bool MustChangePassword,
    IReadOnlyList<string> Roles,
    // « Tout le groupe », ou la liste des unites. Un exploitant qui ne comprend pas pourquoi il ne
    // voit pas une chambre a besoin de lire son perimetre quelque part.
    string UnitScope);

public sealed record MyWorkspaceResponse(
    WorkspaceProfile Profile,
    IReadOnlyList<WorkspaceTask> Tasks,
    IReadOnlyList<WorkspaceRequest> Requests,
    IReadOnlyList<WorkspaceDocument> Documents,
    IReadOnlyList<WorkspaceActivity> Activity,
    int LateTaskCount,
    int AwaitingMyDecisionCount);

/// <summary>
/// Mon espace (module 1.5) : ce qui m'attend, moi.
///
/// UN MODULE QUI N'A AUCUNE TABLE, ET C'EST LE POINT. Tout ce qu'il montre existe deja ailleurs -
/// anomalies, reclamations, housekeeping, approbations, pieces documentaires, journal d'audit. Il
/// ne cree rien, ne modifie rien : il REGROUPE par destinataire ce que six modules rangent par
/// objet. Aucune migration, aucune entite.
///
/// POURQUOI CA MERITE UN ECRAN. Un gouvernant ouvre housekeeping, un technicien ouvre les
/// anomalies, un chef de reception ouvre les reclamations - et personne n'a d'endroit ou lire « ce
/// qu'on attend de moi ». Le produit range par MODULE ; une journee de travail se lit par PERSONNE.
///
/// LE FILTRE DE DROIT EST CELUI DES ALERTES, et pour la meme raison : ce module agrege quatre
/// sources appartenant a quatre modules, derriere UNE route. Une source dont l'appelant n'a pas la
/// cle de lecture est retiree - lui montrer une tache qu'il ne peut pas ouvrir serait pire que de
/// ne rien montrer.
///
/// « MON ACTIVITE » NE DEMANDE PAS LA CLE D'AUDIT, et c'est delibere : lire SES PROPRES actions
/// n'est pas lire le journal d'audit. Exiger <c>audit.read</c> - que presque personne n'a - viderait
/// la section pour tout le monde, alors que chacun a le droit de savoir ce qu'il a fait.
/// </summary>
public interface IWorkspaceService
{
    Task<ApplicationResult<MyWorkspaceResponse>> GetAsync(OperationContext actor, CancellationToken ct);
}
