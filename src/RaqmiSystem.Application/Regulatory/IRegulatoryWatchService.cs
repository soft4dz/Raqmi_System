using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Regulatory;

namespace RaqmiSystem.Application.Regulatory;

public sealed record RegulatoryTextResponse(
    Guid Id,
    string Reference,
    string Title,
    string Source,
    DateOnly PublishedOn,
    string? Summary,
    string? Url,
    RegulatoryImpact Impact,
    string? ImpactNote,
    DateTimeOffset? AssessedAt,
    string? AssessedBy,
    bool IsArchived,
    int OpenDeadlines,
    int LateDeadlines);

public sealed record ComplianceDeadlineResponse(
    Guid Id,
    Guid RegulatoryTextId,
    string TextReference,
    string? HotelUnitCode,
    string Label,
    DateOnly DueOn,
    string Owner,
    ComplianceDeadlineStatus Status,
    DateOnly? SettledOn,
    string? SettlementNote,
    bool IsLate);

public sealed record CreateRegulatoryTextRequest(
    string Reference,
    string Title,
    string Source,
    DateOnly PublishedOn,
    string? Summary = null,
    string? Url = null);

public sealed record AssessRegulatoryTextRequest(RegulatoryImpact Impact, string Note);

public sealed record CreateComplianceDeadlineRequest(
    Guid RegulatoryTextId,
    string Label,
    DateOnly DueOn,
    string Owner,
    string? HotelUnitCode = null);

public sealed record SettleComplianceDeadlineRequest(bool Waived, DateOnly SettledOn, string Note);

/// <summary>
/// Veille juridique et reglementaire : le REGISTRE des textes suivis et des echeances qu'ils
/// creent.
///
/// CE MODULE NE VA CHERCHER AUCUN TEXTE. Il n'y a ni abonnement au Journal officiel, ni collecte
/// automatique : quelqu'un enregistre, quelqu'un qualifie, quelqu'un porte l'echeance. C'est dit
/// a l'ecran, parce qu'un exploitant qui croirait la veille automatique serait moins bien couvert
/// avec le logiciel que sans.
///
/// Deux regles portent le module : un texte se qualifie AVEC UN MOTIF - y compris pour dire qu'il
/// ne s'applique pas, la seule trace qui vaudra dans deux ans - et une echeance a TOUJOURS un
/// porteur nomme.
/// </summary>
public interface IRegulatoryWatchService
{
    Task<ApplicationResult<IReadOnlyList<RegulatoryTextResponse>>> GetTextsAsync(bool includeArchived, CancellationToken ct);

    Task<ApplicationResult<RegulatoryTextResponse>> CreateTextAsync(
        CreateRegulatoryTextRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<RegulatoryTextResponse>> AssessTextAsync(
        Guid textId, AssessRegulatoryTextRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<RegulatoryTextResponse>> ArchiveTextAsync(Guid textId, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<IReadOnlyList<ComplianceDeadlineResponse>>> GetDeadlinesAsync(bool onlyOpen, CancellationToken ct);

    Task<ApplicationResult<ComplianceDeadlineResponse>> CreateDeadlineAsync(
        CreateComplianceDeadlineRequest request, OperationContext actor, CancellationToken ct);

    Task<ApplicationResult<ComplianceDeadlineResponse>> SettleDeadlineAsync(
        Guid deadlineId, SettleComplianceDeadlineRequest request, OperationContext actor, CancellationToken ct);
}
