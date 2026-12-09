using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Domain.Purchasing;
using RaqmiSystem.Domain.Treasury;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Accounting;

/// <summary>
/// Ecritures automatiques : une piece d'exploitation, une ecriture, une seule fois.
///
/// IL PASSE PAR <see cref="IAccountingService"/>, COMME L'ALIMENTATION DU LOT 5. Periode close,
/// compte inconnu au plan, journal inactif : la comptabilite refuse ici exactement comme elle
/// refuserait une saisie manuelle. Il n'y a pas de seconde porte d'entree dans les livres.
///
/// L'IDEMPOTENCE TIENT EN BASE. La creation de l'ecriture et celle du lien piece -> ecriture
/// partagent une transaction ; l'index unique filtre sur les liens ouverts fait echouer le second
/// de deux passages concurrents, dont la transaction - ecriture comprise - est alors annulee.
///
/// ORDRE D'UN PASSAGE : d'abord clore ce qui doit l'etre (piece annulee, brouillon abandonne),
/// ensuite generer. Un brouillon abandonne a la main redevient ainsi generable dans le meme passage.
/// </summary>
public sealed class AutomaticPostingService(
    RaqmiDbContext db,
    IAccountingService accounting,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IAutomaticPostingService
{
    private const string Entity = "accounting_auto_posting";

    /// <summary>Plafond par type et par passage : un premier passage sur un gros historique se fait en plusieurs fois.</summary>
    private const int BatchSize = 500;

    private static readonly InvoiceStatus[] SalesStatuses = [InvoiceStatus.Issued, InvoiceStatus.Paid, InvoiceStatus.Credited];

    // ------------------------------------------------------------------ Reglages

    public async Task<ApplicationResult<IReadOnlyList<AutomaticPostingSettingsResponse>>> GetSettingsAsync(CancellationToken ct)
    {
        var rows = await db.Set<AutomaticPostingSettings>().AsNoTracking()
            .OrderBy(row => row.HotelUnitCode ?? string.Empty)
            .ToListAsync(ct);

        var scope = currentScope.Scope;

        return ApplicationResult<IReadOnlyList<AutomaticPostingSettingsResponse>>.Success(
            rows.Where(row => row.HotelUnitCode is null || scope.Allows(row.HotelUnitCode)).Select(Map).ToList());
    }

    public async Task<ApplicationResult<AutomaticPostingSettingsResponse>> SaveSettingsAsync(
        SaveAutomaticPostingSettingsRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = string.IsNullOrWhiteSpace(request.HotelUnitCode) ? null : request.HotelUnitCode.Trim().ToUpperInvariant();

        if (unit is not null)
        {
            if (!currentScope.Scope.Allows(unit)
                || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
            {
                return ApplicationResult<AutomaticPostingSettingsResponse>.NotFound("Unité inaccessible.");
            }
        }
        else if (!currentScope.Scope.IsGlobal)
        {
            // Les reglages du GROUPE engagent toutes les unites : un profil restreint n'en decide pas.
            return ApplicationResult<AutomaticPostingSettingsResponse>.NotFound(
                "Les réglages par défaut du groupe ne se modifient qu'avec un périmètre global.");
        }

        var values = new AutomaticPostingSettingsValues(
            request.IsEnabled,
            request.StartsOn,
            request.PostImmediately,
            request.CashJournalCode,
            request.BankJournalCode,
            request.CashAccountCode,
            request.CardAccountCode,
            request.ChequeAccountCode,
            request.TransferAccountCode,
            request.UnallocatedReceiptAccountCode,
            request.PurchaseJournalCode,
            request.SupplierAccountCode,
            request.PurchaseExpenseAccountCode,
            request.PurchaseVatAccountCode,
            request.StampDutyAccountCode);

        var settings = await db.Set<AutomaticPostingSettings>()
            .SingleOrDefaultAsync(current => current.HotelUnitCode == unit, ct);

        try
        {
            if (settings is null)
            {
                settings = new AutomaticPostingSettings(unit, values);
                settings.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
                db.Add(settings);
            }
            else
            {
                settings.Update(values);
                settings.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
            }
        }
        catch (ArgumentException exception)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AutomaticPostingSettingsResponse>.Validation(exception.Message);
        }

        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, "accounting.auto_posting.settings_saved", Entity,
                settings.Id.ToString(), actor.IpAddress,
                JsonSerializer.Serialize(new { settings.HotelUnitCode, settings.IsEnabled, settings.StartsOn, settings.PostImmediately })),
            ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<AutomaticPostingSettingsResponse>.Conflict(
                "Ces réglages viennent d'être créés par un autre poste. Actualisez.");
        }

        return ApplicationResult<AutomaticPostingSettingsResponse>.Success(Map(settings));
    }

    // -------------------------------------------------------------- Consultation

    public async Task<ApplicationResult<IReadOnlyList<PendingPostingResponse>>> GetPendingAsync(
        string? hotelUnitCode,
        CancellationToken ct)
    {
        var unit = NormaliseUnit(hotelUnitCode);

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<IReadOnlyList<PendingPostingResponse>>.NotFound("Unité inaccessible.");
        }

        var context = await LoadContextAsync(ct);
        var candidates = await CollectCandidatesAsync(context, currentScope.Scope, unit, ct);

        return ApplicationResult<IReadOnlyList<PendingPostingResponse>>.Success(candidates
            .OrderBy(candidate => candidate.SourceDate)
            .ThenBy(candidate => candidate.SourceType)
            .ThenBy(candidate => candidate.SourceNumber, StringComparer.Ordinal)
            .Select(candidate => new PendingPostingResponse(
                candidate.SourceType,
                candidate.SourceId,
                candidate.SourceNumber,
                candidate.HotelUnitCode,
                candidate.SourceDate,
                candidate.Amount,
                candidate.Draft.JournalCode,
                candidate.Draft.Lines.Select(line => new PostingLinePreview(line.AccountCode, line.Label, line.Debit, line.Credit)).ToList(),
                candidate.Blocking))
            .ToList());
    }

    public async Task<ApplicationResult<IReadOnlyList<AutomaticPostingResponse>>> GetPostingsAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        CancellationToken ct)
    {
        var unit = NormaliseUnit(hotelUnitCode);
        var scope = currentScope.Scope;

        if (unit is not null && !scope.Allows(unit))
        {
            return ApplicationResult<IReadOnlyList<AutomaticPostingResponse>>.NotFound("Unité inaccessible.");
        }

        var query = db.Set<AutomaticPosting>().AsNoTracking()
            .Where(row => row.SourceDate >= from && row.SourceDate <= to);

        if (unit is not null)
        {
            query = query.Where(row => row.HotelUnitCode == unit);
        }
        else if (!scope.IsGlobal)
        {
            var allowed = scope.AllowedUnitCodes.ToArray();
            query = query.Where(row => allowed.Contains(row.HotelUnitCode));
        }

        var rows = await query
            .OrderByDescending(row => row.SourceDate)
            .ThenBy(row => row.SourceType)
            .ThenBy(row => row.SourceNumber)
            .Take(1000)
            .ToListAsync(ct);

        var ids = rows.Select(row => row.JournalEntryId).Distinct().ToArray();
        var entries = (await db.Set<JournalEntry>().AsNoTracking()
                .Where(entry => ids.Contains(entry.Id))
                .Select(entry => new { entry.Id, entry.DocumentNumber, entry.Status })
                .ToListAsync(ct))
            .ToDictionary(entry => entry.Id);

        return ApplicationResult<IReadOnlyList<AutomaticPostingResponse>>.Success(rows
            .Select(row => entries.TryGetValue(row.JournalEntryId, out var entry)
                ? Map(row, entry.DocumentNumber, entry.Status.ToString())
                : Map(row, null, null))
            .ToList());
    }

    // ------------------------------------------------------------------ Passage

    public async Task<ApplicationResult<AutomaticPostingRunResponse>> RunAsync(
        string? hotelUnitCode,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = NormaliseUnit(hotelUnitCode);

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<AutomaticPostingRunResponse>.NotFound("Unité inaccessible.");
        }

        return ApplicationResult<AutomaticPostingRunResponse>.Success(
            await RunCoreAsync(currentScope.Scope, unit, actor, ct));
    }

    public Task<AutomaticPostingRunResponse> RunForAllUnitsAsync(OperationContext actor, CancellationToken ct) =>
        RunCoreAsync(UnitScope.Global, null, actor, ct);

    private async Task<AutomaticPostingRunResponse> RunCoreAsync(
        IUnitScope scope,
        string? unit,
        OperationContext actor,
        CancellationToken ct)
    {
        var report = new RunReport();

        await CloseObsoleteAsync(scope, unit, actor, report, ct);

        var context = await LoadContextAsync(ct);
        var candidates = await CollectCandidatesAsync(context, scope, unit, ct);

        foreach (var candidate in candidates.OrderBy(candidate => candidate.SourceDate).ThenBy(candidate => candidate.SourceType))
        {
            if (candidate.Blocking.Count > 0)
            {
                report.Pending++;
                continue;
            }

            await GenerateAsync(candidate, actor, report, ct);
        }

        if (report.HasChanges)
        {
            db.ChangeTracker.Clear();
            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "accounting.auto_posting.run", Entity, unit ?? "*",
                    actor.IpAddress,
                    JsonSerializer.Serialize(new
                    {
                        report.Generated, report.Posted, report.DraftsCancelled, report.Reversed, report.Abandoned, report.Pending
                    })),
                ct);
            await db.SaveChangesAsync(ct);
        }

        return new AutomaticPostingRunResponse(
            report.Generated, report.Posted, report.DraftsCancelled, report.Reversed, report.Abandoned, report.Pending,
            report.Problems);
    }

    /// <summary>
    /// Ecrit l'ecriture et son lien dans UNE transaction. Un passage concurrent qui a deja porte la
    /// piece fait echouer l'index unique : tout est annule, ecriture comprise, et rien n'est double.
    /// </summary>
    private async Task GenerateAsync(Candidate candidate, OperationContext actor, RunReport report, CancellationToken ct)
    {
        Guid entryId;

        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            var created = await accounting.CreateEntryAsync(
                new CreateJournalEntryRequest(
                    candidate.SourceDate,
                    candidate.Draft.JournalCode!,
                    Truncate(candidate.EntryLabel, JournalEntry.MaxLabelLength),
                    Truncate(candidate.Reference, JournalEntry.MaxReferenceLength),
                    candidate.Draft.Lines
                        .Select(line => new JournalEntryLineRequest(
                            line.AccountCode, Truncate(line.Label, JournalEntryLine.MaxLabelLength), line.Debit, line.Credit))
                        .ToList()),
                actor,
                ct);

            if (!created.Succeeded)
            {
                await transaction.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                report.Problem(candidate, created.Error ?? "la comptabilité a refusé l'écriture");
                return;
            }

            entryId = created.Value!.Id;

            var link = new AutomaticPosting(
                candidate.SourceType,
                candidate.SourceId,
                Truncate(candidate.SourceNumber, AutomaticPosting.SourceNumberMaxLength),
                candidate.HotelUnitCode,
                candidate.SourceDate,
                candidate.Amount,
                entryId,
                DateTimeOffset.UtcNow,
                actor.UserName);

            link.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
            db.Add(link);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            // Un autre passage vient de porter la meme piece : c'est le cas que l'index ferme.
            db.ChangeTracker.Clear();
            return;
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            report.Problem(candidate, "passage concurrent, la pièce sera reprise au suivant");
            return;
        }

        report.Generated++;
        db.ChangeTracker.Clear();

        if (!candidate.PostImmediately)
        {
            return;
        }

        var posted = await accounting.PostEntryAsync(entryId, actor, ct);
        db.ChangeTracker.Clear();

        if (posted.Succeeded)
        {
            report.Posted++;
        }
        else
        {
            // L'ecriture existe et reste en brouillon : la piece n'est PAS a regenerer.
            report.Problem(candidate, "écriture créée mais laissée en brouillon : " + (posted.Error ?? "comptabilisation refusée"));
        }
    }

    // ------------------------------------------------------------------ Cloture

    /// <summary>
    /// Clot les liens dont la piece n'existe plus comme piece comptable (encaissement annule,
    /// facture revenue a un etat non comptable), puis ceux dont le brouillon a ete abandonne a la
    /// main. Le premier cas annule le brouillon ou contre-passe l'ecriture ; le second ne touche a
    /// rien en comptabilite, il libere seulement la piece pour une nouvelle generation.
    /// </summary>
    private async Task CloseObsoleteAsync(IUnitScope scope, string? unit, OperationContext actor, RunReport report, CancellationToken ct)
    {
        var open = ScopeFilter(db.Set<AutomaticPosting>().AsNoTracking().Where(row => row.Closure == null), scope, unit);

        var obsolete = await open
            .Where(row =>
                (row.SourceType == AutomaticPostingSource.SalesInvoice
                    && !db.Set<Invoice>().Any(invoice => invoice.Id == row.SourceId && SalesStatuses.Contains(invoice.Status)))
                || (row.SourceType == AutomaticPostingSource.CreditNote
                    && !db.Set<CreditNote>().Any(note => note.Id == row.SourceId))
                || (row.SourceType == AutomaticPostingSource.CashReceipt
                    && !db.Set<CashReceipt>().Any(receipt => receipt.Id == row.SourceId && receipt.Status == ReceiptStatus.Confirmed))
                || (row.SourceType == AutomaticPostingSource.SupplierInvoice
                    && !db.Set<SupplierInvoice>().Any(invoice => invoice.Id == row.SourceId && invoice.Status == SupplierInvoiceStatus.Approuvee)))
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var row in obsolete)
        {
            await CloseForCancelledSourceAsync(row, actor, report, ct);
        }

        var abandoned = await open
            .Where(row => db.Set<JournalEntry>().Any(entry => entry.Id == row.JournalEntryId && entry.Status == EntryStatus.Cancelled))
            .Take(BatchSize)
            .ToListAsync(ct);

        foreach (var row in abandoned)
        {
            await CloseLinkAsync(row.Id, AutomaticPostingClosure.AbandonedInAccounting, null, actor, ct);
            report.Abandoned++;
        }
    }

    private async Task CloseForCancelledSourceAsync(AutomaticPosting row, OperationContext actor, RunReport report, CancellationToken ct)
    {
        var entry = await db.Set<JournalEntry>().AsNoTracking()
            .SingleOrDefaultAsync(current => current.Id == row.JournalEntryId, ct);

        var label = $"{Describe(row.SourceType)} {row.SourceNumber}";

        if (entry is null || entry.Status == EntryStatus.Cancelled)
        {
            // Deja annule (a la main, ou par un passage interrompu) : il ne reste qu'a le constater.
            await CloseLinkAsync(row.Id, AutomaticPostingClosure.DraftCancelled, null, actor, ct);
            report.DraftsCancelled++;
            return;
        }

        if (entry.Status == EntryStatus.Draft)
        {
            var cancelled = await accounting.CancelEntryAsync(
                entry.Id, new CancelJournalEntryRequest($"Pièce annulée : {label}"), actor, ct);
            db.ChangeTracker.Clear();

            if (!cancelled.Succeeded)
            {
                report.Problems.Add($"{label} : brouillon non annulé - {cancelled.Error}");
                return;
            }

            await CloseLinkAsync(row.Id, AutomaticPostingClosure.DraftCancelled, null, actor, ct);
            report.DraftsCancelled++;
            return;
        }

        // Comptabilisee : on ne touche pas a l'ecriture, on la contre-passe, a la date de
        // l'annulation de la piece (jamais avant l'ecriture d'origine).
        var cancelledOn = await SourceCancellationDateAsync(row, ct);
        var reversalDate = cancelledOn > entry.EntryDate ? cancelledOn : entry.EntryDate;

        Guid reversalId;

        if (entry.ReversedByEntryId is Guid already)
        {
            reversalId = already;
        }
        else
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            var reversed = await accounting.ReverseEntryAsync(
                entry.Id,
                new ReverseJournalEntryRequest(reversalDate, Truncate($"ANNUL:{entry.Reference ?? label}", JournalEntry.MaxReferenceLength)),
                actor,
                ct);

            if (!reversed.Succeeded)
            {
                await transaction.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                report.Problems.Add($"{label} : contre-passation refusée - {reversed.Error}");
                return;
            }

            reversalId = reversed.Value!.Id;

            var link = await db.Set<AutomaticPosting>().SingleAsync(current => current.Id == row.Id, ct);
            link.Close(AutomaticPostingClosure.Reversed, reversalId, DateTimeOffset.UtcNow, actor.UserName);
            link.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            db.ChangeTracker.Clear();
            report.Reversed++;
            return;
        }

        await CloseLinkAsync(row.Id, AutomaticPostingClosure.Reversed, reversalId, actor, ct);
        report.Reversed++;
    }

    private async Task CloseLinkAsync(Guid id, AutomaticPostingClosure closure, Guid? reversalId, OperationContext actor, CancellationToken ct)
    {
        var link = await db.Set<AutomaticPosting>().SingleAsync(current => current.Id == id, ct);

        if (!link.IsOpen)
        {
            return;
        }

        link.Close(closure, reversalId, DateTimeOffset.UtcNow, actor.UserName);
        link.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private async Task<DateOnly> SourceCancellationDateAsync(AutomaticPosting row, CancellationToken ct)
    {
        DateTimeOffset? cancelledAt = row.SourceType switch
        {
            AutomaticPostingSource.CashReceipt => await db.Set<CashReceipt>().AsNoTracking()
                .Where(receipt => receipt.Id == row.SourceId).Select(receipt => receipt.CancelledAt).SingleOrDefaultAsync(ct),
            AutomaticPostingSource.SalesInvoice => await db.Set<Invoice>().AsNoTracking()
                .Where(invoice => invoice.Id == row.SourceId).Select(invoice => invoice.CancelledAt).SingleOrDefaultAsync(ct),
            AutomaticPostingSource.SupplierInvoice => await db.Set<SupplierInvoice>().AsNoTracking()
                .Where(invoice => invoice.Id == row.SourceId).Select(invoice => invoice.ClosedAt).SingleOrDefaultAsync(ct),
            _ => null
        };

        return BusinessClock.DateOf(cancelledAt ?? DateTimeOffset.UtcNow);
    }

    // ------------------------------------------------------------ Pieces a porter

    private sealed record PostingContext(
        IReadOnlyList<AutomaticPostingSettings> Settings,
        IReadOnlyList<SalesPostingScheme> Schemes,
        IReadOnlyList<AccountingPeriod> Periods)
    {
        /// <summary>Reglages de l'unite, sinon ceux du groupe - et seulement s'ils sont actives.</summary>
        public AutomaticPostingSettings? EnabledFor(string unit)
        {
            var settings = Settings.FirstOrDefault(row => row.HotelUnitCode == unit)
                ?? Settings.FirstOrDefault(row => row.HotelUnitCode is null);

            return settings is { IsEnabled: true } ? settings : null;
        }

        public SalesPostingScheme? SchemeFor(string unit) =>
            Schemes.FirstOrDefault(row => row.IsActive && row.HotelUnitCode == unit)
            ?? Schemes.FirstOrDefault(row => row.IsActive && row.HotelUnitCode is null);

        public string? PeriodProblem(DateOnly date)
        {
            var period = Periods.FirstOrDefault(row => date >= row.StartsOn && date <= row.EndsOn);

            if (period is null)
            {
                return $"aucune période comptable ne couvre le {date:dd/MM/yyyy}";
            }

            return period.Status == AccountingPeriodStatus.Closed
                ? $"la période comptable du {date:dd/MM/yyyy} est close"
                : null;
        }

        public DateOnly? EarliestStart => Settings.Where(row => row.IsEnabled).Select(row => (DateOnly?)row.StartsOn).Min();
    }

    private sealed record Candidate(
        AutomaticPostingSource SourceType,
        Guid SourceId,
        string SourceNumber,
        string HotelUnitCode,
        DateOnly SourceDate,
        decimal Amount,
        string EntryLabel,
        string Reference,
        PostingDraft Draft,
        bool PostImmediately,
        IReadOnlyList<string> Blocking);

    private async Task<PostingContext> LoadContextAsync(CancellationToken ct) => new(
        await db.Set<AutomaticPostingSettings>().AsNoTracking().ToListAsync(ct),
        await db.Set<SalesPostingScheme>().AsNoTracking().ToListAsync(ct),
        await db.AccountingPeriods.AsNoTracking().ToListAsync(ct));

    /// <summary>
    /// Les pieces sans lien ouvert, dans le perimetre, datees du depart des reglages ou apres.
    /// Les regles sont appliquees ici une fois : l'apercu et la generation lisent le meme resultat.
    /// </summary>
    private async Task<List<Candidate>> CollectCandidatesAsync(
        PostingContext context,
        IUnitScope scope,
        string? unit,
        CancellationToken ct)
    {
        var candidates = new List<Candidate>();

        if (context.EarliestStart is not DateOnly start)
        {
            return candidates;
        }

        var allowed = scope.IsGlobal ? null : scope.AllowedUnitCodes.ToArray();
        var open = db.Set<AutomaticPosting>().Where(row => row.Closure == null);

        // ---- Factures de vente
        var invoicesQuery = db.Set<Invoice>().AsNoTracking().Include(invoice => invoice.Lines)
            .Where(invoice => SalesStatuses.Contains(invoice.Status) && invoice.InvoiceDate >= start
                && !open.Any(row => row.SourceType == AutomaticPostingSource.SalesInvoice && row.SourceId == invoice.Id));
        invoicesQuery = unit is not null
            ? invoicesQuery.Where(invoice => invoice.HotelUnitCode == unit)
            : allowed is null ? invoicesQuery : invoicesQuery.Where(invoice => allowed.Contains(invoice.HotelUnitCode));

        var invoices = await invoicesQuery.OrderBy(invoice => invoice.InvoiceDate).ThenBy(invoice => invoice.Number)
            .Take(BatchSize).ToListAsync(ct);

        // Une journee deja portee par la centralisation du lot 5 ne se porte pas une seconde fois
        // piece a piece : le chiffre d'affaires serait compte deux fois.
        var invoiceUnits = invoices.Select(invoice => invoice.HotelUnitCode).Distinct().ToArray();
        var centralised = new HashSet<(string Unit, DateOnly Date)>();

        if (invoiceUnits.Length > 0)
        {
            var days = await db.Set<SalesCentralisation>().AsNoTracking()
                .Where(row => invoiceUnits.Contains(row.HotelUnitCode) && row.BusinessDate >= start)
                .Select(row => new { row.HotelUnitCode, row.BusinessDate })
                .ToListAsync(ct);

            centralised.UnionWith(days.Select(row => (row.HotelUnitCode, row.BusinessDate)));
        }

        foreach (var invoice in invoices)
        {
            var settings = context.EnabledFor(invoice.HotelUnitCode);

            if (settings is null || invoice.InvoiceDate < settings.StartsOn
                || centralised.Contains((invoice.HotelUnitCode, invoice.InvoiceDate)))
            {
                continue;
            }

            var number = invoice.Number ?? invoice.Id.ToString("N")[..8];
            var party = invoice.CustomerNameSnapshot ?? invoice.CustomerCode;
            var label = $"Facture {number} - {party}";
            var draft = AutomaticPostingRules.Sales(
                context.SchemeFor(invoice.HotelUnitCode),
                label,
                invoice.TotalInclVat,
                Breakdown(invoice.Lines.Select(line => (line.VatRate, line.LineTotalExclVat, line.VatAmount))),
                isCreditNote: false);

            candidates.Add(Build(AutomaticPostingSource.SalesInvoice, invoice.Id, number, invoice.HotelUnitCode,
                invoice.InvoiceDate, invoice.TotalInclVat, label, $"AUTO:FAC:{number}", draft, settings, context));
        }

        // ---- Avoirs
        var notesQuery = db.Set<CreditNote>().AsNoTracking().Include(note => note.Lines)
            .Where(note => note.CreditNoteDate >= start
                && !open.Any(row => row.SourceType == AutomaticPostingSource.CreditNote && row.SourceId == note.Id));
        notesQuery = unit is not null
            ? notesQuery.Where(note => note.HotelUnitCode == unit)
            : allowed is null ? notesQuery : notesQuery.Where(note => allowed.Contains(note.HotelUnitCode));

        var notes = await notesQuery.OrderBy(note => note.CreditNoteDate).ThenBy(note => note.Number).Take(BatchSize).ToListAsync(ct);

        // Un avoir qui contre-passe un droit de timbre ne le REND au client que si ce droit avait
        // deja ete encaisse (reglement en especes confirme avant l'avoir). Avant le reglement, le
        // droit n'a jamais touche le compte d'Etat : l'avoir diminue seulement ce qui sera percu.
        var stampedInvoiceIds = notes.Where(note => note.StampDutyAmount > 0m).Select(note => note.OriginalInvoiceId).Distinct().ToArray();
        var cashSettlements = (await db.Set<Invoice>().AsNoTracking()
            .Where(invoice => stampedInvoiceIds.Contains(invoice.Id) && invoice.CashReceiptId != null)
            .Join(db.Set<CashReceipt>().AsNoTracking().Where(receipt => receipt.Status == ReceiptStatus.Confirmed && receipt.Method == PaymentMethod.Cash),
                invoice => invoice.CashReceiptId, receipt => (Guid?)receipt.Id,
                (invoice, receipt) => new { InvoiceId = invoice.Id, receipt.ConfirmedAt, receipt.CreatedAt })
            .ToListAsync(ct))
            .ToDictionary(row => row.InvoiceId, row => row.ConfirmedAt ?? row.CreatedAt);

        foreach (var note in notes)
        {
            var settings = context.EnabledFor(note.HotelUnitCode);

            if (settings is null || note.CreditNoteDate < settings.StartsOn)
            {
                continue;
            }

            var label = $"Avoir {note.Number} sur {note.OriginalInvoiceNumber} - {note.CustomerNameSnapshot}";
            var draft = AutomaticPostingRules.Sales(
                context.SchemeFor(note.HotelUnitCode),
                label,
                note.TotalInclVat,
                Breakdown(note.Lines.Select(line => (line.VatRate, line.LineTotalExclVat, line.VatAmount))),
                isCreditNote: true,
                stampDutyRefund: note.StampDutyAmount > 0m
                    && cashSettlements.TryGetValue(note.OriginalInvoiceId, out var settledAt) && settledAt <= note.IssuedAt
                    ? note.StampDutyAmount
                    : 0m,
                stampDutyAccountCode: settings.StampDutyAccountCode);

            candidates.Add(Build(AutomaticPostingSource.CreditNote, note.Id, note.Number, note.HotelUnitCode,
                note.CreditNoteDate, note.TotalInclVat, label, $"AUTO:AV:{note.Number}", draft, settings, context));
        }

        // ---- Encaissements
        var receiptsQuery = db.Set<CashReceipt>().AsNoTracking()
            .Where(receipt => receipt.Status == ReceiptStatus.Confirmed && receipt.ReceiptDate >= start
                && !open.Any(row => row.SourceType == AutomaticPostingSource.CashReceipt && row.SourceId == receipt.Id));
        receiptsQuery = unit is not null
            ? receiptsQuery.Where(receipt => receipt.HotelUnitCode == unit)
            : allowed is null ? receiptsQuery : receiptsQuery.Where(receipt => allowed.Contains(receipt.HotelUnitCode));

        var receipts = await receiptsQuery.OrderBy(receipt => receipt.ReceiptDate).Take(BatchSize).ToListAsync(ct);
        var receiptIds = receipts.Select(receipt => receipt.Id).ToArray();

        // La facture que l'encaissement solde, s'il en solde une : c'est elle qui dit que la
        // contrepartie est le compte client, et elle donne le numero a citer pour le lettrage.
        var settledInvoices = await db.Set<Invoice>().AsNoTracking()
            .Where(invoice => invoice.CashReceiptId != null && receiptIds.Contains(invoice.CashReceiptId.Value))
            .Select(invoice => new { ReceiptId = invoice.CashReceiptId!.Value, InvoiceId = invoice.Id, invoice.TotalInclVat, invoice.Number, invoice.CustomerNameSnapshot, invoice.CustomerCode })
            .ToListAsync(ct);

        // Droit de timbre (P1-3) : un reglement en especes encaisse le reste du PLUS le droit. Le
        // reste du impute a la facture = TTC moins les avoirs emis AVANT l'encaissement ; le
        // surplus encaisse est le droit, dû a l'Etat et non au client.
        var settledInvoiceIds = settledInvoices.Select(invoice => invoice.InvoiceId).ToArray();
        var notesOfSettled = (await db.Set<CreditNote>().AsNoTracking()
            .Where(note => settledInvoiceIds.Contains(note.OriginalInvoiceId))
            .Select(note => new { note.OriginalInvoiceId, note.TotalInclVat, note.IssuedAt })
            .ToListAsync(ct))
            .ToLookup(note => note.OriginalInvoiceId);

        foreach (var receipt in receipts)
        {
            var settings = context.EnabledFor(receipt.HotelUnitCode);

            if (settings is null || receipt.ReceiptDate < settings.StartsOn)
            {
                continue;
            }

            var number = "ENC-" + receipt.Id.ToString("N")[..8].ToUpperInvariant();
            var settled = settledInvoices.FirstOrDefault(invoice => invoice.ReceiptId == receipt.Id);
            var method = AutomaticPostingRules.MethodLabel(receipt.Method);
            string label;
            string? counterpart;
            string missing;

            if (settled is not null)
            {
                label = $"Encaissement {method} facture {settled.Number} - {settled.CustomerNameSnapshot ?? settled.CustomerCode}";
                counterpart = context.SchemeFor(receipt.HotelUnitCode)?.CustomerAccountCode;
                missing = "aucun schéma des ventes : le compte client à créditer est inconnu";
            }
            else
            {
                label = $"Encaissement {method} non rattaché à une facture";
                counterpart = settings.UnallocatedReceiptAccountCode;
                missing = "encaissement sans facture et compte d'attente des encaissements non renseigné";
            }

            if (!string.IsNullOrWhiteSpace(receipt.Reference))
            {
                label += $" (réf. {receipt.Reference})";
            }

            var stampDuty = 0m;

            if (settled is not null && receipt.Method == PaymentMethod.Cash)
            {
                var settledAt = receipt.ConfirmedAt ?? receipt.CreatedAt;
                var imputed = settled.TotalInclVat - notesOfSettled[settled.InvoiceId]
                    .Where(note => note.IssuedAt <= settledAt).Sum(note => note.TotalInclVat);
                stampDuty = Math.Max(0m, receipt.Amount - imputed);
            }

            var draft = AutomaticPostingRules.Receipt(settings, receipt.Method, receipt.Amount, label, counterpart, missing, stampDuty);

            candidates.Add(Build(AutomaticPostingSource.CashReceipt, receipt.Id, number, receipt.HotelUnitCode,
                receipt.ReceiptDate, receipt.Amount, label, $"AUTO:{number}", draft, settings, context));
        }

        // ---- Factures fournisseurs
        var purchasesQuery = db.Set<SupplierInvoice>().AsNoTracking()
            .Where(invoice => invoice.Status == SupplierInvoiceStatus.Approuvee && invoice.InvoiceDate >= start
                && !open.Any(row => row.SourceType == AutomaticPostingSource.SupplierInvoice && row.SourceId == invoice.Id));
        purchasesQuery = unit is not null
            ? purchasesQuery.Where(invoice => invoice.HotelUnitCode == unit)
            : allowed is null ? purchasesQuery : purchasesQuery.Where(invoice => allowed.Contains(invoice.HotelUnitCode));

        foreach (var invoice in await purchasesQuery.OrderBy(invoice => invoice.InvoiceDate).ThenBy(invoice => invoice.Reference).Take(BatchSize).ToListAsync(ct))
        {
            var settings = context.EnabledFor(invoice.HotelUnitCode);

            if (settings is null || invoice.InvoiceDate < settings.StartsOn)
            {
                continue;
            }

            var label = $"Facture fournisseur {invoice.SupplierNumber} - {invoice.SupplierCode} ({invoice.Reference})";
            var draft = AutomaticPostingRules.Purchase(settings, label, invoice.DeclaredTotalExclVat, invoice.DeclaredVatAmount);

            candidates.Add(Build(AutomaticPostingSource.SupplierInvoice, invoice.Id, invoice.Reference, invoice.HotelUnitCode,
                invoice.InvoiceDate, invoice.DeclaredTotalInclVat, label, $"AUTO:FF:{invoice.Reference}", draft, settings, context));
        }

        return candidates;
    }

    private static Candidate Build(
        AutomaticPostingSource type,
        Guid id,
        string number,
        string unit,
        DateOnly date,
        decimal amount,
        string label,
        string reference,
        PostingDraft draft,
        AutomaticPostingSettings settings,
        PostingContext context)
    {
        var blocking = draft.Blocking.ToList();

        if (context.PeriodProblem(date) is string period)
        {
            blocking.Add(period);
        }

        if (string.IsNullOrWhiteSpace(draft.JournalCode) && blocking.Count == 0)
        {
            blocking.Add("journal non renseigné");
        }

        return new Candidate(type, id, number, unit, date, amount, label, reference, draft, settings.PostImmediately, blocking);
    }

    private static List<VatBreakdown> Breakdown(IEnumerable<(decimal Rate, decimal ExclVat, decimal Vat)> lines) => lines
        .GroupBy(line => line.Rate)
        .Select(group => new VatBreakdown(group.Key, group.Sum(line => line.ExclVat), group.Sum(line => line.Vat)))
        .ToList();

    // ------------------------------------------------------------------ Outils

    private static IQueryable<AutomaticPosting> ScopeFilter(IQueryable<AutomaticPosting> query, IUnitScope scope, string? unit)
    {
        if (unit is not null)
        {
            return query.Where(row => row.HotelUnitCode == unit);
        }

        if (scope.IsGlobal)
        {
            return query;
        }

        var allowed = scope.AllowedUnitCodes.ToArray();
        return query.Where(row => allowed.Contains(row.HotelUnitCode));
    }

    private static string? NormaliseUnit(string? unit) =>
        string.IsNullOrWhiteSpace(unit) ? null : unit.Trim().ToUpperInvariant();

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static string Describe(AutomaticPostingSource type) => type switch
    {
        AutomaticPostingSource.SalesInvoice => "facture",
        AutomaticPostingSource.CreditNote => "avoir",
        AutomaticPostingSource.CashReceipt => "encaissement",
        AutomaticPostingSource.SupplierInvoice => "facture fournisseur",
        _ => "pièce"
    };

    private static AutomaticPostingSettingsResponse Map(AutomaticPostingSettings row) => new(
        row.Id, row.HotelUnitCode, row.IsEnabled, row.StartsOn, row.PostImmediately,
        row.CashJournalCode, row.BankJournalCode, row.CashAccountCode, row.CardAccountCode, row.ChequeAccountCode,
        row.TransferAccountCode, row.UnallocatedReceiptAccountCode, row.PurchaseJournalCode, row.SupplierAccountCode,
        row.PurchaseExpenseAccountCode, row.PurchaseVatAccountCode, row.StampDutyAccountCode);

    private static AutomaticPostingResponse Map(AutomaticPosting row, string? number, string? status) => new(
        row.Id, row.SourceType, row.SourceId, row.SourceNumber, row.HotelUnitCode, row.SourceDate, row.Amount,
        row.JournalEntryId, number, status, row.GeneratedAt, row.GeneratedBy, row.Closure, row.ReversalEntryId,
        row.ClosedAt, row.ClosedBy);

    private sealed class RunReport
    {
        public int Generated { get; set; }

        public int Posted { get; set; }

        public int DraftsCancelled { get; set; }

        public int Reversed { get; set; }

        public int Abandoned { get; set; }

        public int Pending { get; set; }

        public List<string> Problems { get; } = [];

        public bool HasChanges => Generated + Posted + DraftsCancelled + Reversed + Abandoned > 0;

        public void Problem(Candidate candidate, string message) =>
            Problems.Add($"{Describe(candidate.SourceType)} {candidate.SourceNumber} du "
                + $"{candidate.SourceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)} : {message}");
    }
}
