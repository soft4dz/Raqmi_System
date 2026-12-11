using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Fiscalite;
using RaqmiSystem.Infrastructure.Persistence;

namespace RaqmiSystem.Infrastructure.Fiscalite;

/// <summary>
/// Lecture du bareme du droit de timbre, partagee par la fiscalite et la facturation : la ligne
/// enregistree, ou le bareme par defaut (LF 2025) tant qu'aucun administrateur ne l'a saisi.
/// </summary>
internal static class StampDutyScheduleReader
{
    public static async Task<StampDutySchedule> LoadOrDefaultAsync(RaqmiDbContext dbContext, CancellationToken cancellationToken)
    {
        var schedule = await dbContext.Set<StampDutySchedule>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.SingletonKey == StampDutySchedule.SingletonKeyValue, cancellationToken);

        return schedule ?? StampDutySchedule.CreateDefault();
    }
}

public sealed class StampDutyService(RaqmiDbContext dbContext, IAuditLogWriter auditLogWriter) : IStampDutyService
{
    private const string EntityName = "fiscalite.stamp_duty_schedule";

    /// <summary>Somme maximale simulable : au-dela, c'est une faute de frappe.</summary>
    private const decimal MaximumSimulatedAmount = 1_000_000_000_000m;

    public async Task<StampDutyScheduleResponse> GetScheduleAsync(CancellationToken cancellationToken)
    {
        var stored = await dbContext.Set<StampDutySchedule>()
            .AsNoTracking()
            .SingleOrDefaultAsync(current => current.SingletonKey == StampDutySchedule.SingletonKeyValue, cancellationToken);

        return Map(stored ?? StampDutySchedule.CreateDefault(), isConfigured: stored is not null);
    }

    public async Task<ApplicationResult<StampDutyScheduleResponse>> SaveScheduleAsync(
        SaveStampDutyScheduleRequest request,
        OperationContext context,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return ApplicationResult<StampDutyScheduleResponse>.Validation("Le bareme du droit de timbre est requis.");
        }

        var schedule = await dbContext.Set<StampDutySchedule>()
            .SingleOrDefaultAsync(current => current.SingletonKey == StampDutySchedule.SingletonKeyValue, cancellationToken);

        var isNew = schedule is null;
        schedule ??= StampDutySchedule.CreateDefault();

        try
        {
            schedule.Update(
                request.IsEnabled,
                request.ExemptionThreshold,
                request.TrancheSize,
                request.FirstBracketCeiling,
                request.FirstBracketRate,
                request.SecondBracketCeiling,
                request.SecondBracketRate,
                request.AboveRate,
                request.MinimumDuty,
                request.MaximumDuty,
                request.LegalReference);
        }
        catch (ArgumentException ex)
        {
            return ApplicationResult<StampDutyScheduleResponse>.Validation(ex.Message);
        }

        var now = DateTimeOffset.UtcNow;

        if (isNew)
        {
            schedule.MarkCreated(context.UserName, now);
            dbContext.Set<StampDutySchedule>().Add(schedule);
        }
        else
        {
            schedule.MarkUpdated(context.UserName, now);
        }

        await auditLogWriter.WriteAsync(
            new AuditLogEntry(
                context.UserId,
                context.UserName,
                "fiscalite.stamp_duty_schedule.saved",
                EntityName,
                schedule.Id.ToString(),
                context.IpAddress,
                JsonSerializer.Serialize(new
                {
                    schedule.IsEnabled,
                    schedule.ExemptionThreshold,
                    schedule.TrancheSize,
                    schedule.FirstBracketCeiling,
                    schedule.FirstBracketRate,
                    schedule.SecondBracketCeiling,
                    schedule.SecondBracketRate,
                    schedule.AboveRate,
                    schedule.MinimumDuty,
                    schedule.MaximumDuty,
                    schedule.LegalReference
                })),
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<StampDutyScheduleResponse>.Success(Map(schedule, isConfigured: true));
    }

    public async Task<ApplicationResult<StampDutySimulationResponse>> SimulateAsync(decimal amount, CancellationToken cancellationToken)
    {
        if (amount < 0m || amount > MaximumSimulatedAmount)
        {
            return ApplicationResult<StampDutySimulationResponse>.Validation("Le montant a simuler doit etre positif et raisonnable.");
        }

        var schedule = await StampDutyScheduleReader.LoadOrDefaultAsync(dbContext, cancellationToken);
        var duty = schedule.ComputeForCashPayment(amount);

        return ApplicationResult<StampDutySimulationResponse>.Success(
            new StampDutySimulationResponse(amount, duty, amount + duty, schedule.LegalReference));
    }

    private static StampDutyScheduleResponse Map(StampDutySchedule schedule, bool isConfigured)
    {
        return new StampDutyScheduleResponse(
            isConfigured,
            schedule.IsEnabled,
            schedule.ExemptionThreshold,
            schedule.TrancheSize,
            schedule.FirstBracketCeiling,
            schedule.FirstBracketRate,
            schedule.SecondBracketCeiling,
            schedule.SecondBracketRate,
            schedule.AboveRate,
            schedule.MinimumDuty,
            schedule.MaximumDuty,
            schedule.LegalReference,
            isConfigured ? schedule.UpdatedAt ?? schedule.CreatedAt : null,
            isConfigured ? schedule.UpdatedBy ?? schedule.CreatedBy : null);
    }
}
