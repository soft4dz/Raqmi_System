using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Assets;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Assets;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Assets;

/// <summary>
/// Registre des immobilisations.
///
/// LE PLAN D'AMORTISSEMENT EST CALCULE PAR LE DOMAINE A CHAQUE APPEL. Ce service ne fait que lire
/// le bien et demander son plan : aucune annuite n'est stockee, aucune n'est recalculee ici.
///
/// LA VALEUR NETTE COMPTABLE RENDUE DANS LA LISTE EST CELLE DU JOUR. Elle change donc d'un jour a
/// l'autre sans qu'aucune ecriture n'ait eu lieu, et c'est voulu : c'est la definition meme de
/// l'amortissement lineaire prorata temporis.
/// </summary>
public sealed class FixedAssetService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IFixedAssetService
{
    private const string Entity = "fixed_asset";

    private IQueryable<FixedAsset> Assets() => currentScope.Scope.IsGlobal
        ? db.Set<FixedAsset>()
        : db.Set<FixedAsset>().Where(asset => currentScope.Scope.AllowedUnitCodes.Contains(asset.HotelUnitCode));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ApplicationResult<IReadOnlyList<FixedAssetResponse>>> GetAsync(
        bool includeDisposed,
        CancellationToken ct)
    {
        var query = Assets().AsNoTracking();

        if (!includeDisposed)
        {
            query = query.Where(asset => asset.Status == FixedAssetStatus.EnService);
        }

        var assets = await query
            .OrderBy(asset => asset.HotelUnitCode)
            .ThenBy(asset => asset.Code)
            .Take(1000)
            .ToListAsync(ct);

        var today = Today;

        return ApplicationResult<IReadOnlyList<FixedAssetResponse>>.Success(
            assets.Select(asset => Map(asset, today)).ToList());
    }

    public async Task<ApplicationResult<FixedAssetResponse>> CreateAsync(
        CreateFixedAssetRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<FixedAssetResponse>.NotFound("Unite inaccessible.");
        }

        FixedAsset asset;

        try
        {
            asset = new FixedAsset(
                unit,
                request.Code,
                request.Label,
                request.Category,
                request.AcquiredOn,
                request.CommissionedOn,
                request.AcquisitionValue,
                request.DurationYears,
                DepreciationMethod.Lineaire,
                request.Note);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<FixedAssetResponse>.Validation(exception.Message);
        }

        asset.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(asset);

        try
        {
            await SaveAsync(actor, "fixed_asset.created", asset.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<FixedAssetResponse>.Conflict(
                $"Le code {asset.Code} est deja utilise dans cette unite.");
        }

        return ApplicationResult<FixedAssetResponse>.Success(Map(asset, Today));
    }

    public async Task<ApplicationResult<FixedAssetResponse>> DisposeAsync(
        Guid assetId,
        DisposeFixedAssetRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var asset = await Assets().SingleOrDefaultAsync(current => current.Id == assetId, ct);

        if (asset is null)
        {
            return ApplicationResult<FixedAssetResponse>.NotFound("Immobilisation inaccessible.");
        }

        try
        {
            asset.Dispose(request.DisposedOn, request.Proceeds, request.Reason, request.Scrapped);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<FixedAssetResponse>.Validation(exception.Message);
        }

        asset.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, request.Scrapped ? "fixed_asset.scrapped" : "fixed_asset.sold", asset.Id, ct);

        return ApplicationResult<FixedAssetResponse>.Success(Map(asset, Today));
    }

    public async Task<ApplicationResult<IReadOnlyList<DepreciationInstalmentResponse>>> GetScheduleAsync(
        Guid assetId,
        CancellationToken ct)
    {
        var asset = await Assets().AsNoTracking().SingleOrDefaultAsync(current => current.Id == assetId, ct);

        if (asset is null)
        {
            return ApplicationResult<IReadOnlyList<DepreciationInstalmentResponse>>.NotFound(
                "Immobilisation inaccessible.");
        }

        var schedule = asset.Schedule()
            .Select(line => new DepreciationInstalmentResponse(
                line.Year, line.From, line.To, line.Amount, line.Cumulated, line.NetBookValue))
            .ToList();

        return ApplicationResult<IReadOnlyList<DepreciationInstalmentResponse>>.Success(schedule);
    }

    private async Task SaveAsync(OperationContext actor, string action, Guid id, CancellationToken ct)
    {
        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, id.ToString(), actor.IpAddress, null), ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    private static FixedAssetResponse Map(FixedAsset asset, DateOnly today) => new(
        asset.Id,
        asset.HotelUnitCode,
        asset.Code,
        asset.Label,
        asset.Category,
        asset.AcquiredOn,
        asset.CommissionedOn,
        asset.AcquisitionValue,
        asset.DurationYears,
        asset.Method,
        asset.Status,
        asset.EndsOn,
        asset.AnnualDepreciation,
        asset.CumulatedDepreciationOn(today),
        asset.NetBookValueOn(today),
        asset.DisposedOn,
        asset.DisposalProceeds,
        asset.DisposalReason,
        asset.Note);
}
