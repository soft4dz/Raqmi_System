using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;
using System.Text.Json;

namespace RaqmiSystem.Infrastructure.Purchasing;

/// <summary>
/// Serveur du module 12.5. Voir <see cref="ITenderService"/> pour le secret des plis ; il est tenu
/// dans <see cref="Project"/>, seul endroit où un montant de pli peut sortir — et il ne le fait que
/// si <see cref="Tender.BidsAreReadable"/> le permet.
/// </summary>
public sealed class TenderService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter) : ITenderService
{
    private const string AuditEntityName = "purchasing.tenders";

    private const string ReferenceTakenRefused =
        "Une consultation porte déjà cette référence. La référence est ce qui la désigne dans les "
        + "échanges avec les fournisseurs : choisissez-en une autre.";

    public async Task<IReadOnlyCollection<TenderResponse>> ListAsync(
        string? hotelUnitCode,
        TenderStatus? status,
        bool includeClosed,
        CancellationToken cancellationToken)
    {
        var query = dbContext.Tenders
            .AsNoTracking()
            .Include(tender => tender.Lots)
            .Include(tender => tender.Bids)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(hotelUnitCode))
        {
            var code = hotelUnitCode.Trim().ToUpperInvariant();
            query = query.Where(tender => tender.HotelUnitCode == code);
        }

        if (status is { } wanted)
        {
            query = query.Where(tender => tender.Status == wanted);
        }
        else if (!includeClosed)
        {
            query = query.Where(tender =>
                tender.Status != TenderStatus.Attribue && tender.Status != TenderStatus.Annule);
        }

        var rows = await query
            .OrderByDescending(tender => tender.SubmissionDeadline)
            .ThenBy(tender => tender.Reference)
            .ToArrayAsync(cancellationToken);

        return rows.Select(Summarise).ToArray();
    }

    public async Task<ApplicationResult<TenderDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var tender = await LoadAsync(id, tracked: false, cancellationToken);

        return tender is null
            ? ApplicationResult<TenderDetailResponse>.NotFound("Consultation introuvable.")
            : ApplicationResult<TenderDetailResponse>.Success(Project(tender));
    }

    public async Task<ApplicationResult<TenderDetailResponse>> CreateAsync(
        CreateTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var reference = (request.Reference ?? string.Empty).Trim().ToUpperInvariant();

        if (await dbContext.Tenders.AnyAsync(tender => tender.Reference == reference, cancellationToken))
        {
            return ApplicationResult<TenderDetailResponse>.Conflict(ReferenceTakenRefused);
        }

        return await MutateAsync(
            () =>
            {
                var tender = new Tender(
                    request.Reference ?? string.Empty,
                    request.Title ?? string.Empty,
                    request.Description,
                    request.HotelUnitCode,
                    request.SubmissionDeadline,
                    DateTimeOffset.UtcNow,
                    context.UserName);

                dbContext.Tenders.Add(tender);

                return tender;
            },
            context,
            "tender.created",
            tender => new { tender.Reference, tender.Title, tender.SubmissionDeadline },
            cancellationToken);
    }

    public Task<ApplicationResult<TenderDetailResponse>> AmendAsync(
        Guid id,
        AmendTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.Amend(request.Title, request.Description, request.SubmissionDeadline, DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.amended",
            tender => new { tender.Reference, tender.Title, tender.SubmissionDeadline },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> AddLotAsync(
        Guid id,
        AddTenderLotRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.AddLot(request.LotNumber, request.Label, request.Quantity, request.Unit, request.EstimatedAmount),
            context,
            "tender.lot.added",
            tender => new { tender.Reference, request.LotNumber, request.Label },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> RemoveLotAsync(
        Guid id,
        Guid lotId,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.RemoveLot(lotId),
            context,
            "tender.lot.removed",
            tender => new { tender.Reference, LotId = lotId },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> PublishAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.Publish(DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.published",
            tender => new { tender.Reference, tender.SubmissionDeadline, Lots = tender.Lots.Count },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> SubmitBidAsync(
        Guid id,
        SubmitTenderBidRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender =>
            {
                var bid = tender.SubmitBid(
                    request.SupplierCode,
                    request.SubmittedOn,
                    request.Note,
                    DateTimeOffset.UtcNow,
                    context.UserName);

                foreach (var quote in request.Quotes ?? [])
                {
                    if (tender.Lots.All(lot => lot.Id != quote.TenderLotId))
                    {
                        throw new InvalidOperationException(
                            "Ce pli chiffre un lot qui n'appartient pas à cette consultation.");
                    }

                    bid.Quote(quote.TenderLotId, quote.Amount, quote.DeliveryDays);
                }
            },
            context,
            // L'AUDIT NE PORTE AUCUN MONTANT. Une trace d'audit se lit, et la lire avant
            // l'ouverture reviendrait exactement à ouvrir le pli en avance. On y met qui a déposé,
            // quand, et sur combien de lots - jamais combien.
            "tender.bid.submitted",
            tender => new
            {
                tender.Reference,
                request.SupplierCode,
                request.SubmittedOn,
                QuotedLots = request.Quotes?.Count ?? 0
            },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> WithdrawBidAsync(
        Guid id,
        Guid bidId,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.WithdrawBid(bidId, DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.bid.withdrawn",
            tender => new { tender.Reference, BidId = bidId },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> OpenAsync(
        Guid id,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.Open(DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.opened",
            tender => new { tender.Reference, Bids = tender.Bids.Count, Lots = tender.Lots.Count },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> AwardLotAsync(
        Guid id,
        Guid lotId,
        AwardTenderLotRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.AwardLot(lotId, request.SupplierCode, request.Reason, DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.lot.awarded",
            tender =>
            {
                var lot = tender.Lots.First(candidate => candidate.Id == lotId);

                return new
                {
                    tender.Reference,
                    lot.LotNumber,
                    lot.AwardedSupplierCode,
                    lot.AwardedAmount,
                    lot.AwardedToLowest,
                    lot.Reason
                };
            },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> DeclareLotUnsuccessfulAsync(
        Guid id,
        Guid lotId,
        DeclareLotUnsuccessfulRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.DeclareLotUnsuccessful(lotId, request.Reason, DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.lot.unsuccessful",
            tender =>
            {
                var lot = tender.Lots.First(candidate => candidate.Id == lotId);

                return new { tender.Reference, lot.LotNumber, lot.Reason };
            },
            cancellationToken);

    public Task<ApplicationResult<TenderDetailResponse>> CancelAsync(
        Guid id,
        CancelTenderRequest request,
        OperationContext context,
        CancellationToken cancellationToken) =>
        MutateExistingAsync(
            id,
            tender => tender.Cancel(request.Reason, DateTimeOffset.UtcNow, context.UserName),
            context,
            "tender.cancelled",
            tender => new { tender.Reference, tender.ClosureReason },
            cancellationToken);

    // ------------------------------------------------------------------ projection

    private static TenderResponse Summarise(Tender tender) => new(
        tender.Id,
        tender.Reference,
        tender.Title,
        tender.HotelUnitCode,
        tender.SubmissionDeadline,
        tender.Status,
        tender.Lots.Count,
        tender.Bids.Count,
        tender.Lots.Count(lot => lot.IsSettled),
        tender.PublishedAt,
        tender.OpenedAt,
        tender.OpenedBy,
        tender.ClosedAt);

    /// <summary>
    /// LA SEULE PORTE PAR LAQUELLE UN MONTANT DE PLI PEUT SORTIR. Avant l'ouverture, les lignes et
    /// le total valent <c>null</c> — pas une collection vide : l'écran doit pouvoir dire « scellé »
    /// et non « rien chiffré », ce qui n'est pas la même nouvelle.
    /// </summary>
    private static TenderDetailResponse Project(Tender tender)
    {
        var readable = tender.BidsAreReadable;

        var lots = tender.Lots
            .OrderBy(lot => lot.LotNumber)
            .Select(lot => new TenderLotResponse(
                lot.Id,
                lot.LotNumber,
                lot.Label,
                lot.Quantity,
                lot.Unit,
                lot.EstimatedAmount,
                lot.Outcome,
                lot.AwardedSupplierCode,
                lot.AwardedAmount,
                lot.Reason,
                lot.AwardedToLowest,
                lot.SettledAt))
            .ToArray();

        // Le moins-disant par lot est CALCULE a la lecture, jamais stocke : un pli retire change
        // la reponse, et un « moins-disant » fige mentirait des le lendemain.
        var lowestByLot = tender.Bids
            .SelectMany(bid => bid.Lines)
            .GroupBy(line => line.TenderLotId)
            .ToDictionary(group => group.Key, group => group.Min(line => line.Amount));

        var labels = lots.ToDictionary(lot => lot.Id, lot => (lot.LotNumber, lot.Label));

        var bids = tender.Bids
            .OrderBy(bid => bid.SupplierCode, StringComparer.Ordinal)
            .Select(bid => new TenderBidResponse(
                bid.Id,
                bid.SupplierCode,
                bid.SubmittedOn,
                bid.Note,
                bid.RecordedAt,
                bid.RecordedBy,
                bid.Lines.Count,
                readable ? bid.Total : null,
                readable
                    ? bid.Lines
                        .Where(line => labels.ContainsKey(line.TenderLotId))
                        .OrderBy(line => labels[line.TenderLotId].LotNumber)
                        .Select(line => new TenderBidLineResponse(
                            line.TenderLotId,
                            labels[line.TenderLotId].LotNumber,
                            labels[line.TenderLotId].Label,
                            line.Amount,
                            line.DeliveryDays,
                            lowestByLot.TryGetValue(line.TenderLotId, out var lowest) && line.Amount <= lowest))
                        .ToArray()
                    : null))
            .ToArray();

        return new TenderDetailResponse(Summarise(tender), tender.Description, readable, lots, bids);
    }

    // ------------------------------------------------------------------ outils

    private Task<Tender?> LoadAsync(Guid id, bool tracked, CancellationToken cancellationToken)
    {
        var query = dbContext.Tenders
            .Include(tender => tender.Lots)
            .Include(tender => tender.Bids)
            .ThenInclude(bid => bid.Lines)
            .AsQueryable();

        if (!tracked)
        {
            query = query.AsNoTracking();
        }

        return query.SingleOrDefaultAsync(tender => tender.Id == id, cancellationToken);
    }

    private async Task<ApplicationResult<TenderDetailResponse>> MutateExistingAsync(
        Guid id,
        Action<Tender> mutate,
        OperationContext context,
        string action,
        Func<Tender, object> details,
        CancellationToken cancellationToken)
    {
        var tender = await LoadAsync(id, tracked: true, cancellationToken);

        if (tender is null)
        {
            return ApplicationResult<TenderDetailResponse>.NotFound("Consultation introuvable.");
        }

        return await MutateAsync(
            () =>
            {
                mutate(tender);
                tender.MarkUpdated(context.UserName, DateTimeOffset.UtcNow);

                return tender;
            },
            context,
            action,
            details,
            cancellationToken);
    }

    /// <summary>
    /// Applique une mutation, écrit sa trace, et traduit les refus du domaine en résultats plutôt
    /// qu'en 500 : une règle métier qui dit non est une réponse, pas une panne.
    /// </summary>
    private async Task<ApplicationResult<TenderDetailResponse>> MutateAsync(
        Func<Tender> mutate,
        OperationContext context,
        string action,
        Func<Tender, object> details,
        CancellationToken cancellationToken)
    {
        Tender tender;

        try
        {
            tender = mutate();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<TenderDetailResponse>.Validation(exception.Message);
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            dbContext.ChangeTracker.Clear();

            return ApplicationResult<TenderDetailResponse>.Conflict(ReferenceTakenRefused);
        }

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                AuditEntityName,
                tender.Id.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(details(tender))),
            cancellationToken);

        var reloaded = await LoadAsync(tender.Id, tracked: false, cancellationToken);

        return ApplicationResult<TenderDetailResponse>.Success(Project(reloaded!));
    }
}
