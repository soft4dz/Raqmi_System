using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Audit;
using RaqmiSystem.Domain.Messaging;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Audit;

public sealed class AuditQueryService(RaqmiDbContext dbContext, IAuditLogWriter auditLogWriter) : IAuditQueryService
{
    public async Task<PagedResult<AuditLogSummary>> SearchAsync(
        DateTimeOffset? from,
        DateTimeOffset? to,
        Guid? userId,
        string? action,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = ApplyFilters(dbContext.AuditLogs.AsNoTracking(), from, to, userId, action);

        var totalCount = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(auditLog => auditLog.OccurredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);

        var items = rows.Select(Map).ToArray();

        return new PagedResult<AuditLogSummary>(items, page, pageSize, totalCount);
    }

    public const string PurgeAction = "audit.purged";

    public async Task<int> PurgeOlderThanAsync(
        DateTimeOffset threshold, OperationContext context, CancellationToken cancellationToken)
    {
        // Meme conversion qu'ApplyFilters : Npgsql refuse un DateTimeOffset dont le decalage
        // n'est pas nul face a une colonne timestamptz.
        var utcThreshold = threshold.ToUniversalTime();

        // La suppression et sa trace sont une seule operation : si la trace ne peut pas etre
        // ecrite, rien n'est supprime.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var deletedCount = await dbContext.AuditLogs
            .Where(auditLog => auditLog.OccurredAt < utcThreshold)
            .ExecuteDeleteAsync(cancellationToken);

        // La messagerie interne se conserve aussi longtemps que le journal d'audit (decision 7
        // du cahier des charges de Mon espace) : une conversation dont le DERNIER message est
        // plus ancien que le seuil part avec le journal, en entier. Personne ne la lit pour
        // autant - la purge supprime sans rien projeter du texte.
        var conversationsDeleted = await PurgeConversationsAsync(utcThreshold, cancellationToken);

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                PurgeAction,
                "audit.audit_logs",
                null,
                context.IpAddress,
                JsonSerializer.Serialize(new
                {
                    Threshold = utcThreshold,
                    DeletedCount = deletedCount,
                    MessagingConversationsDeleted = conversationsDeleted
                })),
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return deletedCount;
    }

    /// <summary>
    /// Supprime les conversations dont le dernier message précède le seuil, enfants d'abord : la
    /// base les emporterait en cascade, mais la suppression explicite ne dépend pas de l'état des
    /// clés étrangères du fournisseur (SQLite des tests).
    /// </summary>
    private async Task<int> PurgeConversationsAsync(DateTimeOffset utcThreshold, CancellationToken cancellationToken)
    {
        var expired = dbContext.Set<Conversation>()
            .Where(conversation => conversation.LastMessageAt < utcThreshold)
            .Select(conversation => conversation.Id);

        var expiredMessages = dbContext.Set<ConversationMessage>()
            .Where(message => expired.Contains(message.ConversationId))
            .Select(message => message.Id);

        await dbContext.Set<ConversationMessageDocument>()
            .Where(link => expiredMessages.Contains(link.MessageId))
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.Set<ConversationMessage>()
            .Where(message => expired.Contains(message.ConversationId))
            .ExecuteDeleteAsync(cancellationToken);

        await dbContext.Set<ConversationParticipant>()
            .Where(participant => expired.Contains(participant.ConversationId))
            .ExecuteDeleteAsync(cancellationToken);

        return await dbContext.Set<Conversation>()
            .Where(conversation => conversation.LastMessageAt < utcThreshold)
            .ExecuteDeleteAsync(cancellationToken);
    }

    private static IQueryable<AuditLog> ApplyFilters(
        IQueryable<AuditLog> query,
        DateTimeOffset? from,
        DateTimeOffset? to,
        Guid? userId,
        string? action)
    {
        // Converted to UTC before reaching the query: Npgsql refuses a DateTimeOffset whose
        // offset is not zero against a 'timestamp with time zone' column. The instant is the
        // same, only its offset changes, so the filtered period is unchanged.
        if (from.HasValue)
        {
            var fromValue = from.Value.ToUniversalTime();
            query = query.Where(auditLog => auditLog.OccurredAt >= fromValue);
        }

        if (to.HasValue)
        {
            var toValue = to.Value.ToUniversalTime();
            query = query.Where(auditLog => auditLog.OccurredAt <= toValue);
        }

        if (userId.HasValue)
        {
            query = query.Where(auditLog => auditLog.UserId == userId.Value);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            var normalizedAction = action.Trim();
            query = query.Where(auditLog => auditLog.Action == normalizedAction);
        }

        return query;
    }

    private static AuditLogSummary Map(AuditLog auditLog)
    {
        return new AuditLogSummary(
            auditLog.Id,
            auditLog.UserId,
            auditLog.UserName,
            auditLog.Action,
            auditLog.EntityName,
            auditLog.EntityId,
            auditLog.IpAddress,
            auditLog.DetailsJson,
            auditLog.OccurredAt);
    }
}
