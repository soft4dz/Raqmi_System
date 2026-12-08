using System.Data;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Compliance;
using RaqmiSystem.Application.Lodging;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Compliance;
using RaqmiSystem.Domain.Lodging;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Compliance;

/// <summary>
/// Conformite hoteliere : registre des voyageurs, taxe de sejour, frequentation.
///
/// C'EST LE PREMIER MODULE DE CES LOTS QUI ECRIT DANS UN AUTRE. La taxe de sejour se pose sur la
/// note du client, et elle y passe par <see cref="ILodgingService.PostModuleFolioChargeAsync"/> -
/// jamais en ecrivant <c>FolioCharge</c> directement. Ce chemin porte la cle d'idempotence decidee
/// par le serveur, refuse un folio ferme et tient l'index unique qui empeche la double pose ;
/// le court-circuiter pour aller plus vite serait ouvrir une seconde porte sur la note d'un client.
/// </summary>
public sealed class HotelComplianceService(
    RaqmiDbContext db,
    ILodgingService lodging,
    ICurrentUnitScope currentScope,
    IAuditLogWriter audit) : IHotelComplianceService
{
    private const string Entity = "hotel_compliance";

    private IQueryable<Reservation> Reservations() => currentScope.Scope.IsGlobal
        ? db.Set<Reservation>()
        : db.Set<Reservation>().Where(r => currentScope.Scope.AllowedUnitCodes.Contains(r.HotelUnitCode));

    private IQueryable<PoliceRecord> Records() => currentScope.Scope.IsGlobal
        ? db.Set<PoliceRecord>()
        : db.Set<PoliceRecord>().Where(r => currentScope.Scope.AllowedUnitCodes.Contains(r.HotelUnitCode));

    private IQueryable<TouristTaxAssessment> Assessments() => currentScope.Scope.IsGlobal
        ? db.Set<TouristTaxAssessment>()
        : db.Set<TouristTaxAssessment>().Where(a => currentScope.Scope.AllowedUnitCodes.Contains(a.HotelUnitCode));

    private static DateOnly Today => BusinessClock.Today();

    // ------------------------------------------------------- Registre des voyageurs

    public async Task<ApplicationResult<IReadOnlyList<ReservationRegisterStatus>>> GetRegisterStatusAsync(
        string hotelUnitCode,
        DateOnly businessDate,
        bool onlyIncomplete,
        CancellationToken ct)
    {
        var unit = hotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<IReadOnlyList<ReservationRegisterStatus>>.NotFound("Unite inaccessible.");
        }

        // Les sejours qui COUVRENT la journee : arrives avant ou ce jour-la, repartis apres ou
        // ce jour-la. Une reservation non arrivee n'a pas de voyageur a declarer.
        var stays = await Reservations()
            .AsNoTracking()
            .Where(r => r.HotelUnitCode == unit
                && (r.Status == ReservationStatus.CheckedIn || r.Status == ReservationStatus.CheckedOut)
                && r.ArrivalDate <= businessDate
                && r.DepartureDate >= businessDate)
            .OrderBy(r => r.Number)
            .Take(500)
            .ToListAsync(ct);

        var ids = stays.Select(r => r.Id).ToArray();

        // Les fiches ANNULEES ne comptent pas : elles restent lisibles, mais elles ne remplissent
        // pas l'obligation.
        var held = await db.Set<PoliceRecord>()
            .AsNoTracking()
            .Where(record => ids.Contains(record.ReservationId) && !record.IsCancelled)
            .GroupBy(record => record.ReservationId)
            .Select(group => new { ReservationId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.ReservationId, row => row.Count, ct);

        var taxed = await db.Set<TouristTaxAssessment>()
            .AsNoTracking()
            .Where(assessment => ids.Contains(assessment.ReservationId))
            .Select(assessment => assessment.ReservationId)
            .ToListAsync(ct);

        var rows = stays.Select(stay =>
        {
            // Les bebes ne se declarent pas : ils ne portent pas de piece d'identite propre.
            var expected = stay.Adults + stay.Children;
            var count = held.GetValueOrDefault(stay.Id, 0);

            return new ReservationRegisterStatus(
                stay.Id, stay.Number, stay.HotelUnitCode, stay.GuestName,
                stay.ArrivalDate, stay.DepartureDate,
                stay.Adults, stay.Children, stay.Infants,
                expected, count, count >= expected, taxed.Contains(stay.Id));
        });

        if (onlyIncomplete)
        {
            rows = rows.Where(row => !row.IsComplete);
        }

        return ApplicationResult<IReadOnlyList<ReservationRegisterStatus>>.Success(rows.ToList());
    }

    public async Task<ApplicationResult<IReadOnlyList<PoliceRecordResponse>>> GetRecordsAsync(
        Guid reservationId,
        CancellationToken ct)
    {
        var records = await Records()
            .AsNoTracking()
            .Where(record => record.ReservationId == reservationId)
            .OrderByDescending(record => record.IsPrimary)
            .ThenBy(record => record.LastName)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<PoliceRecordResponse>>.Success(records.Select(Map).ToList());
    }

    public async Task<ApplicationResult<PoliceRecordResponse>> CreateRecordAsync(
        CreatePoliceRecordRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var stay = await Reservations().AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == request.ReservationId, ct);

        if (stay is null)
        {
            return ApplicationResult<PoliceRecordResponse>.NotFound("Sejour inaccessible.");
        }

        if (stay.Status is not (ReservationStatus.CheckedIn or ReservationStatus.CheckedOut))
        {
            return ApplicationResult<PoliceRecordResponse>.Validation(
                "Le registre ne se remplit qu'a partir de l'arrivee : une reservation non honoree n'a aucun voyageur a declarer.");
        }

        // On ne declare pas plus de voyageurs que le sejour n'en compte : le registre servirait
        // alors a affirmer que des gens ont dormi la, ce qui est exactement ce qu'un controle
        // cherche. Les bebes ne comptent pas - ils n'ont pas de piece a eux.
        var expected = stay.Adults + stay.Children;
        var held = await db.Set<PoliceRecord>()
            .CountAsync(record => record.ReservationId == stay.Id && !record.IsCancelled, ct);

        if (held >= expected)
        {
            return ApplicationResult<PoliceRecordResponse>.Validation(
                $"Le sejour {stay.Number} compte {expected} occupant(s) a declarer, et le registre en porte deja autant.");
        }

        PoliceRecord record;

        try
        {
            record = new PoliceRecord(
                stay.Id,
                stay.HotelUnitCode,
                stay.Number,
                request.LastName,
                request.FirstName,
                request.BirthDate,
                request.Nationality,
                request.DocumentKind,
                request.DocumentNumber,
                stay.ArrivalDate,
                request.DepartedOn,
                request.BirthPlace,
                request.Residence,
                request.ComingFrom,
                request.IsPrimary,
                Today,
                request.GoingTo,
                request.Profession,
                request.DocumentIssuedOn,
                request.DocumentIssuedPlace,
                request.TaxExemptionReason);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<PoliceRecordResponse>.Validation(exception.Message);
        }

        record.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
        db.Add(record);

        try
        {
            await SaveAsync(actor, "compliance.police_record.created", record.Id, ct);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PoliceRecordResponse>.Conflict(
                "Cette piece d'identite est deja inscrite au registre pour ce sejour.");
        }

        return ApplicationResult<PoliceRecordResponse>.Success(Map(record));
    }

    public Task<ApplicationResult<PoliceRecordResponse>> AmendRecordAsync(
        Guid recordId,
        AmendPoliceRecordRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateRecordAsync(
            recordId,
            (record, now) => record.Amend(
                request.LastName, request.FirstName, request.BirthDate, request.Nationality,
                request.DocumentKind, request.DocumentNumber, request.BirthPlace, request.Residence,
                request.ComingFrom, request.DepartedOn, Today, now, actor.UserName,
                request.GoingTo, request.Profession, request.DocumentIssuedOn, request.DocumentIssuedPlace,
                request.TaxExemptionReason),
            actor,
            "compliance.police_record.amended",
            ct);

    public Task<ApplicationResult<PoliceRecordResponse>> CancelRecordAsync(
        Guid recordId,
        CancelPoliceRecordRequest request,
        OperationContext actor,
        CancellationToken ct) =>
        MutateRecordAsync(
            recordId,
            (record, now) => record.Cancel(request.Reason, now, actor.UserName),
            actor,
            "compliance.police_record.cancelled",
            ct);

    // ------------------------------------------- Sorties du registre (fiche, journee)

    public async Task<ApplicationResult<ComplianceFile>> RenderPoliceFormAsync(
        Guid recordId,
        OperationContext actor,
        CancellationToken ct)
    {
        var record = await Records().AsNoTracking().SingleOrDefaultAsync(current => current.Id == recordId, ct);

        if (record is null)
        {
            return ApplicationResult<ComplianceFile>.NotFound("Fiche inaccessible.");
        }

        var rooms = await RoomNumbersAsync([record.ReservationId], ct);
        var establishment = await EstablishmentNameAsync(record.HotelUnitCode, ct);
        var now = DateTimeOffset.UtcNow;

        var content = PoliceRegisterDocuments.RenderForm(
            establishment, new PoliceFormLine(record, rooms.GetValueOrDefault(record.ReservationId)), now);

        // LA TRACE DIT QUELLE FICHE EST SORTIE, JAMAIS CE QU'ELLE CONTIENT : un journal d'audit
        // qui recopierait des numeros de passeport deviendrait lui-meme un fichier d'identite.
        await WriteExportAuditAsync(
            actor, "compliance.police_record.printed", record.Id.ToString(),
            new { record.HotelUnitCode, record.ReservationNumber }, ct);

        return ApplicationResult<ComplianceFile>.Success(new ComplianceFile(
            $"fiche-police-{record.ReservationNumber}-{record.Id.ToString("N")[..8]}.pdf",
            "application/pdf",
            content));
    }

    public async Task<ApplicationResult<ComplianceFile>> ExportDailyRegisterAsync(
        string hotelUnitCode,
        DateOnly day,
        ComplianceExportFormat format,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = hotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        if (!currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<ComplianceFile>.NotFound("Unite inaccessible.");
        }

        if (!Enum.IsDefined(format))
        {
            return ApplicationResult<ComplianceFile>.Validation("Format d'export inconnu : pdf ou csv.");
        }

        // LE REGISTRE D'UNE JOURNEE : les fiches des voyageurs ARRIVES ce jour-la, annulees
        // comprises - barrees, avec leur motif. Une ligne annulee qui disparaitrait de l'export
        // ferait croire a un registre qu'on a nettoye.
        var records = await Records()
            .AsNoTracking()
            .Where(record => record.HotelUnitCode == unit && record.ArrivedOn == day)
            .OrderBy(record => record.ReservationNumber)
            .ThenByDescending(record => record.IsPrimary)
            .ThenBy(record => record.LastName)
            .Take(2000)
            .ToListAsync(ct);

        var rooms = await RoomNumbersAsync(records.Select(record => record.ReservationId).Distinct().ToArray(), ct);
        var lines = records
            .Select(record => new PoliceFormLine(record, rooms.GetValueOrDefault(record.ReservationId)))
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var stem = $"registre-voyageurs-{unit}-{day:yyyy-MM-dd}";

        var file = format == ComplianceExportFormat.Pdf
            ? new ComplianceFile(
                stem + ".pdf",
                "application/pdf",
                PoliceRegisterDocuments.RenderDailyRegister(
                    await EstablishmentNameAsync(unit, ct), unit, day, lines, now))
            : new ComplianceFile(stem + ".csv", "text/csv", PoliceRegisterDocuments.DailyRegisterCsv(lines));

        await WriteExportAuditAsync(
            actor, "compliance.register.exported", unit,
            new { Day = day, Format = format.ToString(), Records = lines.Count }, ct);

        return ApplicationResult<ComplianceFile>.Success(file);
    }

    // ------------------------------------------------------------- Taxe de sejour

    public async Task<ApplicationResult<IReadOnlyList<TouristTaxTariffResponse>>> GetTariffsAsync(
        bool includeInactive,
        CancellationToken ct)
    {
        var query = db.Set<TouristTaxTariff>().AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(tariff => tariff.IsActive);
        }

        var tariffs = await query
            .OrderBy(tariff => tariff.HotelUnitCode ?? string.Empty)
            .ThenByDescending(tariff => tariff.EffectiveFrom)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<TouristTaxTariffResponse>>.Success(tariffs.Select(Map).ToList());
    }

    public async Task<ApplicationResult<TouristTaxTariffResponse>> CreateTariffAsync(
        CreateTouristTaxTariffRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant();

        if (unit is not null)
        {
            if (!currentScope.Scope.Allows(unit)
                || !await db.Set<HotelUnit>().AnyAsync(u => u.Code == unit && u.IsActive, ct))
            {
                return ApplicationResult<TouristTaxTariffResponse>.NotFound("Unite inaccessible.");
            }
        }
        else if (!currentScope.Scope.IsGlobal)
        {
            return ApplicationResult<TouristTaxTariffResponse>.NotFound(
                "Le bareme par defaut du groupe ne se definit qu'avec un perimetre global.");
        }

        TouristTaxTariff tariff;

        try
        {
            tariff = new TouristTaxTariff(
                unit, request.Label, request.AmountPerPersonPerNight,
                request.TaxesChildren, request.EffectiveFrom, request.EffectiveTo,
                request.Classification, request.ChildReductionPercent, request.LegalReference);
        }
        catch (ArgumentException exception)
        {
            return ApplicationResult<TouristTaxTariffResponse>.Validation(exception.Message);
        }

        return await SaveTariffAsync(tariff, actor, ct);
    }

    public LegalTouristTaxScaleResponse GetLegalScale() => new(
        AlgerianTouristTaxScale.LegalReference,
        AlgerianTouristTaxScale.InForceSince,
        Enum.GetValues<HotelClassification>()
            .OrderByDescending(classification => classification)
            .Select(classification => new LegalTouristTaxScaleRow(
                classification,
                AlgerianTouristTaxScale.Describe(classification),
                AlgerianTouristTaxScale.AmountFor(classification),
                AlgerianTouristTaxScale.AmountFor(classification) is null
                    ? 0
                    : AlgerianTouristTaxScale.ChildReductionPercentFor(classification)))
            .ToList());

    public async Task<ApplicationResult<TouristTaxTariffResponse>> CreateLegalTariffAsync(
        CreateLegalTouristTaxTariffRequest request,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = request.HotelUnitCode?.Trim().ToUpperInvariant() ?? string.Empty;

        // LE CLASSEMENT EST CELUI D'UN ETABLISSEMENT : le bareme legal se pose sur une unite,
        // jamais sur le groupe - deux hotels du groupe n'ont pas forcement le meme nombre d'etoiles.
        if (!currentScope.Scope.Allows(unit)
            || !await db.Set<HotelUnit>().AnyAsync(u => u.Code == unit && u.IsActive, ct))
        {
            return ApplicationResult<TouristTaxTariffResponse>.NotFound("Unite inaccessible.");
        }

        TouristTaxTariff tariff;

        try
        {
            tariff = TouristTaxTariff.FromLegalScale(
                unit,
                request.Classification,
                request.EffectiveFrom ?? AlgerianTouristTaxScale.InForceSince,
                request.EffectiveTo);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return ApplicationResult<TouristTaxTariffResponse>.Validation(exception.Message);
        }

        return await SaveTariffAsync(tariff, actor, ct);
    }

    private async Task<ApplicationResult<TouristTaxTariffResponse>> SaveTariffAsync(
        TouristTaxTariff tariff,
        OperationContext actor,
        CancellationToken ct)
    {
        var unit = tariff.HotelUnitCode;

        // DEUX BAREMES APPLICABLES LE MEME JOUR, c'est un montant qui depend de l'ordre de
        // lecture. Le chevauchement se lit puis s'ecrit : la transaction serialise la course.
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var siblings = await db.Set<TouristTaxTariff>()
                .Where(current => current.HotelUnitCode == unit && current.IsActive)
                .ToListAsync(ct);

            if (siblings.Any(current => current.OverlapsValidity(tariff.EffectiveFrom, tariff.EffectiveTo)))
            {
                return ApplicationResult<TouristTaxTariffResponse>.Conflict(
                    unit is null
                        ? "Un bareme de groupe couvre deja tout ou partie de cette periode."
                        : $"Un bareme de l'unite {unit} couvre deja tout ou partie de cette periode.");
            }

            tariff.MarkCreated(actor.UserName, DateTimeOffset.UtcNow);
            db.Add(tariff);

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "compliance.tourist_tax_tariff.created", Entity,
                    tariff.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<TouristTaxTariffResponse>.Success(Map(tariff));
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<TouristTaxTariffResponse>.Conflict(
                "Un autre poste a ecrit un bareme au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    public async Task<ApplicationResult<TouristTaxAssessmentResponse>> AssessTouristTaxAsync(
        Guid reservationId,
        OperationContext actor,
        CancellationToken ct)
    {
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var existing = await Assessments()
                .SingleOrDefaultAsync(assessment => assessment.ReservationId == reservationId, ct);

            if (existing is not null)
            {
                // IDEMPOTENCE : la taxe ne se pose pas deux fois sur la note d'un client.
                return ApplicationResult<TouristTaxAssessmentResponse>.Success(Map(existing));
            }

            var stay = await Reservations().AsNoTracking()
                .SingleOrDefaultAsync(r => r.Id == reservationId, ct);

            if (stay is null)
            {
                return ApplicationResult<TouristTaxAssessmentResponse>.NotFound("Sejour inaccessible.");
            }

            if (stay.Status is not (ReservationStatus.CheckedIn or ReservationStatus.CheckedOut))
            {
                return ApplicationResult<TouristTaxAssessmentResponse>.Validation(
                    "La taxe de sejour ne se liquide qu'a partir de l'arrivee : un no-show ne loge personne.");
            }

            var tariff = await TouristTaxLiquidation.ResolveTariffAsync(db, stay.HotelUnitCode, stay.ArrivalDate, ct);

            if (tariff is null)
            {
                return ApplicationResult<TouristTaxAssessmentResponse>.Validation(
                    $"Aucun bareme de taxe de sejour applicable au {stay.ArrivalDate:dd/MM/yyyy} pour l'unite {stay.HotelUnitCode}.");
            }

            var exempt = await TouristTaxLiquidation.CountExemptAsync(db, stay.Id, ct);
            var (assessment, refusal) = TouristTaxLiquidation.Build(
                stay, tariff, exempt, automatic: false, DateTimeOffset.UtcNow, actor.UserName);

            if (assessment is null)
            {
                return ApplicationResult<TouristTaxAssessmentResponse>.Validation(refusal!);
            }

            db.Add(assessment);

            // LA LIGNE PART SUR LA NOTE PAR LE CHEMIN DU MODULE HEBERGEMENT, avec sa cle
            // d'idempotence : ce chemin refuse un folio ferme et tient l'index unique. Son refus
            // est rendu tel quel - « folio ferme » est exactement ce qu'il faut lire.
            var posted = await lodging.PostModuleFolioChargeAsync(
                stay.Id,
                new ModuleFolioChargeRequest(
                    stay.DepartureDate,
                    TouristTaxLiquidation.FolioLabel(assessment),
                    assessment.Amount,
                    ChargeKind.Tax,
                    assessment.SourceReference,
                    stay.Number),
                actor,
                ct);

            if (!posted.Succeeded)
            {
                return ApplicationResult<TouristTaxAssessmentResponse>.Validation(
                    posted.Error ?? "La note du client a refuse la taxe de sejour.");
            }

            await audit.WriteAsync(
                new AuditLogEntry(actor.UserId, actor.UserName, "compliance.tourist_tax.assessed", Entity,
                    assessment.Id.ToString(), actor.IpAddress, null),
                ct);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return ApplicationResult<TouristTaxAssessmentResponse>.Success(Map(assessment));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<TouristTaxAssessmentResponse>.Conflict(
                "La taxe de ce sejour vient d'etre liquidee par un autre poste. Actualisez.");
        }
        catch (Exception exception) when (exception.IsSerializationFailure())
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<TouristTaxAssessmentResponse>.Conflict(
                "Un autre poste a liquide le meme sejour au meme instant : rien n'a ete enregistre. Reessayez.");
        }
    }

    public async Task<ApplicationResult<IReadOnlyList<TouristTaxAssessmentResponse>>> GetAssessmentsAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        var rows = await Assessments()
            .AsNoTracking()
            .Where(assessment => assessment.DepartureDate >= from && assessment.DepartureDate <= to)
            .OrderByDescending(assessment => assessment.DepartureDate)
            .ThenBy(assessment => assessment.ReservationNumber)
            .Take(1000)
            .ToListAsync(ct);

        return ApplicationResult<IReadOnlyList<TouristTaxAssessmentResponse>>.Success(rows.Select(Map).ToList());
    }

    public async Task<ApplicationResult<TouristTaxDeclarationResponse>> GetTouristTaxDeclarationAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        CancellationToken ct)
    {
        if (to < from)
        {
            return ApplicationResult<TouristTaxDeclarationResponse>.Validation("La fin de periode precede son debut.");
        }

        if (to.DayNumber - from.DayNumber > 366)
        {
            return ApplicationResult<TouristTaxDeclarationResponse>.Validation(
                "L'etat recapitulatif couvre au plus un an : la declaration est mensuelle.");
        }

        var unit = string.IsNullOrWhiteSpace(hotelUnitCode) ? null : hotelUnitCode.Trim().ToUpperInvariant();

        if (unit is not null && !currentScope.Scope.Allows(unit))
        {
            return ApplicationResult<TouristTaxDeclarationResponse>.NotFound("Unite inaccessible.");
        }

        // LA TAXE EST COLLECTEE AU DEPART, la ou la note se solde : le mois de collecte - celui
        // que la declaration vise - est donc celui de la date de depart du sejour.
        var query = Assessments().AsNoTracking()
            .Where(assessment => assessment.DepartureDate >= from && assessment.DepartureDate <= to);

        if (unit is not null)
        {
            query = query.Where(assessment => assessment.HotelUnitCode == unit);
        }

        var assessments = await query.ToListAsync(ct);

        var rows = assessments
            .GroupBy(assessment => new
            {
                assessment.HotelUnitCode,
                assessment.DepartureDate.Year,
                assessment.DepartureDate.Month
            })
            .Select(group =>
            {
                var gross = group.Sum(assessment => assessment.GrossAmount);
                var amount = group.Sum(assessment => assessment.Amount);

                // Un mois peut mêler deux classements (reclassement en cours de mois) : la ligne
                // garde le plus recent, l'unite de collecte restant la meme.
                var classification = group
                    .OrderByDescending(assessment => assessment.DepartureDate)
                    .Select(assessment => assessment.Classification)
                    .FirstOrDefault();

                return new TouristTaxDeclarationRow(
                    group.Key.HotelUnitCode,
                    group.Key.Year,
                    group.Key.Month,
                    classification,
                    group.Count(),
                    group.Sum(assessment => assessment.TaxablePersons),
                    group.Sum(assessment => assessment.ExemptPersons),
                    group.Sum(assessment => assessment.PersonNights),
                    gross,
                    gross - amount,
                    amount,
                    AlgerianTouristTaxScale.PaymentDueOn(group.Key.Year, group.Key.Month));
            })
            .OrderBy(row => row.HotelUnitCode)
            .ThenBy(row => row.Year)
            .ThenBy(row => row.Month)
            .ToList();

        return ApplicationResult<TouristTaxDeclarationResponse>.Success(new TouristTaxDeclarationResponse(
            from,
            to,
            unit,
            AlgerianTouristTaxScale.LegalReference,
            rows,
            rows.Sum(row => row.Stays),
            rows.Sum(row => row.PersonNights),
            rows.Sum(row => row.GrossAmount),
            rows.Sum(row => row.ReductionAmount),
            rows.Sum(row => row.Amount)));
    }

    public async Task<ApplicationResult<ComplianceFile>> ExportTouristTaxDeclarationAsync(
        DateOnly from,
        DateOnly to,
        string? hotelUnitCode,
        OperationContext actor,
        CancellationToken ct)
    {
        var declaration = await GetTouristTaxDeclarationAsync(from, to, hotelUnitCode, ct);

        if (!declaration.Succeeded)
        {
            return declaration.ErrorType switch
            {
                ApplicationErrorType.NotFound =>ApplicationResult<ComplianceFile>.NotFound(declaration.Error!),
                _ => ApplicationResult<ComplianceFile>.Validation(declaration.Error!)
            };
        }

        var value = declaration.Value!;

        await WriteExportAuditAsync(
            actor, "compliance.tourist_tax.declaration_exported", value.HotelUnitCode ?? "*",
            new { From = from, To = to, value.Stays, value.Amount }, ct);

        return ApplicationResult<ComplianceFile>.Success(new ComplianceFile(
            $"taxe-sejour-{value.HotelUnitCode ?? "groupe"}-{from:yyyy-MM-dd}-{to:yyyy-MM-dd}.csv",
            "text/csv",
            PoliceRegisterDocuments.DeclarationCsv(value)));
    }

    // ------------------------------------------------------------- Frequentation

    public async Task<ApplicationResult<IReadOnlyList<NationalityFrequencyRow>>> GetNationalityFrequencyAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken ct)
    {
        // Les fiches ANNULEES sont hors comptage : elles restent au registre mais ne representent
        // personne.
        var records = await Records()
            .AsNoTracking()
            .Where(record => !record.IsCancelled && record.ArrivedOn >= from && record.ArrivedOn <= to)
            .Select(record => new { record.Nationality, record.ArrivedOn, record.DepartedOn })
            .ToListAsync(ct);

        var rows = records
            .GroupBy(record => record.Nationality)
            .Select(group => new NationalityFrequencyRow(
                group.Key,
                group.Count(),
                // Une fiche sans depart connu compte UNE nuit : le voyageur est la ce soir. Compter
                // zero effacerait sa presence du chiffre remis au tourisme.
                group.Sum(record => record.DepartedOn is { } departure
                    ? Math.Max(departure.DayNumber - record.ArrivedOn.DayNumber, 1)
                    : 1)))
            .OrderByDescending(row => row.Nights)
            .ThenBy(row => row.Nationality)
            .ToList();

        return ApplicationResult<IReadOnlyList<NationalityFrequencyRow>>.Success(rows);
    }

    // ------------------------------------------------------------------ Interne

    private async Task<ApplicationResult<PoliceRecordResponse>> MutateRecordAsync(
        Guid recordId,
        Action<PoliceRecord, DateTimeOffset> change,
        OperationContext actor,
        string action,
        CancellationToken ct)
    {
        var record = await Records().SingleOrDefaultAsync(current => current.Id == recordId, ct);

        if (record is null)
        {
            return ApplicationResult<PoliceRecordResponse>.NotFound("Fiche inaccessible.");
        }

        var now = DateTimeOffset.UtcNow;

        try
        {
            change(record, now);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            db.ChangeTracker.Clear();
            return ApplicationResult<PoliceRecordResponse>.Validation(exception.Message);
        }

        record.MarkUpdated(actor.UserName, now);
        await SaveAsync(actor, action, record.Id, ct);

        return ApplicationResult<PoliceRecordResponse>.Success(Map(record));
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

    private async Task<Dictionary<Guid, string>> RoomNumbersAsync(Guid[] reservationIds, CancellationToken ct)
    {
        var stays = await db.Set<Reservation>()
            .AsNoTracking()
            .Where(reservation => reservationIds.Contains(reservation.Id) && reservation.RoomId != null)
            .Select(reservation => new { reservation.Id, reservation.RoomId })
            .ToListAsync(ct);

        var roomIds = stays.Select(stay => stay.RoomId!.Value).Distinct().ToArray();
        var rooms = await db.Set<Room>()
            .AsNoTracking()
            .Where(room => roomIds.Contains(room.Id))
            .ToDictionaryAsync(room => room.Id, room => room.Number, ct);

        return stays
            .Where(stay => rooms.ContainsKey(stay.RoomId!.Value))
            .ToDictionary(stay => stay.Id, stay => rooms[stay.RoomId!.Value]);
    }

    private async Task<string> EstablishmentNameAsync(string hotelUnitCode, CancellationToken ct) =>
        await db.Set<HotelUnit>()
            .AsNoTracking()
            .Where(unit => unit.Code == hotelUnitCode)
            .Select(unit => unit.Name)
            .FirstOrDefaultAsync(ct)
        ?? hotelUnitCode;

    /// <summary>
    /// Trace d'une sortie du registre. Le detail ne porte QUE des references et des comptes :
    /// aucun nom, aucune date de naissance, aucun numero de piece.
    /// </summary>
    private async Task WriteExportAuditAsync(
        OperationContext actor,
        string action,
        string entityId,
        object details,
        CancellationToken ct)
    {
        await audit.WriteAsync(
            new AuditLogEntry(actor.UserId, actor.UserName, action, Entity, entityId, actor.IpAddress,
                System.Text.Json.JsonSerializer.Serialize(details)),
            ct);
        await db.SaveChangesAsync(ct);
    }

    private static PoliceRecordResponse Map(PoliceRecord record) => new(
        record.Id, record.ReservationId, record.ReservationNumber, record.HotelUnitCode,
        record.LastName, record.FirstName, record.BirthDate, record.BirthPlace, record.Nationality,
        record.DocumentKind, record.DocumentNumber, record.Residence, record.ComingFrom,
        record.ArrivedOn, record.DepartedOn, record.IsPrimary, record.IsCancelled,
        record.CancellationReason, record.AmendmentCount, record.AmendedAt, record.AmendedBy,
        record.GoingTo, record.Profession, record.DocumentIssuedOn, record.DocumentIssuedPlace,
        record.TaxExemptionReason, record.IsComplete);

    private static TouristTaxTariffResponse Map(TouristTaxTariff tariff) => new(
        tariff.Id, tariff.HotelUnitCode, tariff.Label, tariff.AmountPerPersonPerNight,
        tariff.TaxesChildren, tariff.EffectiveFrom, tariff.EffectiveTo, tariff.IsActive,
        tariff.Classification, tariff.ChildReductionPercent, tariff.LegalReference);

    private static TouristTaxAssessmentResponse Map(TouristTaxAssessment assessment) => new(
        assessment.Id, assessment.ReservationId, assessment.ReservationNumber, assessment.HotelUnitCode,
        assessment.AmountPerPersonPerNight, assessment.TaxablePersons, assessment.Nights, assessment.Amount,
        assessment.ArrivalDate, assessment.DepartureDate, assessment.AssessedAt, assessment.AssessedBy,
        assessment.ExemptPersons, assessment.ReductionPercent, assessment.GrossAmount,
        assessment.Classification, assessment.IsAutomatic);
}
