using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Accounting;
using RaqmiSystem.Domain.Billing;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Accounting;

/// <summary>
/// Alimentation comptable : centralisation des ventes d'une journee.
///
/// IL PASSE PAR <see cref="IAccountingService"/> ET N'ECRIT PAS <c>JournalEntry</c> DIRECTEMENT.
/// C'est ce service-la qui sait refuser une periode close, verifier que chaque compte existe au
/// plan et que le journal est actif, et qui ecrit la trace d'audit de l'ecriture. Contourner ces
/// controles pour aller plus vite serait creer une seconde porte d'entree en comptabilite - la
/// seule chose qu'un module d'alimentation ne doit surtout pas faire.
///
/// LA CENTRALISATION EST IDEMPOTENTE PAR (UNITE, JOURNEE). Rejouer rend celle qui existe ; sans
/// cela, un double clic compterait le chiffre d'affaires deux fois.
/// </summary>
public sealed class AccountingFeedService(
    RaqmiDbContext db,
    IAccountingService accounting,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IAccountingFeedService
{
    private const string Entity = "accounting_feed";

    /// <summary>
    /// Statuts de facture qui constituent une VENTE. « Payee » en fait partie : une facture emise
    /// puis reglee le jour meme reste une vente a comptabiliser, et ne retenir que « Emise » la
    /// ferait disparaitre silencieusement du journal des ventes.
    /// </summary>
    private static readonly InvoiceStatus[] SalesStatuses = [InvoiceStatus.Issued, InvoiceStatus.Paid];

    // ------------------------------------------------------------------ Schemas

    public async Task<ApplicationResult<IReadOnlyList<SalesPostingSchemeResponse>>> GetSchemesAsync(CancellationToken ct)
    {
        var schemes = await db.Set<SalesPostingScheme>()
            .AsNoTracking()
            .OrderBy(scheme => scheme.HotelUnitCode ?? string.Empty)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<SalesPostingSchemeResponse>>.Success(
            schemes.Select(Map).ToList());
    }

    public async Task<ApplicationResult<SalesPostingSchemeResponse>> SaveSchemeAsync(
        SaveSalesPostingSchemeRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null)
        {
            if (!currentScope.Scope.Allows(unit)
                || !await db.Set<HotelUnit>().AnyAsync(current => current.Code == unit && current.IsActive, ct))
            {
                return ApplicationResult<SalesPostingSchemeResponse>.NotFound("Unite inaccessible.");
            }
        }
        else if (!currentScope.Scope.IsGlobal)
        {
            // Le schema du GROUPE engage toutes les unites : un profil restreint a deux hotels
            // n'a pas a decider pour les autres.
            return ApplicationResult<SalesPostingSchemeResponse>.NotFound(
                "Le schema par defaut du groupe ne se modifie qu'avec un perimetre global.");
        }

        var scheme = await db.Set<SalesPostingScheme>()
            .SingleOrDefaultAsync(current => current.HotelUnitCode == unit, ct);

        try
        {
            if (scheme is null)
            {
                scheme = new SalesPostingScheme(
                    unit,
                    request.JournalCode,
                    request.CustomerAccountCode,
                    request.RevenueAccountVat0,
                    request.RevenueAccountVat9,
                    request.RevenueAccountVat19,
                    request.VatAccountVat9,
                    request.VatAccountVat19);

                scheme.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
                db.Add(scheme);
            }
            else
            {
                scheme.Update(
                    request.JournalCode,
                    request.CustomerAccountCode,
                    request.RevenueAccountVat0,
                    request.RevenueAccountVat9,
                    request.RevenueAccountVat19,
                    request.VatAccountVat9,
                    request.VatAccountVat19);

                scheme.MarkUpdated(actor.UserName, DateTimeOffset.UtcNow);
            }
        }
        catch (ArgumentException exception)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SalesPostingSchemeResponse>.Validation(exception.Message);
        }

        await SaveAsync(actor, "accounting_feed.scheme.saved", scheme.Id, ct);

        return ApplicationResult<SalesPostingSchemeResponse>.Success(Map(scheme));
    }

    // ------------------------------------------------------------- Centralisation

    public async Task<ApplicationResult<SalesCentralisationPreview>> PreviewAsync(
        string hotelUnitCode,
        DateOnly businessDate,
        CancellationToken ct)
    {
        var unit = hotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<SalesCentralisationPreview>.NotFound("Unite inaccessible.");
        }

        var build = await BuildAsync(unit, businessDate, ct);

        return ApplicationResult<SalesCentralisationPreview>.Success(build.Preview);
    }

    public async Task<ApplicationResult<SalesCentralisationResponse>> CentraliseAsync(
        string hotelUnitCode,
        DateOnly businessDate,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = hotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<SalesCentralisationResponse>.NotFound("Unite inaccessible.");
        }

        // LECTURE PUIS ECRITURE DANS UNE SEULE TRANSACTION SERIALIZABLE : deux postes qui
        // centralisent la meme journee au meme instant liraient tous deux « pas encore fait ».
        // L'index unique (unite, journee) ferme la course, la transaction la rend rejouable.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var existing = await db.Set<SalesCentralisation>()
                .SingleOrDefaultAsync(
                    current => current.HotelUnitCode == unit && current.BusinessDate == businessDate, ct);

            if (existing is not null)
            {
                // Idempotence : on rend ce qui existe, on n'en cree pas un second.
                return ApplicationResult<SalesCentralisationResponse>.Success(
                    await MapAsync(existing, ct));
            }

            var build = await BuildAsync(unit, businessDate, ct);

            if (build.Preview.Blocking.Count > 0)
            {
                return ApplicationResult<SalesCentralisationResponse>.Validation(
                    string.Join(" ", build.Preview.Blocking));
            }

            if (build.Preview.InvoiceCount == 0)
            {
                return ApplicationResult<SalesCentralisationResponse>.Validation(
                    $"Aucune facture emise pour {unit} le {businessDate:dd/MM/yyyy} : rien a centraliser.");
            }

            var entry = await accounting.CreateEntryAsync(
                new CreateJournalEntryRequest(
                    businessDate,
                    build.Scheme!.JournalCode,
                    $"Centralisation des ventes {unit} du {businessDate:dd/MM/yyyy}",
                    $"CENTRA:VE:{unit}:{businessDate:yyyy-MM-dd}",
                    build.Preview.Lines
                        .Select(line => new JournalEntryLineRequest(line.AccountCode, line.Label, line.Debit, line.Credit))
                        .ToList()),
                actor,
                ct);

            if (!entry.Succeeded)
            {
                // Le refus de la comptabilite est rendu TEL QUEL : « periode close », « compte
                // inconnu au plan ». Le reformuler ferait perdre la seule information utile.
                return ApplicationResult<SalesCentralisationResponse>.Validation(
                    entry.Error ?? "La comptabilite a refuse l'ecriture.");
            }

            var centralisation = new SalesCentralisation(
                unit,
                businessDate,
                entry.Value!.Id,
                build.Preview.InvoiceCount,
                build.Preview.TotalExclVat,
                build.Preview.TotalVat,
                DateTimeOffset.UtcNow,
                actor.UserName);

            centralisation.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
            db.Add(centralisation);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "accounting_feed.sales.centralised", Entity,
                    centralisation.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<SalesCentralisationResponse>.Success(await MapAsync(centralisation, ct));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SalesCentralisationResponse>.Conflict(
                "Cette journee vient d'etre centralisee par un autre poste. Actualisez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<SalesCentralisationResponse>.Conflict(
                "Un autre poste a centralise la meme journee au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    public async Task<ApplicationResult<IReadOnlyList<SalesCentralisationResponse>>> GetCentralisationsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        var query = db.Set<SalesCentralisation>().AsNoTracking()
            .Where(current => current.BusinessDate >= from && current.BusinessDate <= to);

        if (!currentScope.Scope.IsGlobal)
        {
            query = query.Where(current => currentScope.Scope.AllowedUnitCodes.Contains(current.HotelUnitCode));
        }

        var rows = await query
            .OrderByDescending(current => current.BusinessDate)
            .ThenBy(current => current.HotelUnitCode)
            .Take(500)
            .ToListAsync(ct);

        var numbers = await NumbersByEntryAsync(rows.Select(row => row.JournalEntryId).ToArray(), ct);

        return ApplicationResult<IReadOnlyList<SalesCentralisationResponse>>.Success(
            rows.Select(row => Map(row, numbers.GetValueOrDefault(row.JournalEntryId))).ToList());
    }

    // ------------------------------------------------------------------ Interne

    private sealed record BuildResult(SalesPostingScheme? Scheme, SalesCentralisationPreview Preview);

    /// <summary>
    /// Construit ce qui serait poste. Ne touche a rien : la meme methode sert a l'apercu et a la
    /// centralisation, pour que l'ecran montre EXACTEMENT ce qui sera ecrit.
    /// </summary>
    private async Task<BuildResult> BuildAsync(string unit, DateOnly businessDate, CancellationToken ct)
    {
        var blocking = new List<string>();

        var already = await db.Set<SalesCentralisation>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.HotelUnitCode == unit && current.BusinessDate == businessDate, ct);

        // Schema de l'unite, sinon celui du groupe : un exploitant mono-unite n'a pas a saisir
        // deux fois la meme chose.
        var scheme = await db.Set<SalesPostingScheme>()
            .AsNoTracking()
            .Where(current => current.IsActive && (current.HotelUnitCode == unit || current.HotelUnitCode == null))
            // PostgreSQL range les NULL EN TETE d'un tri descendant : le tri sur le code laissait le
            // schema du groupe passer devant celui de l'unite. Le critere est donc explicite.
            .OrderBy(current => current.HotelUnitCode == null ? 1 : 0)
            .FirstOrDefaultAsync(ct);

        var invoices = await db.Set<Invoice>()
            .AsNoTracking()
            .Include(invoice => invoice.Lines)
            .Where(invoice => invoice.HotelUnitCode == unit
                && invoice.InvoiceDate == businessDate
                && SalesStatuses.Contains(invoice.Status))
            .OrderBy(invoice => invoice.Number)
            .ToListAsync(ct);

        var totalExclVat = invoices.Sum(invoice => invoice.TotalExclVat);
        var totalVat = invoices.Sum(invoice => invoice.TotalVat);
        var totalInclVat = invoices.Sum(invoice => invoice.TotalInclVat);

        var byRate = invoices
            .SelectMany(invoice => invoice.Lines)
            .GroupBy(line => line.VatRate)
            .OrderBy(group => group.Key)
            .Select(group => new
            {
                Rate = group.Key,
                ExclVat = group.Sum(line => line.LineTotalExclVat),
                Vat = group.Sum(line => line.VatAmount)
            })
            .ToList();

        if (scheme is null)
        {
            blocking.Add($"Aucun schema de comptabilisation pour l'unite {unit} ni pour le groupe.");
        }
        else
        {
            foreach (var missing in scheme.MissingAccountsFor(byRate.Select(group => group.Rate)))
            {
                blocking.Add($"Schema incomplet : {missing} n'est pas renseigne.");
            }
        }

        if (already is not null)
        {
            blocking.Add($"Journee deja centralisee le {already.CentralisedAt.ToLocalTime():dd/MM/yyyy HH:mm} par {already.CentralisedBy}.");
        }

        // Les ecritures automatiques (P1-6) portent deja chaque facture de cette unite a partir de
        // leur date de depart : centraliser la meme journee compterait le chiffre d'affaires deux fois.
        var automatic = await db.Set<AutomaticPostingSettings>()
            .AsNoTracking()
            .Where(current => current.HotelUnitCode == unit || current.HotelUnitCode == null)
            .OrderBy(current => current.HotelUnitCode == null ? 1 : 0)
            .FirstOrDefaultAsync(ct);

        if (automatic is { IsEnabled: true } && businessDate >= automatic.StartsOn)
        {
            blocking.Add(
                $"Les écritures automatiques sont actives pour {unit} depuis le {automatic.StartsOn:dd/MM/yyyy} : "
                + "chaque facture y est déjà portée une à une, la centralisation journalière ferait double emploi.");
        }

        await AddClosedPeriodWarningAsync(businessDate, blocking, ct);

        var lines = new List<PostingLinePreview>();

        if (scheme is not null && invoices.Count > 0)
        {
            // UNE LIGNE DE TIERS PAR FACTURE, et non un total agrege : c'est ce qui permet de
            // lettrer un reglement contre sa facture plus tard. Le libelle porte le numero et le
            // client, faute d'un rattachement auxiliaire - le domaine comptable expose un
            // PartyId, mais aucune entite « tiers » ne le relie au client de facturation, et
            // inventer ce lien ici serait affirmer une correspondance qui n'existe pas.
            foreach (var invoice in invoices)
            {
                lines.Add(new PostingLinePreview(
                    scheme.CustomerAccountCode,
                    $"FAC {invoice.Number ?? "sans numero"} - {invoice.CustomerNameSnapshot ?? invoice.CustomerCode}",
                    invoice.TotalInclVat,
                    0m));
            }

            foreach (var group in byRate.Where(group => group.ExclVat != 0m))
            {
                lines.Add(new PostingLinePreview(
                    scheme.RevenueAccountFor(group.Rate) ?? "?",
                    $"Ventes HT taux {group.Rate:0.##} %",
                    0m,
                    group.ExclVat));
            }

            foreach (var group in byRate.Where(group => group.Rate > 0m && group.Vat != 0m))
            {
                lines.Add(new PostingLinePreview(
                    scheme.VatAccountFor(group.Rate) ?? "?",
                    $"TVA collectee {group.Rate:0.##} %",
                    0m,
                    group.Vat));
            }

            // L'ECART D'ARRONDI EST ATTRAPE ICI, pas au moment de comptabiliser. Le total TTC des
            // factures et la somme HT + TVA par taux sont deux chemins de calcul differents ; un
            // ecart d'un centime produirait un brouillon impossible a comptabiliser, et personne
            // ne comprendrait pourquoi trois semaines plus tard.
            var debit = lines.Sum(line => line.Debit);
            var credit = lines.Sum(line => line.Credit);

            if (debit != credit)
            {
                blocking.Add(
                    $"Ecart d'arrondi entre le total des factures ({debit.ToString("N2", CultureInfo.CurrentCulture)}) "
                    + $"et la ventilation par taux ({credit.ToString("N2", CultureInfo.CurrentCulture)}) : "
                    + "l'ecriture serait desequilibree.");
            }
        }

        return new BuildResult(scheme, new SalesCentralisationPreview(
            unit,
            businessDate,
            invoices.Count,
            totalExclVat,
            totalVat,
            totalInclVat,
            lines,
            blocking,
            already?.JournalEntryId));
    }

    /// <summary>
    /// Signale une periode comptable close AVANT de tenter l'ecriture. La comptabilite refuserait
    /// de toute facon, mais l'apercu doit dire pourquoi le bouton est eteint plutot que de laisser
    /// decouvrir le refus au clic.
    /// </summary>
    private async Task AddClosedPeriodWarningAsync(DateOnly businessDate, List<string> blocking, CancellationToken ct)
    {
        var period = await db.AccountingPeriods
            .AsNoTracking()
            .SingleOrDefaultAsync(current => businessDate >= current.StartsOn && businessDate <= current.EndsOn, ct);

        if (period is null)
        {
            blocking.Add($"Aucune periode comptable ne couvre le {businessDate:dd/MM/yyyy}.");
        }
        else if (period.Status == AccountingPeriodStatus.Closed)
        {
            blocking.Add($"La periode comptable du {businessDate:dd/MM/yyyy} est close.");
        }
    }

    private async Task<IReadOnlyDictionary<Guid, string?>> NumbersByEntryAsync(Guid[] ids, CancellationToken ct)
    {
        if (ids.Length == 0)
        {
            return new Dictionary<Guid, string?>();
        }

        return await db.Set<JournalEntry>()
            .AsNoTracking()
            .Where(entry => ids.Contains(entry.Id))
            .ToDictionaryAsync(entry => entry.Id, entry => entry.DocumentNumber, ct);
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

    private async Task<SalesCentralisationResponse> MapAsync(SalesCentralisation row, CancellationToken ct)
    {
        var numbers = await NumbersByEntryAsync([row.JournalEntryId], ct);

        return Map(row, numbers.GetValueOrDefault(row.JournalEntryId));
    }

    private static SalesCentralisationResponse Map(SalesCentralisation row, string? number) => new(
        row.Id, row.HotelUnitCode, row.BusinessDate, row.JournalEntryId, number,
        row.InvoiceCount, row.TotalExclVat, row.TotalVat, row.TotalInclVat,
        row.CentralisedAt, row.CentralisedBy);

    private static SalesPostingSchemeResponse Map(SalesPostingScheme scheme) => new(
        scheme.Id, scheme.HotelUnitCode, scheme.JournalCode, scheme.CustomerAccountCode,
        scheme.RevenueAccountVat0, scheme.RevenueAccountVat9, scheme.RevenueAccountVat19,
        scheme.VatAccountVat9, scheme.VatAccountVat19, scheme.IsActive);
}
