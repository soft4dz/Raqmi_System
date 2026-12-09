using System.Security.Claims;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using RaqmiSystem.Api.Endpoints;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Identity;
using RaqmiSystem.Application.Security;
using RaqmiSystem.Domain.Identity;
using RaqmiSystem.Infrastructure;
using RaqmiSystem.Infrastructure.Persistence;
using RaqmiSystem.Infrastructure.Security;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

// Structured logging (B9): replaces the default ASP.NET Core console logger with
// Serilog, writing one compact JSON object per line to stdout. That is what
// docker-compose.prod.yml (and any external log aggregator reading container
// stdout) expects, instead of the default human-oriented text format.
builder.Host.UseSerilog((_, configuration) =>
{
    configuration
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
        .Enrich.FromLogContext()
        .WriteTo.Console(new CompactJsonFormatter());
});

builder.Configuration.AddEnvironmentVariables(prefix: "RAQMI_");

var jwtOptions = JwtOptions.FromConfiguration(
    builder.Configuration,
    allowEphemeralDevelopmentKey: builder.Environment.IsDevelopment());

builder.Services.AddRaqmiInfrastructure(builder.Configuration, jwtOptions);
builder.Services.AddRaqmiUnitScope();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUnitScope, RaqmiSystem.Api.Security.HttpCurrentUnitScope>();
builder.Services.AddHostedService<RaqmiSystem.Api.Security.AutomaticPostingWorker>();
builder.Services.AddScoped<RaqmiSystem.Application.Security.ICurrentPermissions, RaqmiSystem.Api.Security.HttpCurrentPermissions>();
builder.Services.AddRaqmiDocuments();
RaqmiSystem.Infrastructure.Catalog.CatalogDependencyInjection.AddRaqmiCatalog(builder.Services);

// Rapport de migration RBAC (lot 2.1) : lecture seule, enregistre ici a cote des politiques
// d'autorisation qu'il sert a preparer. A rapatrier dans AddRaqmiInfrastructure avec le prochain
// lot qui touche DependencyInjection.cs.
builder.Services.AddScoped<IPermissionMigrationReportService, PermissionMigrationReportService>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Adresse cliente reelle derriere un proxy de confiance (voir ForwardedHeadersSetup, P1-14).
RaqmiSystem.Api.Security.ForwardedHeadersSetup.AddRaqmiForwardedHeaders(builder.Services);

// Limite de tentatives de connexion par adresse cliente (voir LoginRateLimiting).
RaqmiSystem.Api.Security.LoginRateLimiting.AddRaqmiLoginRateLimiting(builder.Services, builder.Configuration);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
    });

builder.Services.AddAuthorization(options =>
{
    // UNE POLITIQUE PAR CLE DU CATALOGUE, historique ou cible, et la liste des claims qui la
    // satisfont vient du registre (PermissionRegistry.AcceptedClaims) :
    //
    // - cle cible : elle-meme OU une cle historique qui la couvre. Une installation en service
    //   a accorde les cles historiques a ses profils ; exiger la cle cible fermerait du jour au
    //   lendemain des ecrans qui fonctionnaient, jusqu'a ce que quelqu'un pense a rejouer le
    //   parametrage des roles PERSONNALISES - que le seeder ne touche pas ;
    // - cle historique 1:1 : elle-meme OU sa cle cible (meme liste que la cible) ;
    // - cle historique composite (users.write, lodging.write, accounting.write...) : elle-meme
    //   SEULEMENT. Une cle fine ne vaut jamais la cle large, sinon elle serait un chemin
    //   detourne vers tout ce que la cle large ouvre encore sur les routes non retaguees.
    //
    // Les huit alias PMS declares ici un par un avant le registre (lodging.reserve acceptait
    // lodging.write, lodging.checkout acceptait lodging.checkin...) en sont un cas particulier :
    // ils sont exprimes dans le registre comme des couvertures, avec le meme effet. Les trois
    // cles fines qui n'avaient volontairement pas d'alias (change_rate, override_restriction,
    // overbooking) n'en ont toujours pas - les faire heriter de lodging.write reviendrait a
    // accorder retroactivement des gestes qui n'existaient pas quand la cle a ete donnee.
    foreach (var permission in PermissionCatalog.All)
    {
        var acceptedClaims = PermissionRegistry.AcceptedClaims(permission.Key);

        options.AddPolicy(
            permission.Key,
            policy => policy.RequireClaim(SecurityClaimTypes.Permission, acceptedClaims));
    }

    // La seule politique qui n'est pas une clef du catalogue : le catalogue des roles est une
    // collection unique lue par deux ecrans, sous deux clefs differentes. Voir
    // RoleEndpoints.ReadRoleCatalogPolicy pour le pourquoi.
    options.AddPolicy(
        RoleEndpoints.ReadRoleCatalogPolicy,
        policy => policy.RequireClaim(
            SecurityClaimTypes.Permission,
            PermissionRegistry.AcceptedClaims(PermissionCatalog.RolesRead)
                .Concat(PermissionRegistry.AcceptedClaims(PermissionCatalog.UsersRead))
                .Distinct(StringComparer.Ordinal)));
});

var app = builder.Build();

if (args.Contains("--seed-security", StringComparer.OrdinalIgnoreCase))
{
    using var scope = app.Services.CreateScope();
    var seeder = scope.ServiceProvider.GetRequiredService<ISecuritySeeder>();
    await seeder.SeedAsync(CancellationToken.None);
    return;
}

// En tete du pipeline : l'audit, les sessions et la limite de connexion lisent ensuite
// RemoteIpAddress, qui porte alors l'adresse du poste et non celle du proxy.
app.UseForwardedHeaders();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => Results.Redirect("/health"));

// Version lue dans les attributs de l'assembly, gravee a la compilation depuis
// Directory.Build.props (P1-11) : plus aucune chaine de version ecrite en dur. « commit » porte le
// SHA court quand la compilation l'a connu (depot git, ou argument SOURCE_REVISION de l'image).
// Le client WPF compare « version » a la sienne et signale un ecart (ecran Parametres).
var productVersion = ProductVersion.Of(typeof(Program).Assembly);

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    application = "Raqmi System",
    version = productVersion.Version,
    commit = productVersion.ShortCommit
}));

app.MapGet("/health/database", async (RaqmiDbContext db, CancellationToken cancellationToken) =>
{
    var canConnect = await db.Database.CanConnectAsync(cancellationToken);

    return canConnect
        ? Results.Ok(new { status = "healthy", database = "postgresql" })
        : Results.Problem("PostgreSQL is not reachable.", statusCode: StatusCodes.Status503ServiceUnavailable);
});

var api = app.MapGroup("/api/v1");

// Perimetre utilisateur <-> unite (lot 2.2) : pose sur le groupe entier plutot que route par
// route, pour qu'une route ajoutee demain soit couverte sans y penser. Il s'execute apres
// l'autorisation, ne filtre que les appelants restreints et exempte lui-meme les routes de
// session, de securite et d'organisation (voir UnitScopeEndpointFilter et docs/security.md).
api.AddEndpointFilter<RaqmiSystem.Api.Security.UnitScopeEndpointFilter>();

api.MapPost("/auth/login", async (
    LoginRequest request,
    IAuthenticationService authenticationService,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await authenticationService.SignInAsync(
        request,
        httpContext.Connection.RemoteIpAddress?.ToString(),
        cancellationToken);

    return result is null ? Results.Unauthorized() : Results.Ok(result);
}).RequireRateLimiting(RaqmiSystem.Api.Security.LoginRateLimitOptions.PolicyName);

api.MapPost("/auth/refresh", async (
    RefreshTokenRequest request,
    IAuthenticationService authenticationService,
    HttpContext httpContext,
    CancellationToken cancellationToken) =>
{
    var result = await authenticationService.RefreshAsync(
        request.RefreshToken,
        httpContext.Connection.RemoteIpAddress?.ToString(),
        cancellationToken);

    return result is null ? Results.Unauthorized() : Results.Ok(result);
});

api.MapGet("/me", (ClaimsPrincipal user) =>
{
    var permissions = user.Claims
        .Where(claim => claim.Type == SecurityClaimTypes.Permission)
        .Select(claim => claim.Value)
        .Order()
        .ToArray();

    var roles = user.Claims
        .Where(claim => claim.Type == ClaimTypes.Role)
        .Select(claim => claim.Value)
        .Order()
        .ToArray();

    return Results.Ok(new
    {
        id = user.FindFirstValue(ClaimTypes.NameIdentifier),
        userName = user.Identity?.Name,
        email = user.FindFirstValue(ClaimTypes.Email),
        roles,
        permissions,
        unitScope = user.GetUnitScope().ToResponse()
    });
}).RequireAuthorization();

api.MapSecurityEndpoints();
api.MapRoleEndpoints();
api.MapTenderEndpoints();
api.MapDeviceEndpoints();
api.MapOrganizationEndpoints();
api.MapRevenueEndpoints();
api.MapAuditEndpoints();
api.MapClosingEndpoints();
api.MapTreasuryEndpoints();
api.MapCashSessionEndpoints();
api.MapBillingEndpoints();
api.MapCatalogEndpoints();
api.MapTariffsEndpoints();
api.MapLodgingEndpoints();
api.MapLodgingInventoryEndpoints();
api.MapLodgingCatalogEndpoints();
api.MapLodgingOperationsEndpoints();
api.MapHousekeepingEndpoints();
api.MapCrmEndpoints();
api.MapSettingsEndpoints();
api.MapAccountEndpoints();
api.MapAccountingEndpoints();
api.MapBudgetEndpoints();
api.MapReceivablesEndpoints();
api.MapApprovalsEndpoints();
api.MapMessagingEndpoints();
api.MapReportingEndpoints();
api.MapMaintenanceEndpoints();
api.MapPilotageEndpoints();
api.MapKpiEndpoints();
api.MapHumanResourcesEndpoints();
api.MapInventoryEndpoints();
api.MapPurchasingEndpoints();
api.MapFiscaliteEndpoints();
api.MapKitchenEndpoints();
api.MapMiceEndpoints();
api.MapSyncEndpoints();
api.MapDocumentsEndpoints();
api.MapPosEndpoints();
api.MapTechnicalMaintenanceEndpoints();
api.MapChecklistEndpoints();
api.MapMarinaEndpoints();
api.MapRegulatoryEndpoints();
api.MapDirectiveEndpoints();
api.MapTimeClockEndpoints();
api.MapDataProtectionEndpoints();
api.MapAnomalyEndpoints();
api.MapFixedAssetEndpoints();
api.MapSupplierContractEndpoints();
api.MapSupplierInvoiceEndpoints();
api.MapOpportunityEndpoints();
api.MapAccountingFeedEndpoints();
api.MapAutomaticPostingEndpoints();
api.MapHotelComplianceEndpoints();
api.MapQualityEndpoints();
api.MapGedEndpoints();
api.MapAlertEndpoints();
api.MapWorkspaceEndpoints();
api.MapAgendaEndpoints();

app.Run();

public partial class Program
{
}
