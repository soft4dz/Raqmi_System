using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Inventory;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Purchasing;

/// <summary>
/// Factures fournisseurs et rapprochement a trois voies.
///
/// Toutes les requetes sont filtrees sur le perimetre du jeton, les acces par identifiant comme les
/// listes : ces routes designent leurs objets par Guid, le filtre d'API ne peut rien en dire.
/// </summary>
public sealed class SupplierInvoiceService(
    RaqmiDbContext db,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : ISupplierInvoiceService
{
    private const string Entity = "supplier_invoice";

    /// <summary>
    /// Sous ce seuil, un ecart n'est que de l'arrondi et non une anomalie. UN CENTIME : c'est ce
    /// que produit un fournisseur qui arrondit ses lignes autrement que nous. Au-dela, c'est une
    /// difference reelle, et elle se justifie.
    /// </summary>
    private const decimal RoundingTolerance = 0.01m;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private IQueryable<SupplierInvoice> Invoices() => currentScope.Scope.IsGlobal
        ? db.Set<SupplierInvoice>()
        : db.Set<SupplierInvoice>()
            .Where(invoice => currentScope.Scope.AllowedUnitCodes.Contains(invoice.HotelUnitCode));

    public async Task<ApplicationResult<IReadOnlyList<SupplierInvoiceResponse>>> GetAsync(
        bool includeClosed,
        SupplierInvoiceStatus? status,
        CancellationToken ct)
    {
        var query = Invoices().AsNoTracking();

        if (status is { } wanted)
        {
            query = query.Where(invoice => invoice.Status == wanted);
        }
        else if (!includeClosed)
        {
            query = query.Where(invoice =>
                invoice.Status != SupplierInvoiceStatus.Annulee && invoice.Status != SupplierInvoiceStatus.Rejetee);
        }

        var invoices = await query
            // L'ECHEANCE LA PLUS PROCHE D'ABORD : c'est l'ordre dans lequel on regarde un
            // portefeuille de factures a payer, pas l'ordre de saisie.
            .OrderBy(invoice => invoice.DueDate)
            .ThenBy(invoice => invoice.Reference)
            .Take(500)
            .ToListAsync(ct);

        var responses = new List<SupplierInvoiceResponse>(invoices.Count);

        foreach (var invoice in invoices)
        {
            responses.Add(await MapAsync(invoice, ct));
        }

        return ApplicationResult<IReadOnlyList<SupplierInvoiceResponse>>.Success(responses);
    }

    public async Task<ApplicationResult<SupplierInvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await Invoices().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == invoiceId, ct);

        return invoice is null
            ? ApplicationResult<SupplierInvoiceResponse>.NotFound("Facture inaccessible.")
            : ApplicationResult<SupplierInvoiceResponse>.Success(await MapAsync(invoice, ct));
    }

    public async Task<ApplicationResult<ThreeWayMatch>> MatchAsync(Guid invoiceId, CancellationToken ct)
    {
        var invoice = await Invoices().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == invoiceId, ct);

        return invoice is null
            ? ApplicationResult<ThreeWayMatch>.NotFound("Facture inaccessible.")
            : ApplicationResult<ThreeWayMatch>.Success(await BuildMatchAsync(invoice, ct));
    }

    public async Task<ApplicationResult<SupplierInvoiceResponse>> RecordAsync(
        RecordSupplierInvoiceRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound("Unité inaccessible.");
        }

        var supplier = request.SupplierCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!await db.Set<Supplier>().AnyAsync(current => current.Code == supplier, ct))
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound($"Fournisseur {supplier} inconnu.");
        }

        if (request.Lines is not { Count: > 0 })
        {
            return ApplicationResult<SupplierInvoiceResponse>.Validation(
                "Une facture sans ligne ne se rapproche de rien : saisissez au moins une ligne.");
        }

        // LE NUMERO DU FOURNISSEUR EST VERIFIE AVANT TOUT LE RESTE. Payer deux fois la meme facture
        // est la faute la plus chere du module, et c'est celle qui ne se voit pas le jour meme.
        var number = request.SupplierNumber?.Trim() ?? string.Empty;

        var duplicate = await db.Set<SupplierInvoice>().AsNoTracking()
            .Where(current => current.SupplierCode == supplier && current.SupplierNumber == number)
            .Select(current => new { current.Reference, current.Status })
            .ToListAsync(ct);

        if (duplicate.FirstOrDefault(row => row.Status != SupplierInvoiceStatus.Annulee) is { } existing)
        {
            return ApplicationResult<SupplierInvoiceResponse>.Conflict(
                $"La facture {number} de ce fournisseur est déjà enregistrée sous {existing.Reference}.");
        }

        var orderCheck = await ResolveOrderAsync(request.PurchaseOrderId, unit, supplier, ct);

        if (orderCheck.Error is { } orderError)
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound(orderError);
        }

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var reference = await NextReferenceAsync(ct);
            var now = DateTimeOffset.UtcNow;

            SupplierInvoice invoice;

            try
            {
                invoice = new SupplierInvoice(
                    unit,
                    reference,
                    supplier,
                    number,
                    request.PurchaseOrderId,
                    request.InvoiceDate,
                    request.DueDate,
                    request.DeclaredTotalExclVat,
                    request.DeclaredVatAmount,
                    now,
                    actor.UserName);
            }
            catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
            {
                return ApplicationResult<SupplierInvoiceResponse>.Validation(exception.Message);
            }

            invoice.MarkCreated(actor.UserName, now);
            db.Add(invoice);

            if (BuildLines(invoice.Id, request.Lines, orderCheck.LineIds) is { } lineError)
            {
                return ApplicationResult<SupplierInvoiceResponse>.Validation(lineError);
            }

            foreach (var line in MaterialiseLines(invoice.Id, request.Lines))
            {
                db.Add(line);
            }

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "supplier_invoice.recorded", Entity,
                    invoice.Id.ToString(), actor.IpAddress, $"{invoice.Reference} / {supplier} / {number}"),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<SupplierInvoiceResponse>.Success(await MapAsync(invoice, ct));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Conflict(
                "Cette facture vient d'être enregistrée par un autre poste : rien n'a été écrit deux fois.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Conflict(
                "Un autre poste a écrit au même instant : rien n'a été enregistré. Réessayez.");
        }
    }

    public async Task<ApplicationResult<SupplierInvoiceResponse>> AmendAsync(
        Guid invoiceId,
        AmendSupplierInvoiceRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var invoice = await Invoices().SingleOrDefaultAsync(current => current.Id == invoiceId, ct);

        if (invoice is null)
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound("Facture inaccessible.");
        }

        if (request.Lines is not { Count: > 0 })
        {
            return ApplicationResult<SupplierInvoiceResponse>.Validation(
                "Une facture sans ligne ne se rapproche de rien.");
        }

        var orderCheck = await ResolveOrderAsync(
            invoice.PurchaseOrderId, invoice.HotelUnitCode, invoice.SupplierCode, ct);
        var now = DateTimeOffset.UtcNow;

        try
        {
            invoice.Amend(
                request.InvoiceDate, request.DueDate,
                request.DeclaredTotalExclVat, request.DeclaredVatAmount, now, actor.UserName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
            or ArgumentOutOfRangeException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Validation(exception.Message);
        }

        if (BuildLines(invoice.Id, request.Lines, orderCheck.LineIds) is { } lineError)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Validation(lineError);
        }

        // LES LIGNES SE REMPLACENT EN ENTIER. Les rapiecer une a une supposerait un identifiant
        // stable cote client et ouvrirait le cas ou une ligne oubliee survit a la correction.
        var previous = await db.Set<SupplierInvoiceLine>()
            .Where(line => line.SupplierInvoiceId == invoice.Id)
            .ToListAsync(ct);

        db.RemoveRange(previous);

        foreach (var line in MaterialiseLines(invoice.Id, request.Lines))
        {
            db.Add(line);
        }

        await SaveAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "supplier_invoice.amended", Entity,
                invoice.Id.ToString(), actor.IpAddress, invoice.Reference),
            ct);

        return ApplicationResult<SupplierInvoiceResponse>.Success(await MapAsync(invoice, ct));
    }

    public async Task<ApplicationResult<SupplierInvoiceResponse>> ApproveAsync(
        Guid invoiceId,
        ApproveSupplierInvoiceRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var invoice = await Invoices().SingleOrDefaultAsync(current => current.Id == invoiceId, ct);

        if (invoice is null)
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound("Facture inaccessible.");
        }

        // LE RAPPROCHEMENT EST REFAIT MAINTENANT. Un motif saisi il y a dix minutes ne dit rien de
        // l'etat actuel : une reception saisie entre-temps peut avoir efface l'ecart, ou un autre
        // poste peut avoir enregistre une seconde facture sur la meme commande.
        var match = await BuildMatchAsync(invoice, ct);
        var now = DateTimeOffset.UtcNow;

        try
        {
            invoice.Approve(match.HasVariance, request.Justification, now, actor.UserName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Validation(exception.Message);
        }

        invoice.MarkUpdated(actor.UserName, now);

        await SaveAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "supplier_invoice.approved", Entity,
                invoice.Id.ToString(), actor.IpAddress,
                match.HasVariance ? $"{invoice.Reference} — approuvée avec écart" : invoice.Reference),
            ct);

        return ApplicationResult<SupplierInvoiceResponse>.Success(await MapAsync(invoice, ct));
    }

    public Task<ApplicationResult<SupplierInvoiceResponse>> RejectAsync(
        Guid invoiceId, CloseSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct) =>
        CloseAsync(invoiceId, (invoice, now) => invoice.Reject(request.Reason, now, actor.UserName),
            actor, "supplier_invoice.rejected", ct);

    public Task<ApplicationResult<SupplierInvoiceResponse>> CancelAsync(
        Guid invoiceId, CloseSupplierInvoiceRequest request, OperationContext actor, CancellationToken ct) =>
        CloseAsync(invoiceId, (invoice, now) => invoice.Cancel(request.Reason, now, actor.UserName),
            actor, "supplier_invoice.cancelled", ct);

    // ------------------------------------------------------------ Rapprochement

    /// <summary>
    /// Construit les trois voies : commande, reception, facturation.
    ///
    /// LA TROISIEME EST CUMULATIVE. On compare ce que TOUTES les factures vivantes ont facture sur
    /// une ligne de commande a ce qui y a ete recu - pas seulement celle-ci. Sans ce cumul, deux
    /// factures pourraient chacune tenir dans le recu et ensemble le depasser, ce qui est la facon
    /// la plus discrete de payer deux fois la meme marchandise.
    /// </summary>
    private async Task<ThreeWayMatch> BuildMatchAsync(SupplierInvoice invoice, CancellationToken ct)
    {
        var lines = await db.Set<SupplierInvoiceLine>().AsNoTracking()
            .Where(line => line.SupplierInvoiceId == invoice.Id)
            .OrderBy(line => line.LineNumber)
            .ToListAsync(ct);

        var order = invoice.PurchaseOrderId is { } orderId
            ? await db.Set<PurchaseOrder>().AsNoTracking()
                .Include(current => current.Lines)
                .SingleOrDefaultAsync(current => current.Id == orderId, ct)
            : null;

        var orderLines = order?.Lines.ToDictionary(line => line.Id)
            ?? new Dictionary<Guid, PurchaseOrderLine>();

        // Ce que les AUTRES factures vivantes ont deja facture, ligne de commande par ligne.
        var otherInvoiced = new Dictionary<Guid, decimal>();

        if (orderLines.Count > 0)
        {
            var liveStatuses = new[]
            {
                SupplierInvoiceStatus.Saisie, SupplierInvoiceStatus.Approuvee, SupplierInvoiceStatus.Rejetee
            };

            var rows = await db.Set<SupplierInvoiceLine>().AsNoTracking()
                .Where(line => line.PurchaseOrderLineId != null
                    && line.SupplierInvoiceId != invoice.Id
                    && orderLines.Keys.Contains(line.PurchaseOrderLineId!.Value))
                .Join(
                    db.Set<SupplierInvoice>().AsNoTracking().Where(other => liveStatuses.Contains(other.Status)),
                    line => line.SupplierInvoiceId,
                    other => other.Id,
                    (line, _) => new { LineId = line.PurchaseOrderLineId!.Value, line.Quantity })
                .ToListAsync(ct);

            otherInvoiced = rows
                .GroupBy(row => row.LineId)
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Quantity));
        }

        var matched = new List<MatchLine>();
        var findings = new List<string>();
        var covered = new HashSet<Guid>();

        foreach (var line in lines)
        {
            if (line.PurchaseOrderLineId is not { } orderLineId || !orderLines.TryGetValue(orderLineId, out var ordered))
            {
                // HORS COMMANDE N'EST PAS UN ECART. Un frais de port n'est pas de la
                // sur-facturation ; le compter comme tel noierait les vrais ecarts.
                matched.Add(new MatchLine(
                    line.LineNumber, line.Designation, null, null,
                    0m, 0m, line.Quantity, 0m,
                    0m, line.UnitPrice, 0m, 0m, 0m,
                    MatchLineStatus.HorsCommande,
                    "Hors commande — port, prestation ou remise : rien à rapprocher."));

                continue;
            }

            covered.Add(orderLineId);

            var already = otherInvoiced.GetValueOrDefault(orderLineId);
            var quantityVariance = decimal.Round(already + line.Quantity - ordered.QuantityReceived, 3);
            var priceVariance = decimal.Round(line.UnitPrice - ordered.UnitPrice, 2);
            var amountVariance = decimal.Round(priceVariance * line.Quantity, 2);

            var quantityOff = Math.Abs(quantityVariance) > RoundingTolerance;
            var priceOff = Math.Abs(priceVariance) > RoundingTolerance;

            var status = (quantityOff, priceOff) switch
            {
                (true, true) => MatchLineStatus.EcartQuantiteEtPrix,
                (true, false) => MatchLineStatus.EcartQuantite,
                (false, true) => MatchLineStatus.EcartPrix,
                _ => MatchLineStatus.Conforme
            };

            matched.Add(new MatchLine(
                line.LineNumber, line.Designation, orderLineId, ordered.ItemCode,
                ordered.Quantity, ordered.QuantityReceived, line.Quantity, already,
                ordered.UnitPrice, line.UnitPrice,
                quantityVariance, priceVariance, amountVariance,
                status,
                Describe(status, quantityVariance, priceVariance, already)));

            if (quantityVariance > RoundingTolerance)
            {
                findings.Add(
                    $"Ligne {line.LineNumber} — {Number(quantityVariance)} {ordered.ItemCode} facturé(s) de plus "
                    + $"qu'il n'en a été reçu"
                    + (already > 0 ? $" (dont {Number(already)} déjà facturé(s) sur une autre facture)." : "."));
            }
            else if (quantityVariance < -RoundingTolerance)
            {
                findings.Add(
                    $"Ligne {line.LineNumber} — {Number(-quantityVariance)} {ordered.ItemCode} reçu(s) "
                    + "et pas encore facturé(s) : une facture reste à venir.");
            }

            if (priceOff)
            {
                findings.Add(
                    $"Ligne {line.LineNumber} — prix unitaire {Money(line.UnitPrice)} au lieu de "
                    + $"{Money(ordered.UnitPrice)} commandé, soit {Money(amountVariance)} sur la ligne.");
            }
        }

        // Les lignes de la commande qu'aucune ligne de facture ne couvre : pour information, afin
        // qu'on voie ce qui manque plutot que de croire la facture complete.
        foreach (var ordered in orderLines.Values.Where(line => !covered.Contains(line.Id)))
        {
            matched.Add(new MatchLine(
                0, ordered.Designation, ordered.Id, ordered.ItemCode,
                ordered.Quantity, ordered.QuantityReceived, 0m,
                otherInvoiced.GetValueOrDefault(ordered.Id),
                ordered.UnitPrice, 0m, 0m, 0m, 0m,
                MatchLineStatus.NonFacturee,
                "Commandée, non facturée par cette facture."));
        }

        var linesTotal = decimal.Round(lines.Sum(line => line.LineTotalExclVat), 2);
        var headerVariance = decimal.Round(invoice.DeclaredTotalExclVat - linesTotal, 2);

        if (Math.Abs(headerVariance) > RoundingTolerance)
        {
            findings.Add(headerVariance > 0
                ? $"Le total déclaré dépasse la somme des lignes de {Money(headerVariance)} : "
                  + "une ligne manque, ou le total du papier est faux."
                : $"La somme des lignes dépasse le total déclaré de {Money(-headerVariance)} : "
                  + "vérifiez la saisie.");
        }

        var totalAmountVariance = decimal.Round(
            matched.Where(line => line.Status != MatchLineStatus.NonFacturee).Sum(line => line.AmountVariance), 2);

        return new ThreeWayMatch(
            invoice.Id,
            invoice.Reference,
            invoice.SupplierNumber,
            invoice.PurchaseOrderId,
            order?.Number,
            findings.Count > 0,
            invoice.DeclaredTotalExclVat,
            linesTotal,
            headerVariance,
            totalAmountVariance,
            matched.OrderBy(line => line.LineNumber == 0).ThenBy(line => line.LineNumber).ToList(),
            findings);
    }

    private static string Describe(
        MatchLineStatus status, decimal quantityVariance, decimal priceVariance, decimal already) => status switch
    {
        MatchLineStatus.Conforme => already > 0
            ? $"Conforme, en tenant compte de {Number(already)} déjà facturé(s) ailleurs."
            : "Commandé, reçu, facturé : les trois concordent.",
        MatchLineStatus.EcartQuantite => quantityVariance > 0
            ? $"{Number(quantityVariance)} de plus que le reçu."
            : $"{Number(-quantityVariance)} reçu(s) restent à facturer.",
        MatchLineStatus.EcartPrix => $"Prix unitaire écarté de {Money(priceVariance)}.",
        MatchLineStatus.EcartQuantiteEtPrix =>
            $"Quantité et prix écartés ({Number(quantityVariance)} ; {Money(priceVariance)}).",
        _ => string.Empty
    };

    private static string Number(decimal value) =>
        decimal.Round(value, 3).ToString("0.###", CultureInfo.CurrentCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.CurrentCulture);

    // ------------------------------------------------------------------ Interne

    private sealed record OrderCheck(string? Error, IReadOnlySet<Guid> LineIds);

    /// <summary>
    /// Verifie que la commande existe, qu'elle est dans l'unite, et rend ses identifiants de ligne
    /// - ceux auxquels une ligne de facture a le droit de se rattacher.
    /// </summary>
    private async Task<OrderCheck> ResolveOrderAsync(
        Guid? orderId, string unit, string supplierCode, CancellationToken ct)
    {
        if (orderId is not { } id)
        {
            return new OrderCheck(null, new HashSet<Guid>());
        }

        var order = await db.Set<PurchaseOrder>().AsNoTracking()
            .Include(current => current.Lines)
            .SingleOrDefaultAsync(current => current.Id == id, ct);

        if (order is null)
        {
            return new OrderCheck("Commande introuvable.", new HashSet<Guid>());
        }

        // UNE COMMANDE N'A PAS D'UNITE : ELLE A UN DEPOT, ET LE DEPOT A UNE UNITE. C'est par la
        // que passe le controle de perimetre de tout le module 12 ; le refaire autrement ici
        // ferait diverger deux definitions de la meme chose.
        var orderUnit = await db.Set<Warehouse>().AsNoTracking()
            .Where(warehouse => warehouse.Code == order.WarehouseCode)
            .Select(warehouse => warehouse.HotelUnitCode)
            .SingleOrDefaultAsync(ct);

        // UNE FACTURE NE SE RAPPROCHE PAS D'UNE COMMANDE D'UNE AUTRE UNITE. Le permettre ferait
        // imputer une depense a l'hotel qui ne l'a pas engagee.
        // DEPOT INCONNU : ON REFUSE PLUTOT QUE DE DEVINER. Sans magasin au referentiel, rien ne
        // dit a quelle unite imputer la depense - et une facture imputee au mauvais hotel fausse
        // son resultat sans que personne ne le voie passer.
        if (orderUnit is null)
        {
            return new OrderCheck(
                $"Le dépôt {order.WarehouseCode} de cette commande n'est pas au référentiel des "
                + "magasins : impossible de dire à quelle unité imputer la dépense.",
                new HashSet<Guid>());
        }

        if (!string.Equals(orderUnit, unit, StringComparison.Ordinal))
        {
            return new OrderCheck(
                $"La commande est livrée au dépôt {order.WarehouseCode} ({orderUnit}), "
                + $"la facture est saisie pour {unit}.",
                new HashSet<Guid>());
        }

        // NI D'UN AUTRE FOURNISSEUR. Rapprocher la facture de Sodexo de la commande de Metro
        // comparerait des prix qui n'ont rien a voir et signalerait des ecarts imaginaires.
        if (!string.Equals(order.SupplierCode, supplierCode, StringComparison.Ordinal))
        {
            return new OrderCheck(
                $"La commande est passée chez {order.SupplierCode}, la facture vient de {supplierCode}.",
                new HashSet<Guid>());
        }

        return new OrderCheck(null, order.Lines.Select(line => line.Id).ToHashSet());
    }

    /// <summary>
    /// Valide les lignes demandees. Rend le message d'erreur, ou null quand tout est bon.
    /// </summary>
    private static string? BuildLines(
        Guid invoiceId,
        IReadOnlyList<SupplierInvoiceLineRequest> requested,
        IReadOnlySet<Guid> allowedOrderLines)
    {
        var seen = new HashSet<Guid>();

        foreach (var line in requested)
        {
            if (line.PurchaseOrderLineId is not { } orderLineId)
            {
                continue;
            }

            if (!allowedOrderLines.Contains(orderLineId))
            {
                return "Une ligne se rattache à une ligne de commande qui n'appartient pas à la commande visée.";
            }

            // DEUX LIGNES SUR LA MEME LIGNE DE COMMANDE rendraient le rapprochement ambigu : sur
            // laquelle porterait l'ecart de prix ? Le refus est plus clair que l'agregation.
            if (!seen.Add(orderLineId))
            {
                return "Deux lignes de la facture visent la même ligne de commande : regroupez-les.";
            }
        }

        try
        {
            _ = MaterialiseLines(invoiceId, requested).ToList();
        }
        catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
        {
            return exception.Message;
        }

        return null;
    }

    private static IEnumerable<SupplierInvoiceLine> MaterialiseLines(
        Guid invoiceId, IReadOnlyList<SupplierInvoiceLineRequest> requested) =>
        requested.Select((line, index) => new SupplierInvoiceLine(
            invoiceId, index + 1, line.PurchaseOrderLineId,
            line.Designation, line.Quantity, line.UnitPrice, line.VatRate));

    private async Task<string> NextReferenceAsync(CancellationToken ct)
    {
        var prefix = $"FRN-{DateTime.UtcNow.Year.ToString(CultureInfo.InvariantCulture)}-";
        var count = await db.Set<SupplierInvoice>().CountAsync(invoice => invoice.Reference.StartsWith(prefix), ct);

        return prefix + (count + 1).ToString("D4", CultureInfo.InvariantCulture);
    }

    private async Task<ApplicationResult<SupplierInvoiceResponse>> CloseAsync(
        Guid invoiceId,
        Action<SupplierInvoice, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var invoice = await Invoices().SingleOrDefaultAsync(current => current.Id == invoiceId, ct);

        if (invoice is null)
        {
            return ApplicationResult<SupplierInvoiceResponse>.NotFound("Facture inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            change(invoice, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SupplierInvoiceResponse>.Validation(exception.Message);
        }

        invoice.MarkUpdated(actor.UserName, now);

        await SaveAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity,
                invoice.Id.ToString(), actor.IpAddress, invoice.Reference),
            ct);

        return ApplicationResult<SupplierInvoiceResponse>.Success(await MapAsync(invoice, ct));
    }

    private async Task SaveAsync(AuditLogEntry entry, CancellationToken ct)
    {
        var ambient = db.Database.CurrentTransaction;
        await using var transaction = ambient is null ? await db.Database.BeginTransactionAsync(ct) : null;

        await db.SaveChangesAsync(ct);
        await audit.WriteAsync(entry, ct);

        if (transaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    private async Task<SupplierInvoiceResponse> MapAsync(SupplierInvoice invoice, CancellationToken ct)
    {
        var today = Today;
        var match = await BuildMatchAsync(invoice, ct);

        var orderNumber = invoice.PurchaseOrderId is { } orderId
            ? await db.Set<PurchaseOrder>().AsNoTracking()
                .Where(order => order.Id == orderId)
                .Select(order => order.Number)
                .SingleOrDefaultAsync(ct)
            : null;

        return new SupplierInvoiceResponse(
            invoice.Id,
            invoice.Reference,
            invoice.HotelUnitCode,
            invoice.SupplierCode,
            invoice.SupplierNumber,
            invoice.PurchaseOrderId,
            orderNumber,
            invoice.InvoiceDate,
            invoice.DueDate,
            invoice.DaysToDue(today),
            invoice.IsOverdue(today),
            invoice.DeclaredTotalExclVat,
            invoice.DeclaredVatAmount,
            invoice.DeclaredTotalInclVat,
            invoice.Status,
            invoice.ReceivedAt,
            invoice.ReceivedBy,
            invoice.ApprovedAt,
            invoice.ApprovedBy,
            invoice.ApprovedWithVariance,
            invoice.VarianceJustification,
            invoice.ClosedAt,
            invoice.ClosedBy,
            invoice.ClosureReason,
            match.Lines.Count(line => line.Status != MatchLineStatus.NonFacturee),
            match.HasVariance);
    }
}
