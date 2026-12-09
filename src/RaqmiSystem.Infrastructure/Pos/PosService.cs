using System.Data;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Catalog;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Inventory;
using RaqmiSystem.Application.Lodging;
using RaqmiSystem.Application.Pos;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Pos;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Pos;

/// <summary>
/// Le point de vente : carte, plan de salle, tickets, reglements et caisse.
///
/// CE QU'IL NE FAIT PAS LUI-MEME, ET POURQUOI. Un ticket regle produit trois effets hors du
/// module - un encaissement en tresorerie, une ligne sur la note d'une chambre, une sortie de
/// stock. Aucun des trois n'est reecrit ici : ils passent par <see cref="ITreasuryService"/>,
/// <see cref="ILodgingService.PostModuleFolioChargeAsync"/> et
/// <see cref="IStockOperationService"/>, dont les regles valent au bar comme au guichet. Un refus
/// de ces modules - piece justificative manquante, folio ferme, stock insuffisant - remonte tel
/// quel a l'ecran et ANNULE le reglement : le point de vente n'a pas le droit de passer outre.
///
/// LE TICKET EST LA REFERENCE PARTAGEE. Son numero, alloue a l'ouverture, sert de reference a
/// l'encaissement, de cle d'idempotence a la sortie de stock et de cle d'idempotence a la ligne
/// de folio. C'est ce qui rend un rejeu inoffensif de bout en bout.
/// </summary>
public sealed class PosService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit,
    ICatalogService catalogService,
    IStockOperationService stockOperations,
    ITreasuryService treasuryService,
    ILodgingService lodgingService,
    ILodgingOperationsService lodgingOperations) : IPosService
{
    private const string Entity = "pos";

    // ------------------------------------------------------------------ Points de vente

    private IQueryable<PosOutlet> Outlets()
    {
        return currentScope.Scope.IsGlobal
            ? db.Set<PosOutlet>()
            : db.Set<PosOutlet>().Where(outlet => currentScope.Scope.AllowedUnitCodes.Contains(outlet.HotelUnitCode));
    }

    private Task<PosOutlet?> OutletAsync(Guid outletId, CancellationToken ct)
    {
        return Outlets().SingleOrDefaultAsync(outlet => outlet.Id == outletId, ct);
    }

    public async Task<ApplicationResult<IReadOnlyList<PosOutletResponse>>> GetOutletsAsync(CancellationToken ct)
    {
        var outlets = await Outlets().AsNoTracking().OrderBy(outlet => outlet.Name).ToListAsync(ct);
        var ids = outlets.Select(outlet => outlet.Id).ToArray();

        var tableCounts = await db.Set<PosTable>()
            .AsNoTracking()
            .Where(table => ids.Contains(table.OutletId) && table.IsActive)
            .GroupBy(table => table.OutletId)
            .Select(group => new { OutletId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(entry => entry.OutletId, entry => entry.Count, ct);

        return ApplicationResult<IReadOnlyList<PosOutletResponse>>.Success(
            outlets
                .Select(outlet => new PosOutletResponse(
                    outlet.Id,
                    outlet.HotelUnitCode,
                    outlet.Name,
                    outlet.WarehouseCode,
                    tableCounts.GetValueOrDefault(outlet.Id)))
                .ToList());
    }

    public async Task<ApplicationResult<PosOutletResponse>> CreateOutletAsync(
        CreatePosOutletRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<PosOutletResponse>.NotFound("Unite inaccessible.");
        }

        if (request.TableCount is < 0 or > PosTable.MaxNumber)
        {
            return ApplicationResult<PosOutletResponse>.Validation(
                $"Le nombre de tables doit etre compris entre 0 et {PosTable.MaxNumber}.");
        }

        PosOutlet outlet;

        try
        {
            outlet = new PosOutlet(unit, request.Name, request.WarehouseCode);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<PosOutletResponse>.Validation(exception.Message);
        }

        if (await Outlets().AnyAsync(current => current.HotelUnitCode == unit && current.Name == outlet.Name, ct))
        {
            return ApplicationResult<PosOutletResponse>.Conflict("Ce point de vente existe deja.");
        }

        db.Add(outlet);

        // Le plan de salle est POSE D'EMBLEE, en grille de dix par rangee : un point de vente
        // livre sans table obligerait a saisir quarante tables une par une avant la premiere
        // commande. La grille se reorganise ensuite table par table.
        foreach (var table in BuildDefaultFloorPlan(outlet.Id, request.TableCount))
        {
            db.Add(table);
        }

        try
        {
            await SaveAsync(actor, "pos.outlet.created", outlet.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOutletResponse>.Conflict("Ce point de vente existe deja.");
        }

        return ApplicationResult<PosOutletResponse>.Success(
            new PosOutletResponse(outlet.Id, unit, outlet.Name, outlet.WarehouseCode, request.TableCount));
    }

    private static IEnumerable<PosTable> BuildDefaultFloorPlan(Guid outletId, int tableCount)
    {
        for (var number = 1; number <= tableCount; number++)
        {
            yield return new PosTable(outletId, number, $"Table {number}", 4, (number - 1) / 10, (number - 1) % 10);
        }
    }

    // ------------------------------------------------------------------ Plan de salle

    public async Task<ApplicationResult<IReadOnlyList<PosTableResponse>>> GetTablesAsync(Guid outletId, CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<IReadOnlyList<PosTableResponse>>.NotFound("Point de vente inaccessible.");
        }

        var tables = await db.Set<PosTable>()
            .AsNoTracking()
            .Where(table => table.OutletId == outletId)
            .OrderBy(table => table.Number)
            .ToListAsync(ct);

        // Une seule requete pour toute la salle : peindre le plan ne doit pas couter une requete
        // par table, sans quoi un restaurant de soixante couverts rame a chaque rafraichissement.
        var openOrders = await db.Set<PosOrder>()
            .AsNoTracking()
            .Include(order => order.Lines)
            .Where(order => order.OutletId == outletId
                && order.TableNumber > 0
                && (order.Status == PosOrderStatus.Open || order.Status == PosOrderStatus.Served))
            .ToListAsync(ct);

        var byTable = openOrders.ToDictionary(order => order.TableNumber);

        return ApplicationResult<IReadOnlyList<PosTableResponse>>.Success(
            tables
                .Select(table =>
                {
                    var order = byTable.GetValueOrDefault(table.Number);

                    return new PosTableResponse(
                        table.Id,
                        table.Number,
                        table.Label,
                        table.Seats,
                        table.Row,
                        table.Column,
                        table.IsActive,
                        order?.Id,
                        order?.TicketNumber,
                        order?.Total ?? 0m);
                })
                .ToList());
    }

    public async Task<ApplicationResult<PosTableResponse>> UpsertTableAsync(
        Guid outletId,
        UpsertPosTableRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<PosTableResponse>.NotFound("Point de vente inaccessible.");
        }

        var existing = await db.Set<PosTable>()
            .SingleOrDefaultAsync(table => table.OutletId == outletId && table.Number == request.Number, ct);

        try
        {
            if (existing is null)
            {
                existing = new PosTable(outletId, request.Number, request.Label, request.Seats, request.Row, request.Column);
                db.Add(existing);
            }
            else
            {
                existing.Describe(request.Label, request.Seats);
                existing.Move(request.Row, request.Column);
                existing.Restore();
            }
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<PosTableResponse>.Validation(exception.Message);
        }

        await SaveAsync(actor, "pos.table.saved", existing.Id, ct);

        return ApplicationResult<PosTableResponse>.Success(
            new PosTableResponse(
                existing.Id,
                existing.Number,
                existing.Label,
                existing.Seats,
                existing.Row,
                existing.Column,
                existing.IsActive,
                null,
                null,
                0m));
    }

    // ------------------------------------------------------------------ Carte

    public async Task<ApplicationResult<IReadOnlyList<PosProductResponse>>> GetProductsAsync(
        Guid outletId,
        bool includeInactive,
        CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<IReadOnlyList<PosProductResponse>>.NotFound("Point de vente inaccessible.");
        }

        var query = db.Set<PosProduct>().AsNoTracking().Where(product => product.OutletId == outletId);

        if (!includeInactive)
        {
            query = query.Where(product => product.IsActive);
        }

        var products = await query.OrderBy(product => product.Name).ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<PosProductResponse>>.Success(
            products.Select(MapProduct).ToList());
    }

    public async Task<ApplicationResult<PosProductResponse>> CreateProductAsync(
        Guid outletId,
        CreatePosProductRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<PosProductResponse>.NotFound("Point de vente inaccessible.");
        }

        var articleCode = string.IsNullOrWhiteSpace(request.ArticleCode)
            ? null
            : request.ArticleCode.Trim().ToUpperInvariant();

        var vatRate = request.VatRate;

        if (articleCode is not null)
        {
            var article = await catalogService.GetArticleAsync(articleCode, ct);

            if (!article.Succeeded || article.Value is null)
            {
                return ApplicationResult<PosProductResponse>.Validation(
                    $"L'article '{articleCode}' n'existe pas au catalogue : le produit ne peut pas y etre rattache.");
            }

            if (!article.Value.IsActive)
            {
                return ApplicationResult<PosProductResponse>.Validation(
                    $"L'article '{articleCode}' est desactive au catalogue.");
            }

            // LA TVA VIENT DE L'ARTICLE, PAS DE LA SAISIE. Un ticket transfere sur une note finit
            // dans une facture et dans le registre TVA : deux taux differents pour le meme article
            // selon qu'il est vendu au bar ou facture au comptoir rendrait la declaration fausse.
            // Le PRIX, lui, reste celui de la carte - une biere se vend plus cher en terrasse que
            // le prix catalogue, et c'est legitime.
            vatRate = article.Value.VatRate;
        }

        PosProduct product;

        try
        {
            product = new PosProduct(outletId, request.Name, request.Price, request.Station, vatRate, articleCode);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<PosProductResponse>.Validation(exception.Message);
        }

        db.Add(product);
        await SaveAsync(actor, "pos.product.created", product.Id, ct);

        return ApplicationResult<PosProductResponse>.Success(MapProduct(product));
    }

    // ------------------------------------------------------------------ Tickets

    private IQueryable<PosOrder> OrdersOf(Guid outletId)
    {
        var outlets = Outlets();

        return db.Set<PosOrder>().Where(order => order.OutletId == outletId && outlets.Any(outlet => outlet.Id == order.OutletId));
    }

    private Task<PosOrder?> TrackedOrderAsync(Guid orderId, CancellationToken ct)
    {
        var outlets = Outlets();

        return db.Set<PosOrder>()
            .Include(order => order.Lines)
            .Include(order => order.Payments)
            .Where(order => outlets.Any(outlet => outlet.Id == order.OutletId))
            .SingleOrDefaultAsync(order => order.Id == orderId, ct);
    }

    public async Task<ApplicationResult<IReadOnlyList<PosOrderResponse>>> GetOrdersAsync(Guid outletId, CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<IReadOnlyList<PosOrderResponse>>.NotFound("Point de vente inaccessible.");
        }

        var orders = await OrdersOf(outletId)
            .AsNoTracking()
            .Include(order => order.Lines)
            .Include(order => order.Payments)
            .OrderBy(order => order.Status == PosOrderStatus.Settled || order.Status == PosOrderStatus.Cancelled)
            .ThenByDescending(order => order.CreatedAt)
            .Take(250)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<PosOrderResponse>>.Success(orders.Select(MapOrder).ToList());
    }

    public async Task<ApplicationResult<PosOrderResponse>> OpenOrderAsync(
        Guid outletId,
        OpenPosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var outlet = await OutletAsync(outletId, ct);

        if (outlet is null)
        {
            return OrderMissing();
        }

        if (request.TableNumber > 0
            && !await db.Set<PosTable>().AnyAsync(
                table => table.OutletId == outletId && table.Number == request.TableNumber && table.IsActive,
                ct))
        {
            return ApplicationResult<PosOrderResponse>.Validation(
                "Cette table ne figure pas au plan de salle. Utilisez 0 pour une vente au comptoir.");
        }

        if (request.TableNumber > 0
            && await OrdersOf(outletId).AnyAsync(
                order => order.TableNumber == request.TableNumber
                    && (order.Status == PosOrderStatus.Open || order.Status == PosOrderStatus.Served),
                ct))
        {
            return ApplicationResult<PosOrderResponse>.Conflict("Un ticket est deja ouvert sur cette table. Selectionnez-le.");
        }

        var businessDate = await ResolveBusinessDateAsync(outlet, ct);

        if (businessDate.Failure is not null)
        {
            return ApplicationResult<PosOrderResponse>.Validation(businessDate.Failure);
        }

        var sequence = await db.Set<PosTicketSequence>()
            .SingleOrDefaultAsync(current => current.OutletId == outletId && current.BusinessDate == businessDate.Date, ct);

        if (sequence is null)
        {
            sequence = new PosTicketSequence(outletId, businessDate.Date);
            db.Add(sequence);
        }

        PosOrder order;

        try
        {
            order = new PosOrder(outletId, sequence.AllocateNext(), request.TableNumber, businessDate.Date, DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOrderResponse>.Validation(exception.Message);
        }

        db.Add(order);

        try
        {
            await SaveAsync(actor, "pos.order.opened", order.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOrderResponse>.Conflict("Un ticket est deja ouvert sur cette table. Actualisez.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // Deux ouvertures simultanees ont voulu le meme numero : la seconde rejoue, elle
            // n'ecrase pas. Rien n'a ete ecrit.
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOrderResponse>.Conflict(
                "Un autre poste a ouvert un ticket au meme instant. Reessayez.");
        }

        return ApplicationResult<PosOrderResponse>.Success(MapOrder(order));
    }

    public async Task<ApplicationResult<PosOrderResponse>> AddLineAsync(
        Guid orderId,
        AddPosLineRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var order = await TrackedOrderAsync(orderId, ct);

        if (order is null)
        {
            return OrderMissing();
        }

        if (order.Version != request.Version)
        {
            return OrderStale();
        }

        var product = await db.Set<PosProduct>()
            .SingleOrDefaultAsync(current => current.Id == request.ProductId && current.OutletId == order.OutletId, ct);

        if (product is null)
        {
            return ApplicationResult<PosOrderResponse>.NotFound("Produit inaccessible.");
        }

        return await MutateAsync(order, () => order.AddLine(product, request.Quantity, request.Notes), actor, "pos.line.added", ct);
    }

    public async Task<ApplicationResult<PosOrderResponse>> SendLinesAsync(
        Guid orderId,
        ServePosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var order = await TrackedOrderAsync(orderId, ct);

        if (order is null)
        {
            return OrderMissing();
        }

        if (order.Version != request.Version)
        {
            return OrderStale();
        }

        return await MutateAsync(order, () => order.SendPendingLines(), actor, "pos.lines.sent", ct);
    }

    public async Task<ApplicationResult<PosOrderResponse>> AdvanceLineAsync(
        Guid orderId,
        Guid lineId,
        PosLineTransitionRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var order = await TrackedOrderAsync(orderId, ct);

        if (order is null)
        {
            return OrderMissing();
        }

        if (order.Version != request.Version)
        {
            return OrderStale();
        }

        return await MutateAsync(
            order,
            () => order.AdvanceLine(lineId, request.Status),
            actor,
            "pos.preparation." + request.Status,
            ct);
    }

    public async Task<ApplicationResult<PosOrderResponse>> ServeOrderAsync(
        Guid orderId,
        ServePosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var order = await TrackedOrderAsync(orderId, ct);

        if (order is null)
        {
            return OrderMissing();
        }

        if (order.Version != request.Version)
        {
            return OrderStale();
        }

        return await MutateAsync(order, () => order.MarkServed(DateTimeOffset.UtcNow), actor, "pos.order.served", ct);
    }

    public async Task<ApplicationResult<PosOrderResponse>> CancelOrderAsync(
        Guid orderId,
        CancelPosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var order = await TrackedOrderAsync(orderId, ct);

        if (order is null)
        {
            return OrderMissing();
        }

        if (order.Version != request.Version)
        {
            return OrderStale();
        }

        return await MutateAsync(
            order,
            () => order.Cancel(request.Reason, DateTimeOffset.UtcNow),
            actor,
            "pos.order.cancelled",
            ct);
    }

    // ------------------------------------------------------------------ Reglement

    public async Task<ApplicationResult<PosOrderResponse>> SettleOrderAsync(
        Guid orderId,
        SettlePosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        // TOUT LE REGLEMENT TIENT DANS UNE SEULE TRANSACTION SERIALIZABLE : le reglement pose sur
        // le ticket, le cumul de la session de caisse, l'encaissement en tresorerie OU la ligne de
        // folio, et - quand ce reglement solde le ticket - la sortie de stock. Un refus a
        // n'importe laquelle de ces etapes doit tout abandonner : un encaissement enregistre en
        // face d'un ticket reste impaye serait de l'argent orphelin, et une sortie de stock sans
        // vente ferait mentir l'inventaire.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var order = await TrackedOrderAsync(orderId, ct);

            if (order is null)
            {
                return OrderMissing();
            }

            if (order.Version != request.Version)
            {
                return OrderStale();
            }

            var outlet = await OutletAsync(order.OutletId, ct);

            if (outlet is null)
            {
                return OrderMissing();
            }

            var now = DateTimeOffset.UtcNow;
            PosCashSession? session = null;

            if (request.Kind is PosPaymentKind.Cash or PosPaymentKind.Card)
            {
                session = await db.Set<PosCashSession>()
                    .SingleOrDefaultAsync(
                        current => current.OutletId == outlet.Id && current.Status == PosCashSessionStatus.Open,
                        ct);

                if (session is null)
                {
                    return ApplicationResult<PosOrderResponse>.Validation(
                        "Aucune session de caisse ouverte : ouvrez la caisse avant d'encaisser.");
                }
            }

            // UN TRANSFERT CHAMBRE PREND LE TICKET ENTIER, ET SEUL. La note du client recoit une
            // ligne PAR TAUX DE TVA du ticket ; si une partie avait deja ete encaissee en especes,
            // il faudrait decider quel taux part en chambre et lequel reste en caisse - une regle
            // que personne ne peut deviner, et qui fausserait la TVA des deux cotes. La regle est
            // donc dite plutot que devinee : transferez d'abord, ou encaissez tout.
            if (request.Kind == PosPaymentKind.RoomTransfer)
            {
                if (request.ReservationId is null)
                {
                    return ApplicationResult<PosOrderResponse>.Validation(
                        "Indiquez le dossier de reservation qui recoit la consommation.");
                }

                if (order.Payments.Count > 0 || request.Amount != order.Total)
                {
                    return ApplicationResult<PosOrderResponse>.Validation(
                        "Un transfert chambre porte le ticket entier et doit etre le seul reglement : "
                        + "un ticket deja partiellement encaisse ne se transfere pas.");
                }
            }

            PosPayment payment;

            try
            {
                payment = order.RegisterPayment(request.Kind, request.Amount, session?.Id, now, actor.UserName);
                session?.RecordCollection(request.Kind, request.Amount);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                db.ChangeTracker.Clear();
                return ApplicationResult<PosOrderResponse>.Validation(exception.Message);
            }

            var externalFailure = request.Kind == PosPaymentKind.RoomTransfer
                ? await TransferToFolioAsync(order, payment, request, actor, ct)
                : await CreateCashReceiptAsync(order, outlet, payment, request, now, actor, ct);

            if (externalFailure is not null)
            {
                db.ChangeTracker.Clear();
                return externalFailure;
            }

            if (order.Status == PosOrderStatus.Settled)
            {
                var stockFailure = await ReleaseStockAsync(order, outlet, actor, ct);

                if (stockFailure is not null)
                {
                    db.ChangeTracker.Clear();
                    return stockFailure;
                }
            }

            await audit.WriteAsync(
                new AuditLogEntry(
                    actor.UserId,
                    actor.UserName,
                    "pos.order.settled",
                    Entity,
                    order.Id.ToString(),
                    actor.IpAddress,
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        order.TicketNumber,
                        Kind = request.Kind.ToString(),
                        request.Amount,
                        order.Balance,
                        Status = order.Status.ToString(),
                        payment.CashReceiptId,
                        payment.ReservationId
                    })),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<PosOrderResponse>.Success(MapOrder(order));
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return OrderStale();
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOrderResponse>.Conflict(
                "Un autre poste a ecrit le meme ticket ou le meme stock au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    /// <summary>
    /// Especes et carte : l'encaissement est cree PAR LE MODULE TRESORERIE, puis confirme dans la
    /// foulee - un encaissement laisse en brouillon serait de l'argent que la synthese de
    /// tresorerie ne compterait pas, exactement comme pour le reglement d'une facture.
    /// </summary>
    private async Task<ApplicationResult<PosOrderResponse>?> CreateCashReceiptAsync(
        PosOrder order,
        PosOutlet outlet,
        PosPayment payment,
        SettlePosOrderRequest request,
        DateTimeOffset now,
        OperationContext actor,
        CancellationToken ct)
    {
        var method = request.Kind == PosPaymentKind.Cash ? PaymentMethod.Cash : PaymentMethod.Card;

        var created = await treasuryService.CreateReceiptAsync(
            new CreateCashReceiptRequest(
                request.ReceiptDate ?? order.BusinessDate,
                outlet.HotelUnitCode,
                method,
                request.Amount,
                string.IsNullOrWhiteSpace(request.Reference) ? order.TicketNumber : request.Reference,
                request.BankAccountCode,
                $"Ticket {order.TicketNumber} - {outlet.Name}."),
            actor,
            ct,
            // Le tiroir du POS est tenu par sa propre session (PosCashSession), comptee a son Z.
            CashSessionPolicy.PosDrawer);

        if (!created.Succeeded || created.Value is null)
        {
            return MirrorFailure(created);
        }

        var confirmed = await treasuryService.ConfirmReceiptAsync(created.Value.Id, actor, ct);

        if (!confirmed.Succeeded || confirmed.Value is null)
        {
            return MirrorFailure(confirmed);
        }

        payment.AttachCashReceipt(confirmed.Value.Id);

        return null;
    }

    /// <summary>
    /// Transfert chambre : UNE LIGNE DE FOLIO PAR TAUX DE TVA du ticket. La ligne de folio ne
    /// porte qu'un taux ; un ticket qui melange 9 et 19 en produit donc deux, chacune avec sa
    /// propre cle d'idempotence - sans quoi la seconde heurterait la cle de la premiere.
    /// </summary>
    private async Task<ApplicationResult<PosOrderResponse>?> TransferToFolioAsync(
        PosOrder order,
        PosPayment payment,
        SettlePosOrderRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var reservationId = request.ReservationId!.Value;
        var sourceReference = $"POS:{order.TicketNumber}";

        foreach (var group in order.VatGroups())
        {
            var posted = await lodgingService.PostModuleFolioChargeAsync(
                reservationId,
                new ModuleFolioChargeRequest(
                    order.BusinessDate,
                    $"Ticket {order.TicketNumber}",
                    group.AmountInclVat,
                    ChargeKind.Extra,
                    $"{sourceReference}:{group.VatRate:0}",
                    order.TicketNumber,
                    request.FolioId,
                    1m,
                    group.VatRate),
                actor,
                ct);

            if (!posted.Succeeded)
            {
                return MirrorFailure(posted);
            }
        }

        payment.AttachFolioTransfer(reservationId, sourceReference);

        return null;
    }

    /// <summary>
    /// Sortie de stock du ticket solde, idempotente par le numero de ticket : un rejeu ne sort
    /// jamais la marchandise deux fois (garde du module Stocks). Un ticket sans article suivi ne
    /// sort rien et n'exige aucun magasin.
    /// </summary>
    private async Task<ApplicationResult<PosOrderResponse>?> ReleaseStockAsync(
        PosOrder order,
        PosOutlet outlet,
        OperationContext actor,
        CancellationToken ct)
    {
        var articleLines = order.StockLines();

        if (articleLines.Count == 0)
        {
            return null;
        }

        var articles = (await catalogService.FindArticlesAsync(
                articleLines.Select(line => line.ArticleCode).ToArray(),
                ct))
            .ToDictionary(article => article.Code, StringComparer.Ordinal);

        var exitLines = new List<StockExitLine>();

        foreach (var line in articleLines)
        {
            if (!articles.TryGetValue(line.ArticleCode, out var article))
            {
                return ApplicationResult<PosOrderResponse>.Validation(
                    $"L'article '{line.ArticleCode}' n'existe plus au catalogue : la sortie de stock du ticket est impossible.");
            }

            if (article.TracksStock && article.StockItemCode is not null)
            {
                exitLines.Add(new StockExitLine(article.StockItemCode, line.Quantity));
            }
        }

        if (exitLines.Count == 0)
        {
            return null;
        }

        if (outlet.WarehouseCode is null)
        {
            return ApplicationResult<PosOrderResponse>.Validation(
                "Ce ticket porte des articles suivis en stock : renseignez le magasin du point de vente avant d'encaisser.");
        }

        var sale = await stockOperations.RegisterSaleAsync(
            new RegisterSaleRequest(outlet.WarehouseCode, order.TicketNumber, exitLines),
            actor,
            ct);

        if (sale.Succeeded)
        {
            return null;
        }

        var message = sale.Error ?? "La sortie de stock a ete refusee.";

        return sale.ErrorType switch
        {
            ApplicationErrorType.NotFound => ApplicationResult<PosOrderResponse>.NotFound(message),
            ApplicationErrorType.Conflict => ApplicationResult<PosOrderResponse>.Conflict(message),
            _ => ApplicationResult<PosOrderResponse>.Validation(message)
        };
    }

    // ------------------------------------------------------------------ Caisse

    public async Task<ApplicationResult<PosCashSessionResponse?>> GetOpenSessionAsync(Guid outletId, CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<PosCashSessionResponse?>.NotFound("Point de vente inaccessible.");
        }

        var session = await db.Set<PosCashSession>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.OutletId == outletId && current.Status == PosCashSessionStatus.Open, ct);

        return ApplicationResult<PosCashSessionResponse?>.Success(session is null ? null : MapSession(session));
    }

    public async Task<ApplicationResult<PosCashSessionResponse>> OpenSessionAsync(
        Guid outletId,
        OpenPosCashSessionRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var outlet = await OutletAsync(outletId, ct);

        if (outlet is null)
        {
            return ApplicationResult<PosCashSessionResponse>.NotFound("Point de vente inaccessible.");
        }

        if (await db.Set<PosCashSession>().AnyAsync(
                current => current.OutletId == outletId && current.Status == PosCashSessionStatus.Open, ct))
        {
            return ApplicationResult<PosCashSessionResponse>.Conflict(
                "Une session de caisse est deja ouverte sur ce point de vente : cloturez-la avant d'en ouvrir une autre.");
        }

        var businessDate = await ResolveBusinessDateAsync(outlet, ct);

        if (businessDate.Failure is not null)
        {
            return ApplicationResult<PosCashSessionResponse>.Validation(businessDate.Failure);
        }

        PosCashSession session;

        try
        {
            session = new PosCashSession(outletId, businessDate.Date, request.OpeningFloat, DateTimeOffset.UtcNow, actor.UserName);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<PosCashSessionResponse>.Validation(exception.Message);
        }

        db.Add(session);

        try
        {
            await SaveAsync(actor, "pos.session.opened", session.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosCashSessionResponse>.Conflict(
                "Une session de caisse vient d'etre ouverte par un autre poste.");
        }

        return ApplicationResult<PosCashSessionResponse>.Success(MapSession(session));
    }

    public async Task<ApplicationResult<PosCashSessionResponse>> CloseSessionAsync(
        Guid outletId,
        ClosePosCashSessionRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<PosCashSessionResponse>.NotFound("Point de vente inaccessible.");
        }

        var session = await db.Set<PosCashSession>()
            .SingleOrDefaultAsync(current => current.OutletId == outletId && current.Status == PosCashSessionStatus.Open, ct);

        if (session is null)
        {
            return ApplicationResult<PosCashSessionResponse>.NotFound("Aucune session de caisse ouverte sur ce point de vente.");
        }

        // LE Z NE SE PASSE PAS SUR UN SERVICE INACHEVE. Un ticket encore ouvert ou servi mais non
        // regle contient de l'argent que le caissier n'a pas encore pris : cloturer la caisse
        // maintenant produirait un attendu faux et un ecart imputable a personne.
        var pending = await OrdersOf(outletId)
            .CountAsync(order => order.Status == PosOrderStatus.Open || order.Status == PosOrderStatus.Served, ct);

        if (pending > 0)
        {
            return ApplicationResult<PosCashSessionResponse>.Conflict(
                $"{pending} ticket(s) attendent encore leur reglement : soldez-les ou annulez-les avant la cloture de caisse.");
        }

        try
        {
            session.Close(request.CountedCash, request.Notes, DateTimeOffset.UtcNow, actor.UserName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<PosCashSessionResponse>.Validation(exception.Message);
        }

        await SaveAsync(actor, "pos.session.closed", session.Id, ct);

        return ApplicationResult<PosCashSessionResponse>.Success(MapSession(session));
    }

    public async Task<ApplicationResult<IReadOnlyList<PosCashSessionResponse>>> GetSessionHistoryAsync(
        Guid outletId,
        CancellationToken ct)
    {
        if (await OutletAsync(outletId, ct) is null)
        {
            return ApplicationResult<IReadOnlyList<PosCashSessionResponse>>.NotFound("Point de vente inaccessible.");
        }

        var sessions = await db.Set<PosCashSession>()
            .AsNoTracking()
            .Where(session => session.OutletId == outletId)
            .OrderByDescending(session => session.OpenedAt)
            .Take(120)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<PosCashSessionResponse>>.Success(sessions.Select(MapSession).ToList());
    }

    // ------------------------------------------------------------------ Outils

    /// <summary>
    /// La date metier vient du PMS, comme partout ailleurs dans le produit : un ticket ouvert a
    /// 01h00 appartient au service de la veille tant que la journee n'a pas ete cloturee. Utiliser
    /// la date systeme ici ferait basculer la recette du bar dans une journee que personne n'a
    /// controlee, et le Z du soir ne retrouverait pas ses tickets.
    /// </summary>
    private async Task<(DateOnly Date, string? Failure)> ResolveBusinessDateAsync(PosOutlet outlet, CancellationToken ct)
    {
        var businessDate = await lodgingOperations.GetBusinessDateAsync(outlet.HotelUnitCode, ct);

        return businessDate.Succeeded && businessDate.Value is not null
            ? (businessDate.Value.BusinessDate, null)
            : (default, businessDate.Error ?? "La date metier de l'unite est indisponible.");
    }

    private async Task<ApplicationResult<PosOrderResponse>> MutateAsync(
        PosOrder order,
        Action mutation,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        try
        {
            mutation();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PosOrderResponse>.Validation(exception.Message);
        }

        try
        {
            await SaveAsync(actor, action, order.Id, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return OrderWrittenConcurrently();
        }

        return ApplicationResult<PosOrderResponse>.Success(MapOrder(order));
    }

    private async Task SaveAsync(OperationContext actor, string action, Guid id, CancellationToken ct)
    {
        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, id.ToString(), actor.IpAddress, null),
            ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    private static ApplicationResult<PosOrderResponse> OrderMissing()
    {
        return ApplicationResult<PosOrderResponse>.NotFound("Ticket ou point de vente inaccessible.");
    }

    /// <summary>
    /// Le jeton fourni par l'appelant ne correspond plus a celui du ticket : son ecran travaille
    /// sur une addition perimee.
    /// </summary>
    private static ApplicationResult<PosOrderResponse> OrderStale()
    {
        return ApplicationResult<PosOrderResponse>.Conflict(
            "Le ticket a change depuis votre derniere lecture. Actualisez avant de reessayer.");
    }

    /// <summary>
    /// Le jeton etait bon a la lecture mais un autre poste a ecrit entre-temps : distingue du cas
    /// precedent, parce que le geste a refaire n'est pas le meme - ici il suffit de rejouer.
    /// </summary>
    private static ApplicationResult<PosOrderResponse> OrderWrittenConcurrently()
    {
        return ApplicationResult<PosOrderResponse>.Conflict(
            "Un autre poste a ecrit ce ticket au meme instant : rien n'a ete enregistre. Reessayez.");
    }

    private static ApplicationResult<PosOrderResponse> MirrorFailure<TSource>(ApplicationResult<TSource> source)
    {
        var message = source.Error ?? "L'operation a ete refusee.";

        return source.ErrorType switch
        {
            ApplicationErrorType.NotFound => ApplicationResult<PosOrderResponse>.NotFound(message),
            ApplicationErrorType.Conflict => ApplicationResult<PosOrderResponse>.Conflict(message),
            _ => ApplicationResult<PosOrderResponse>.Validation(message)
        };
    }

    private static PosProductResponse MapProduct(PosProduct product)
    {
        return new PosProductResponse(
            product.Id,
            product.Name,
            product.Price,
            product.Station,
            product.VatRate,
            product.ArticleCode,
            product.IsActive);
    }

    private static PosOrderResponse MapOrder(PosOrder order)
    {
        return new PosOrderResponse(
            order.Id,
            order.TicketNumber,
            order.TableNumber,
            order.BusinessDate,
            order.CreatedAt,
            order.Version,
            order.Status,
            order.Total,
            order.AmountPaid,
            order.Balance,
            order.Lines
                .Select(line => new PosLineResponse(
                    line.Id,
                    line.Name,
                    line.Quantity,
                    line.UnitPrice,
                    line.LineTotal,
                    line.Station,
                    line.Notes,
                    line.Status))
                .ToList(),
            order.Payments
                .OrderBy(payment => payment.RecordedAt)
                .Select(payment => new PosPaymentResponse(
                    payment.Id,
                    payment.Kind,
                    payment.Amount,
                    payment.RecordedAt,
                    payment.RecordedBy,
                    payment.CashReceiptId,
                    payment.ReservationId))
                .ToList());
    }

    private static PosCashSessionResponse MapSession(PosCashSession session)
    {
        return new PosCashSessionResponse(
            session.Id,
            session.OutletId,
            session.BusinessDate,
            session.OpeningFloat,
            session.OpenedAt,
            session.OpenedBy,
            session.Status,
            session.CashCollected,
            session.CardCollected,
            session.ExpectedCash,
            session.CountedCash,
            session.Variance,
            session.ClosedAt,
            session.ClosedBy,
            session.ClosingNotes);
    }
}
