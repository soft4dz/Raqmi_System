using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Purchasing;

/// <summary>
/// Contrats fournisseurs.
///
/// PERIMETRE D'UNITE, MEME REGLE QUE POUR LES ECHEANCES DE VEILLE. Un contrat porte une unite
/// FACULTATIVE : la maintenance des ascenseurs se negocie souvent pour le groupe entier. Un
/// responsable restreint voit donc les contrats de ses unites ET ceux du groupe, jamais ceux
/// d'une autre unite.
///
/// LE FOURNISSEUR EST LU, JAMAIS ECRIT : ce service ne touche pas au referentiel du module 12.
/// </summary>
public sealed class SupplierContractService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : ISupplierContractService
{
    private const string Entity = "supplier_contract";

    private IQueryable<SupplierContract> Contracts() => currentScope.Scope.IsGlobal
        ? db.Set<SupplierContract>()
        : db.Set<SupplierContract>().Where(contract =>
            contract.HotelUnitCode == null || currentScope.Scope.AllowedUnitCodes.Contains(contract.HotelUnitCode));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ApplicationResult<IReadOnlyList<SupplierContractResponse>>> GetAsync(
        bool includeClosed,
        CancellationToken ct)
    {
        var query = Contracts().AsNoTracking();

        if (!includeClosed)
        {
            query = query.Where(contract =>
                contract.Status == SupplierContractStatus.Brouillon
                || contract.Status == SupplierContractStatus.EnCours);
        }

        var rows = await query
            .Join(
                db.Set<Supplier>().AsNoTracking(),
                contract => contract.SupplierId,
                supplier => supplier.Id,
                (contract, supplier) => new { Contract = contract, Supplier = supplier })
            // Le terme le plus proche d'abord : c'est celui dont le preavis court.
            .OrderBy(row => row.Contract.EndDate)
            .ThenBy(row => row.Contract.Reference)
            .Take(500)
            .ToListAsync(ct);

        var today = Today;

        return ApplicationResult<IReadOnlyList<SupplierContractResponse>>.Success(
            rows.Select(row => Map(row.Contract, row.Supplier.Name, today)).ToList());
    }

    public async Task<ApplicationResult<SupplierContractResponse>> CreateAsync(
        CreateSupplierContractRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var supplier = await db.Set<Supplier>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == request.SupplierId, ct);

        if (supplier is null)
        {
            return ApplicationResult<SupplierContractResponse>.NotFound("Fournisseur introuvable.");
        }

        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<SupplierContractResponse>.NotFound("Unite inaccessible.");
        }

        SupplierContract contract;

        try
        {
            contract = new SupplierContract(
                request.SupplierId,
                unit,
                request.Reference,
                request.Subject,
                request.StartDate,
                request.EndDate,
                request.Renewal,
                request.NoticeDays,
                request.AnnualAmount,
                request.Note);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<SupplierContractResponse>.Validation(exception.Message);
        }

        contract.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(contract);

        try
        {
            await SaveAsync(actor, "supplier_contract.created", contract.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierContractResponse>.Conflict(
                $"La reference {contract.Reference} est deja utilisee.");
        }

        return ApplicationResult<SupplierContractResponse>.Success(Map(contract, supplier.Name, Today));
    }

    public Task<ApplicationResult<SupplierContractResponse>> ActivateAsync(
        Guid contractId,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(contractId, contract => contract.Activate(), actor, "supplier_contract.activated", ct);

    public Task<ApplicationResult<SupplierContractResponse>> EndAsync(
        Guid contractId,
        CloseSupplierContractRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            contractId,
            contract => contract.End(request.Date, request.Reason),
            actor,
            "supplier_contract.ended",
            ct);

    public Task<ApplicationResult<SupplierContractResponse>> TerminateAsync(
        Guid contractId,
        CloseSupplierContractRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateAsync(
            contractId,
            contract => contract.Terminate(request.Date, request.Reason),
            actor,
            "supplier_contract.terminated",
            ct);

    private async Task<ApplicationResult<SupplierContractResponse>> MutateAsync(
        Guid contractId,
        Action<SupplierContract> change,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var contract = await Contracts().SingleOrDefaultAsync(current => current.Id == contractId, ct);

        if (contract is null)
        {
            return ApplicationResult<SupplierContractResponse>.NotFound("Contrat inaccessible.");
        }

        try
        {
            change(contract);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierContractResponse>.Validation(exception.Message);
        }

        contract.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await SaveAsync(actor, action, contract.Id, ct);

        var supplier = await db.Set<Supplier>()
            .AsNoTracking()
            .SingleAsync(current => current.Id == contract.SupplierId, ct);

        return ApplicationResult<SupplierContractResponse>.Success(Map(contract, supplier.Name, Today));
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

    private static SupplierContractResponse Map(SupplierContract contract, string supplierName, DateOnly today) => new(
        contract.Id,
        contract.SupplierId,
        supplierName,
        contract.HotelUnitCode,
        contract.Reference,
        contract.Subject,
        contract.StartDate,
        contract.EndDate,
        contract.Renewal,
        contract.NoticeDays,
        contract.NoticeDeadline,
        contract.DaysToNotice(today),
        contract.IsNoticeDue(today),
        contract.AnnualAmount,
        contract.Status,
        contract.TerminatedOn,
        contract.ClosureReason,
        contract.Note);
}
