using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RaqmiSystem.Application.Accounting;
using RaqmiSystem.Application.Approvals;
using RaqmiSystem.Application.Billing;
using RaqmiSystem.Application.Budgeting;
using RaqmiSystem.Application.Channels;
using RaqmiSystem.Application.Closing;
using RaqmiSystem.Application.Crm;
using RaqmiSystem.Application.Fiscalite;
using RaqmiSystem.Application.Housekeeping;
using RaqmiSystem.Application.HumanResources;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Inventory;
using RaqmiSystem.Application.Kitchen;
using RaqmiSystem.Application.Lodging;
using RaqmiSystem.Application.Maintenance;
using RaqmiSystem.Application.Mice;
using RaqmiSystem.Application.Sync;
using RaqmiSystem.Application.Organization;
using RaqmiSystem.Application.Purchasing;
using RaqmiSystem.Application.Kpi;
using RaqmiSystem.Application.Pilotage;
using RaqmiSystem.Application.Receivables;
using RaqmiSystem.Application.Reporting;
using RaqmiSystem.Application.Revenue;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Application.Settings;
using RaqmiSystem.Application.Tariffs;
using RaqmiSystem.Application.Treasury;
using RaqmiSystem.Infrastructure.Accounting;
using RaqmiSystem.Infrastructure.Approvals;
using RaqmiSystem.Infrastructure.Audit;
using RaqmiSystem.Infrastructure.Billing;
using RaqmiSystem.Infrastructure.Budgeting;
using RaqmiSystem.Infrastructure.Channels;
using RaqmiSystem.Infrastructure.Closing;
using RaqmiSystem.Infrastructure.Crm;
using RaqmiSystem.Infrastructure.Fiscalite;
using RaqmiSystem.Infrastructure.Housekeeping;
using RaqmiSystem.Infrastructure.Identity;
using RaqmiSystem.Infrastructure.Inventory;
using RaqmiSystem.Infrastructure.Kitchen;
using RaqmiSystem.Infrastructure.HumanResources;
using RaqmiSystem.Infrastructure.Lodging;
using RaqmiSystem.Infrastructure.Maintenance;
using RaqmiSystem.Infrastructure.Mice;
using RaqmiSystem.Infrastructure.Sync;
using RaqmiSystem.Infrastructure.Organization;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Infrastructure.Purchasing;
using RaqmiSystem.Infrastructure.Kpi;
using RaqmiSystem.Infrastructure.Pilotage;
using RaqmiSystem.Infrastructure.Receivables;
using RaqmiSystem.Infrastructure.Reporting;
using RaqmiSystem.Infrastructure.Revenue;
using RaqmiSystem.Infrastructure.Security;
using RaqmiSystem.Infrastructure.Settings;
using RaqmiSystem.Infrastructure.Tariffs;
using RaqmiSystem.Infrastructure.Treasury;

namespace RaqmiSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddRaqmiInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        JwtOptions jwtOptions)
    {
        var postgresOptions = PostgresOptions.FromConfiguration(configuration);

        services.AddSingleton(Options.Create(postgresOptions));
        services.AddSingleton(Options.Create(jwtOptions));

        services.AddDbContext<RaqmiDbContext>(options =>
        {
            options.UseNpgsql(ConnectionStringFactory.Build(postgresOptions));
        });

        services.AddScoped<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddScoped<RaqmiSystem.Application.Pos.IPosService, RaqmiSystem.Infrastructure.Pos.PosService>();
        services.AddScoped<RaqmiSystem.Application.TechnicalMaintenance.ITechnicalMaintenanceService, RaqmiSystem.Infrastructure.TechnicalMaintenance.TechnicalMaintenanceService>();
        services.AddScoped<RaqmiSystem.Application.Checklists.IChecklistService, RaqmiSystem.Infrastructure.Checklists.ChecklistService>();
        services.AddScoped<RaqmiSystem.Application.Marina.IMarinaService, RaqmiSystem.Infrastructure.Marina.MarinaService>();
        services.AddScoped<RaqmiSystem.Application.Regulatory.IRegulatoryWatchService, RaqmiSystem.Infrastructure.Regulatory.RegulatoryWatchService>();
        services.AddScoped<RaqmiSystem.Application.Directives.IDirectiveService, RaqmiSystem.Infrastructure.Directives.DirectiveService>();
        services.AddScoped<RaqmiSystem.Application.TimeClock.ITimeClockService, RaqmiSystem.Infrastructure.TimeClock.TimeClockService>();
        services.AddScoped<RaqmiSystem.Application.DataProtection.IDataProtectionService, RaqmiSystem.Infrastructure.DataProtection.DataProtectionService>();
        services.AddScoped<RaqmiSystem.Application.Anomalies.IAnomalyService, RaqmiSystem.Infrastructure.Anomalies.AnomalyService>();
        services.AddScoped<RaqmiSystem.Application.Assets.IFixedAssetService, RaqmiSystem.Infrastructure.Assets.FixedAssetService>();
        services.AddScoped<RaqmiSystem.Application.Purchasing.ISupplierContractService, RaqmiSystem.Infrastructure.Purchasing.SupplierContractService>();
        services.AddScoped<RaqmiSystem.Application.Purchasing.ISupplierInvoiceService, RaqmiSystem.Infrastructure.Purchasing.SupplierInvoiceService>();
        services.AddScoped<RaqmiSystem.Application.Crm.IOpportunityService, RaqmiSystem.Infrastructure.Crm.OpportunityService>();
        services.AddScoped<RaqmiSystem.Application.Accounting.IAccountingFeedService, RaqmiSystem.Infrastructure.Accounting.AccountingFeedService>();
        services.AddScoped<RaqmiSystem.Application.Accounting.IAutomaticPostingService, RaqmiSystem.Infrastructure.Accounting.AutomaticPostingService>();
        services.AddScoped<RaqmiSystem.Application.Accounting.IFinancialStatementService, RaqmiSystem.Infrastructure.Accounting.FinancialStatementService>();
        services.AddScoped<RaqmiSystem.Application.Compliance.IHotelComplianceService, RaqmiSystem.Infrastructure.Compliance.HotelComplianceService>();
        services.AddScoped<RaqmiSystem.Application.Quality.IQualityService, RaqmiSystem.Infrastructure.Quality.QualityService>();
        services.AddScoped<RaqmiSystem.Application.Ged.IGedService, RaqmiSystem.Infrastructure.Ged.GedService>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertService, RaqmiSystem.Infrastructure.Alerts.AlertService>();
        services.AddScoped<RaqmiSystem.Application.Workspace.IWorkspaceService, RaqmiSystem.Infrastructure.Workspace.WorkspaceService>();
        services.AddScoped<RaqmiSystem.Application.Workspace.IAgendaService, RaqmiSystem.Infrastructure.Workspace.AgendaService>();
        services.AddScoped<RaqmiSystem.Application.Workspace.IAgendaReminderSource, RaqmiSystem.Infrastructure.Workspace.AgendaReminderSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.INotificationDispatcher, RaqmiSystem.Infrastructure.Alerts.NotificationDispatcher>();
        // Les sources d'alerte sont enregistrees EN LOT : la boite interroge celles dont l'appelant
        // detient la cle de lecture. En brancher une de plus est une ligne ici.
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.AnomalyAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.ComplaintAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.SupplierContractAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.RegulatoryAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.InstructionAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.OpportunityAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Alerts.IAlertSource, RaqmiSystem.Infrastructure.Alerts.DocumentAlertSource>();
        services.AddScoped<RaqmiSystem.Application.Ged.IDocumentSubjectResolver, RaqmiSystem.Infrastructure.Ged.DocumentSubjectResolver>();
        // Les moteurs d'extraction sont enregistres EN LOT : le service prend le premier qui sait
        // traiter le type reel du fichier. En ajouter un (OCR d'un autre alphabet, lecture des
        // fichiers bureautiques) est une ligne ici, et rien d'autre a changer.
        services.AddScoped<RaqmiSystem.Application.Ged.IDocumentTextExtractor, RaqmiSystem.Infrastructure.Ged.PlainTextExtractor>();
        services.AddScoped<RaqmiSystem.Application.Ged.IDocumentTextExtractor, RaqmiSystem.Infrastructure.Ged.PdfTextLayerExtractor>();
        // OCR : SINGLETON, parce que TesseractEngine charge ses donnees de langue a la construction.
        // Le reconstruire a chaque requete rendrait l'OCR plus lent que la lecture du fichier.
        services.AddSingleton<RaqmiSystem.Infrastructure.Ged.TesseractImageExtractor>();
        services.AddScoped<RaqmiSystem.Application.Ged.IDocumentTextExtractor>(
            provider => provider.GetRequiredService<RaqmiSystem.Infrastructure.Ged.TesseractImageExtractor>());
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IAuthenticationService, AuthenticationService>();
        services.AddScoped<IUserAdministrationService, UserAdministrationService>();
        services.AddScoped<IRoleAdministrationService, RoleAdministrationService>();
        services.AddScoped<RaqmiSystem.Application.Purchasing.ITenderService,
            RaqmiSystem.Infrastructure.Purchasing.TenderService>();
        services.AddScoped<RaqmiSystem.Application.Integrations.IDeviceService,
            RaqmiSystem.Infrastructure.Integrations.DeviceService>();
        services.AddScoped<IAuditLogWriter, AuditLogWriter>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();
        services.AddScoped<ISecuritySeeder, SecuritySeeder>();
        services.AddScoped<IHotelUnitService, HotelUnitService>();
        services.AddScoped<IDailyRevenueService, DailyRevenueService>();
        services.AddScoped<IRevenueCategoryService, RevenueCategoryService>();
        services.AddScoped<IDailyClosingService, DailyClosingService>();
        services.AddScoped<IDailyClosingReadService, DailyClosingService>();
        services.AddScoped<ITreasuryService, TreasuryService>();
        services.AddScoped<ICashSessionService, CashSessionService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<IApplicationSettingsService, ApplicationSettingsService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IAccountSecurityService, AccountSecurityService>();
        services.AddScoped<IAccountPreferencesService, AccountPreferencesService>();
        services.AddScoped<IAccountFavoritesService, AccountFavoritesService>();
        services.AddScoped<IAccountingService, AccountingService>();
        services.AddScoped<IAccountingCoreService, AccountingCoreService>();
        services.AddScoped<IVatRegisterService, VatRegisterService>();
        services.AddScoped<IVatDeclarationService, VatDeclarationService>();
        services.AddScoped<IWithholdingTaxService, WithholdingTaxService>();
        services.AddScoped<IFiscalReturnService, FiscalReturnService>();
        services.AddScoped<ISifecService, SifecService>();
        services.AddScoped<IStampDutyService, StampDutyService>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<IReceivablesService, ReceivablesService>();
        services.AddScoped<ITariffService, TariffService>();
        services.AddScoped<ITariffResolutionService, TariffResolutionService>();
        // Le PMS expose quatre contrats - coeur, inventaire, referentiels, exploitation - mais UNE
        // seule implementation, enregistree une fois et partagee : ces quatre faces travaillent sur
        // le meme DbContext et le meme calcul de disponibilite, et deux instances par requete
        // ouvriraient deux suivis de changements sur les memes entites.
        services.AddScoped<LodgingService>();
        services.AddScoped<ILodgingService>(provider => provider.GetRequiredService<LodgingService>());
        services.AddScoped<ILodgingInventoryService>(provider => provider.GetRequiredService<LodgingService>());
        services.AddScoped<ILodgingCatalogService>(provider => provider.GetRequiredService<LodgingService>());
        services.AddScoped<ILodgingOperationsService>(provider => provider.GetRequiredService<LodgingService>());

        // L'annuaire des connecteurs de distribution. Il est enregistre VIDE : aucun fournisseur
        // n'est livre, et c'est delibere - la couche existe pour que le PMS reste la seule source
        // de verite de l'inventaire le jour ou un connecteur arrivera.
        services.AddSingleton<IChannelManagerRegistry, ChannelManagerRegistry>();

        // Housekeeping depends on ILodgingService so a minibar consumption and the folio
        // line it bills are written by the SAME folio code path, inside its transaction -
        // rather than re-implementing the checked-in guard here where it could drift.
        services.AddScoped<IHousekeepingService, HousekeepingService>();
        // The CRM reads the customer file through the module that owns it (IBillingService)
        // rather than re-projecting the customers table: the 360 view must show exactly
        // what the customer screen shows.
        services.AddScoped<ICrmService, CrmService>();
        services.AddRaqmiCrmPorts();
        services.AddScoped<IApprovalService, ApprovalService>();
        services.AddScoped<IApprovalGate, ApprovalService>();
        services.AddScoped<IApprovalDelegationService, ApprovalDelegationService>();
        services.AddScoped<RaqmiSystem.Application.Messaging.IMessagingService, RaqmiSystem.Infrastructure.Messaging.MessagingService>();
        services.AddScoped<IHumanResourcesService, HumanResourcesService>();
        services.AddScoped<IPayrollService, PayrollService>();
        services.AddScoped<IReportingService, ReportingService>();
        services.AddScoped<IBackupService, BackupService>();

        // Bibliotheque KPI : le chargeur de faits (seul point de contact avec les entites des
        // autres modules), la lecture (calcul a la demande, aucune ecriture) et le parametrage
        // (seuils, rattachement de comptes, instantanes - audite).
        services.AddScoped<KpiFactLoader>();
        services.AddScoped<IKpiService, KpiService>();
        services.AddScoped<IKpiAdministrationService, KpiAdministrationService>();

        // Module Pilotage : deux lecteurs d'agregation pure (aucune table, aucune ecriture).
        services.AddScoped<IGroupDashboardService, GroupDashboardService>();
        services.AddScoped<IDecCockpitService, DecCockpitService>();

        // Tableau de bord directionnel (module 24) : lecture restreinte au perimetre d'unites,
        // calcul par le moteur KPI, export Excel / PDF du meme modele.
        services.AddScoped<IDirectionalDashboardService, DirectionalDashboardService>();
        services.AddSingleton<IDirectionalDashboardExporter, DirectionalDashboardExporter>();
        services.AddScoped<IDailyMatrixService, DailyMatrixService>();
        services.AddSingleton<IDailyPilotageExporter, DailyPilotageExporter>();

        // Tableau de bord du PDG (module 24.2) : sections du moteur KPI, unites, series, alertes,
        // perimetre d'unites applique, export Excel / PDF du meme modele.
        services.AddScoped<IGroupOverviewService, GroupOverviewService>();
        services.AddSingleton<IGroupOverviewExporter, GroupOverviewExporter>();

        // Cockpit du PDG (haut de l'ecran 24.2) et sa note du comite d'une page. Les deux seuils
        // reglables (jours de tresorerie, montant des ordres de paiement a soumettre au PDG) sont
        // lus dans la section Pilotage:Cockpit, avec les valeurs par defaut documentees.
        services.AddSingleton(ReadCockpitOptions(configuration));
        services.AddScoped<IGroupCockpitService, GroupCockpitService>();
        services.AddSingleton<IGroupCockpitNoteExporter, GroupCockpitNoteExporter>();

        // Vague E1 : la chaine stocks -> achats -> cuisine.
        // InventoryService porte TROIS contrats : son propre IInventoryService et les deux
        // contrats publies vers les autres modules (IStockOperationService, consomme par les
        // receptions d'achat ; IStockCostProvider, consomme par le cout matiere des fiches
        // techniques et par le controle d'existence d'un article commande). Les trois
        // enregistrements donnent trois instances par scope, ce qui est sans effet ici :
        // tout l'etat vit dans le RaqmiDbContext scoped partage. Meme precedent que
        // IDailyClosingService / IDailyClosingReadService plus haut.
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IStockOperationService, InventoryService>();
        services.AddScoped<IStockCostProvider, InventoryService>();
        services.AddScoped<IPurchasingService, PurchasingService>();
        services.AddScoped<IKitchenService, KitchenService>();

        // Module 29 : supervision des postes. Lecture seule cote metier - ce service ne touche
        // aucune donnee d'exploitation, il tient un inventaire des clients deployes.
        services.AddScoped<ISyncSupervisionService, SyncSupervisionService>();

        // Module 10.6 : l'evenementiel facture PAR le module Facturation (IBillingService)
        // plutot que par une seconde implementation - une facture d'evenement doit etre de la
        // meme nature que toutes les autres. Meme precedent que Housekeeping -> ILodgingService.
        services.AddScoped<IMiceService, MiceService>();

        return services;
    }

    /// <summary>
    /// Les reglages du cockpit du PDG (section <c>Pilotage:Cockpit</c>) : CashCoverageTargetDays
    /// (seuil des jours de tresorerie, 60 par defaut) et PaymentOrderApprovalThreshold (montant au-dela
    /// duquel un ordre de paiement en brouillon remonte au PDG, 1 000 000 par defaut). Une valeur
    /// absente, illisible ou non positive garde la valeur par defaut.
    /// </summary>
    private static GroupCockpitOptions ReadCockpitOptions(IConfiguration configuration)
    {
        static decimal Read(IConfiguration configuration, string key, decimal fallback) =>
            decimal.TryParse(
                configuration["Pilotage:Cockpit:" + key],
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var value) && value > 0m
                ? value
                : fallback;

        return new GroupCockpitOptions(
            Read(configuration, nameof(GroupCockpitOptions.CashCoverageTargetDays), GroupCockpitOptions.DefaultCashCoverageTargetDays),
            Read(configuration, nameof(GroupCockpitOptions.PaymentOrderApprovalThreshold), GroupCockpitOptions.DefaultPaymentOrderApprovalThreshold));
    }
}
