using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Organization;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Organization;
using RaqmiSystem.Infrastructure.Billing;
using RaqmiSystem.Infrastructure.Persistence;
using System.Text.Json;

namespace RaqmiSystem.Infrastructure.Organization;

public sealed class HotelUnitService(
    RaqmiDbContext dbContext,
    IAuditLogWriter auditLogWriter) : IHotelUnitService
{
    public async Task<IReadOnlyCollection<HotelUnitResponse>> ListAsync(
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var query = dbContext.HotelUnits.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(unit => unit.IsActive);
        }

        var units = await query
            .OrderBy(unit => unit.DisplayOrder)
            .ThenBy(unit => unit.Name)
            .ToArrayAsync(cancellationToken);

        return units.Select(Map).ToArray();
    }

    public async Task<ApplicationResult<HotelUnitResponse>> GetAsync(
        string code,
        CancellationToken cancellationToken)
    {
        var normalizedCode = NormalizeCodeOrEmpty(code);

        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return ApplicationResult<HotelUnitResponse>.Validation("Hotel unit code is required.");
        }

        var unit = await dbContext.HotelUnits
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.Code == normalizedCode, cancellationToken);

        return unit is null
            ? ApplicationResult<HotelUnitResponse>.NotFound("Hotel unit was not found.")
            : ApplicationResult<HotelUnitResponse>.Success(Map(unit));
    }

    public async Task<ApplicationResult<HotelUnitResponse>> CreateAsync(
        CreateHotelUnitRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        HotelUnit unit;

        try
        {
            // Secteur absent = hôtellerie : le contrat des clients antérieurs à la notion.
            unit = new HotelUnit(
                request.Code,
                request.Name,
                request.UnitType,
                request.DisplayOrder,
                request.Sector ?? BusinessSector.Hospitality);

            unit.ChangeDocumentPrefix(request.DocumentPrefix);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return ApplicationResult<HotelUnitResponse>.Validation(ex.Message);
        }

        var exists = await dbContext.HotelUnits
            .AnyAsync(current => current.Code == unit.Code, cancellationToken);

        if (exists)
        {
            return ApplicationResult<HotelUnitResponse>.Conflict("Hotel unit code already exists.");
        }

        if (unit.DocumentPrefix is not null
            && await FindUnitNumberingUnderAsync(unit.DocumentPrefix, unit.Code, cancellationToken) is { } holder)
        {
            return ApplicationResult<HotelUnitResponse>.Conflict(
                $"Le prefixe de numerotation {unit.DocumentPrefix} est deja celui de l'etablissement {holder}.");
        }

        var now = DateTimeOffset.UtcNow;
        unit.MarkCreated(context.UserName, now);
        dbContext.HotelUnits.Add(unit);

        await WriteAuditAsync(
            "organization.hotel_unit.created",
            unit,
            context,
            new { unit.Code, unit.Name, UnitType = unit.UnitType.ToString(), Sector = unit.Sector.ToString(), unit.DisplayOrder, unit.DocumentPrefix },
            cancellationToken);

        return ApplicationResult<HotelUnitResponse>.Success(Map(unit));
    }

    public async Task<ApplicationResult<HotelUnitResponse>> UpdateAsync(
        string code,
        UpdateHotelUnitRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var normalizedCode = NormalizeCodeOrEmpty(code);

        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return ApplicationResult<HotelUnitResponse>.Validation("Hotel unit code is required.");
        }

        var unit = await dbContext.HotelUnits
            .SingleOrDefaultAsync(current => current.Code == normalizedCode, cancellationToken);

        if (unit is null)
        {
            return ApplicationResult<HotelUnitResponse>.NotFound("Hotel unit was not found.");
        }

        try
        {
            // Secteur absent = inchangé (voir UpdateHotelUnitRequest).
            unit.UpdateDetails(request.Name, request.UnitType, request.DisplayOrder, request.Sector);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return ApplicationResult<HotelUnitResponse>.Validation(ex.Message);
        }

        // Préfixe absent = inchangé. Sinon, il ne change que s'il n'a encore servi à aucune pièce.
        if (request.DocumentPrefix is not null)
        {
            var prefixFailure = await ChangeDocumentPrefixAsync(unit, request.DocumentPrefix, cancellationToken);

            if (prefixFailure is not null)
            {
                return prefixFailure;
            }
        }

        unit.MarkUpdated(context.UserName, DateTimeOffset.UtcNow);

        await WriteAuditAsync(
            "organization.hotel_unit.updated",
            unit,
            context,
            new { unit.Code, unit.Name, UnitType = unit.UnitType.ToString(), Sector = unit.Sector.ToString(), unit.DisplayOrder, unit.IsActive, unit.DocumentPrefix },
            cancellationToken);

        return ApplicationResult<HotelUnitResponse>.Success(Map(unit));
    }

    public async Task<ApplicationResult<HotelUnitResponse>> SetActiveAsync(
        string code,
        bool isActive,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        var normalizedCode = NormalizeCodeOrEmpty(code);

        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return ApplicationResult<HotelUnitResponse>.Validation("Hotel unit code is required.");
        }

        var unit = await dbContext.HotelUnits
            .SingleOrDefaultAsync(current => current.Code == normalizedCode, cancellationToken);

        if (unit is null)
        {
            return ApplicationResult<HotelUnitResponse>.NotFound("Hotel unit was not found.");
        }

        if (isActive)
        {
            unit.Activate();
        }
        else
        {
            unit.Deactivate();
        }

        unit.MarkUpdated(context.UserName, DateTimeOffset.UtcNow);

        await WriteAuditAsync(
            isActive ? "organization.hotel_unit.activated" : "organization.hotel_unit.deactivated",
            unit,
            context,
            new { unit.Code, unit.IsActive },
            cancellationToken);

        return ApplicationResult<HotelUnitResponse>.Success(Map(unit));
    }

    private static HotelUnitResponse Map(HotelUnit unit)
    {
        return new HotelUnitResponse(
            unit.Id,
            unit.Code,
            unit.Name,
            unit.UnitType,
            unit.Sector,
            unit.DisplayOrder,
            unit.IsActive,
            unit.CreatedAt,
            unit.CreatedBy,
            unit.UpdatedAt,
            unit.UpdatedBy,
            unit.DocumentPrefix,
            unit.EffectiveDocumentPrefix);
    }

    /// <summary>
    /// Change le préfixe de numérotation, ou rend le refus. Le préfixe est figé dès que
    /// l'établissement a numéroté une pièce dans sa série : une série ne change pas de préfixe en
    /// cours de route, et un préfixe abandonné repris par un autre établissement redonnerait des
    /// numéros déjà émis. Il ne peut pas non plus être celui (choisi ou dérivé) d'un autre établissement.
    /// </summary>
    private async Task<ApplicationResult<HotelUnitResponse>?> ChangeDocumentPrefixAsync(
        HotelUnit unit,
        string requestedPrefix,
        CancellationToken cancellationToken)
    {
        var before = unit.EffectiveDocumentPrefix;

        try
        {
            unit.ChangeDocumentPrefix(requestedPrefix);
        }
        catch (ArgumentException ex)
        {
            return ApplicationResult<HotelUnitResponse>.Validation(ex.Message);
        }

        if (unit.EffectiveDocumentPrefix == before)
        {
            return null;
        }

        if (await DocumentNumbering.HasNumberedDocumentsAsync(dbContext, unit.Code, cancellationToken))
        {
            return ApplicationResult<HotelUnitResponse>.Conflict(
                $"L'etablissement {unit.Code} a deja numerote des pieces sous le prefixe {before} : " +
                "le prefixe de numerotation est fige.");
        }

        if (await FindUnitNumberingUnderAsync(unit.EffectiveDocumentPrefix, unit.Code, cancellationToken) is { } holder)
        {
            return ApplicationResult<HotelUnitResponse>.Conflict(
                $"Le prefixe de numerotation {unit.EffectiveDocumentPrefix} est deja celui de l'etablissement {holder}.");
        }

        return null;
    }

    /// <summary>Le code de l'AUTRE établissement qui numérote sous ce préfixe, ou nul.</summary>
    private async Task<string?> FindUnitNumberingUnderAsync(
        string prefix,
        string exceptUnitCode,
        CancellationToken cancellationToken)
    {
        var others = await dbContext.HotelUnits
            .AsNoTracking()
            .Where(other => other.Code != exceptUnitCode)
            .Select(other => new { other.Code, other.DocumentPrefix })
            .ToArrayAsync(cancellationToken);

        return others
            .FirstOrDefault(other => (other.DocumentPrefix ?? HotelUnit.DeriveDocumentPrefix(other.Code)) == prefix)
            ?.Code;
    }

    private static string NormalizeCodeOrEmpty(string code)
    {
        return string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToUpperInvariant();
    }

    private async Task WriteAuditAsync(
        string action,
        HotelUnit unit,
        OperationContext context,
        object details,
        CancellationToken cancellationToken)
    {
        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                action,
                "organization.hotel_units",
                unit.Code,
                context.IpAddress,
                JsonSerializer.Serialize(details)),
            cancellationToken);
    }
}
