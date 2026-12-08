using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Api.Security;

/// <summary>
/// Passage periodique des ecritures automatiques : ce qui rend la generation AUTOMATIQUE, sans
/// qu'un module source ait a appeler la comptabilite.
///
/// ETEINT PAR DEFAUT. Il ne tourne que si <c>AutomaticPostings:IntervalMinutes</c> est
/// strictement positif (15 en production, voir appsettings.Production.json). Les tests et le poste
/// de developpement declenchent le passage a la demande (POST /accounting/automatic/run), ce qui
/// evite un second ecrivain concurrent sur leur base.
///
/// IL NE FAIT RIEN TANT QU'AUCUNE UNITE N'EST ACTIVEE : sans reglages actives, le passage lit trois
/// petites tables et s'arrete. Un echec est journalise et le passage suivant reprend : le travail
/// est idempotent.
/// </summary>
public sealed class AutomaticPostingWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<AutomaticPostingWorker> logger) : BackgroundService
{
    public const string IntervalSetting = "AutomaticPostings:IntervalMinutes";

    private static readonly OperationContext SystemActor = new(null, "système (écritures automatiques)", null);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = configuration.GetValue<int?>(IntervalSetting) ?? 0;

        if (minutes <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IAutomaticPostingService>();
                var report = await service.RunForAllUnitsAsync(SystemActor, stoppingToken);

                if (report.Generated + report.Reversed + report.DraftsCancelled > 0 || report.Problems.Count > 0)
                {
                    logger.LogInformation(
                        "Écritures automatiques : {Generated} générée(s), {Posted} comptabilisée(s), {Reversed} contre-passée(s), "
                        + "{Cancelled} brouillon(s) annulé(s), {Pending} en attente, {Problems} refus.",
                        report.Generated, report.Posted, report.Reversed, report.DraftsCancelled, report.Pending, report.Problems.Count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Le passage des écritures automatiques a échoué ; il sera repris au suivant.");
            }
        }
    }
}
