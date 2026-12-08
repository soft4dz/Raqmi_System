using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.DataProtection;

namespace RaqmiSystem.Application.DataProtection;

public sealed record ProcessingActivityResponse(
    Guid Id,
    string Code,
    string Name,
    string Purpose,
    ProcessingLegalBasis LegalBasis,
    string DataCategories,
    string? Recipients,
    int RetentionMonths,
    string Owner,
    string? HotelUnitCode,
    bool IsActive,
    bool RequiresConsent,
    int ActiveConsents,
    int WithdrawnConsents);

public sealed record ConsentRecordResponse(
    Guid Id,
    string ActivityCode,
    string ActivityName,
    string SubjectReference,
    string SubjectName,
    string Channel,
    DateOnly GivenOn,
    DateOnly? WithdrawnOn,
    string? WithdrawalNote,
    string? HotelUnitCode,
    bool IsActive);

public sealed record CreateProcessingActivityRequest(
    string Code,
    string Name,
    string Purpose,
    ProcessingLegalBasis LegalBasis,
    string DataCategories,
    int RetentionMonths,
    string Owner,
    string? Recipients = null,
    string? HotelUnitCode = null);

public sealed record CreateConsentRequest(
    string ActivityCode,
    string SubjectReference,
    string SubjectName,
    string Channel,
    DateOnly GivenOn,
    string? HotelUnitCode = null);

public sealed record WithdrawConsentRequest(DateOnly WithdrawnOn, string? Note = null);

/// <summary>
/// Protection des donnees : le registre des traitements et celui des consentements.
///
/// LE CHAMP QUI FAIT TOUT LE TRAVAIL EST LA DUREE DE CONSERVATION. Un registre qui ne dit pas
/// combien de temps la donnee est gardee ne sert a rien : c'est la question posee en controle, et
/// la seule qui oblige a decider quelque chose. Elle est donc obligatoire, bornee, et jamais
/// nulle.
///
/// LE CONSENTEMENT N'EST QU'UNE BASE PARMI QUATRE, et c'est important : une fiche de police est
/// traitee au titre d'une OBLIGATION LEGALE. Demander l'accord du client pour elle serait faux, et
/// le registre des consentements n'a de sens que pour les traitements qui reposent reellement sur
/// le consentement - le module le dit et refuse d'enregistrer un consentement ailleurs.
///
/// UN RETRAIT N'EFFACE RIEN, IL DATE. Supprimer la ligne rendrait l'etablissement incapable de
/// prouver qu'il avait le droit de traiter la donnee AVANT le retrait - exactement la periode sur
/// laquelle on lui demandera des comptes.
///
/// LIMITE DITE : ce module ne PURGE aucune donnee a l'echeance de sa duree de conservation, et
/// n'empeche techniquement aucun traitement apres un retrait. Il enregistre et il rend compte.
/// </summary>
public interface IDataProtectionService
{
    Task<ApplicationResult<IReadOnlyList<ProcessingActivityResponse>>> GetActivitiesAsync(bool includeInactive, CancellationToken ct);

    Task<ApplicationResult<ProcessingActivityResponse>> CreateActivityAsync(
        CreateProcessingActivityRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ProcessingActivityResponse>> DeactivateActivityAsync(
        Guid activityId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<ConsentRecordResponse>>> GetConsentsAsync(
        string? activityCode, bool onlyActive, CancellationToken ct);

    Task<ApplicationResult<ConsentRecordResponse>> RecordConsentAsync(
        CreateConsentRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ConsentRecordResponse>> WithdrawConsentAsync(
        Guid consentId, WithdrawConsentRequest request, OperationContext actor, CancellationToken ct);
}
