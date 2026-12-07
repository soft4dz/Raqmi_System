using RaqmiSystem.Application.Common;

namespace RaqmiSystem.Application.Security;

public interface IAuditQueryService
{
    Task<PagedResult<AuditLogSummary>> SearchAsync(
        DateTimeOffset? from,
        DateTimeOffset? to,
        Guid? userId,
        string? action,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the entries older than <paramref name="threshold"/> and records the purge itself
    /// (<c>audit.purged</c>: who, from where, threshold and count) in the same transaction - a
    /// purge must never erase a trail without leaving one.
    /// </summary>
    Task<int> PurgeOlderThanAsync(DateTimeOffset threshold, OperationContext context, CancellationToken cancellationToken);
}
