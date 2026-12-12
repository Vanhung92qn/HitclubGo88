using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;

// One-shot container that applies pending EF Core migrations and exits BEFORE any app service of this version starts —
// but BESIDE the game host of the version before, which serves and drives its round meanwhile (LiveMigration).
// Any failure ends the process with a non-zero exit code, which stops the rollout before any service is recreated
// (deploy/scripts/rollout.sh reads this exit code — shown on staging by tools/vps.sh migrator-drill, main 20e5709: 7 of 7);
// under a plain `compose up` it keeps the dependent services from starting.
var builder = Host.CreateApplicationBuilder(args);
builder.AddPlatformLogging();

// The portal this migrator migrates for (Platform:Portal; unset, sunwin — docs/cong/README.md §1). Parsed NOW: a name that is no name
// stops it before it opens a connection. Every session of its pool names it, so that the migration creating the database's stamp (V570)
// stamps it in the same transaction (PortalStamp.ForMigrator); and the database must be this portal's before anything is migrated.
var portal = Portal.From(builder.Configuration);
var ownerConnectionKey = $"ConnectionStrings:{DatabaseServiceCollectionExtensions.ConnectionStringName}";
if (builder.Configuration[ownerConnectionKey] is { } ownerConnection)
{
    builder.Configuration[ownerConnectionKey] = PortalStamp.ForMigrator(ownerConnection, portal);
}

builder.Services.AddPlatformDatabase(builder.Configuration);

// The runtime role is created by a migration WITHOUT a password; set it here so no secret lives in a migration.
var appRolePassword = builder.Configuration["Database:AppRolePassword"];
if (string.IsNullOrWhiteSpace(appRolePassword))
{
    throw new InvalidOperationException("Database:AppRolePassword is not configured; the runtime role would be unusable.");
}

// Likewise the admin host's login role (backoffice_app, created by V030 without a password). Required for the same
// reason: without it the admin host could not connect, and a silent skip would leave the panel dead after a deploy.
var backofficeRolePassword = builder.Configuration["Database:BackofficeRolePassword"];
if (string.IsNullOrWhiteSpace(backofficeRolePassword))
{
    throw new InvalidOperationException("Database:BackofficeRolePassword is not configured; the admin host could not connect.");
}

// The live monitor's read-only login role (live_monitor_reader, V355). Optional: nothing but the monitor's database-read mode
// needs it (docs/THIET-KE-LIVE.md §4.7 (a)); without the value the role's password is CLEARED, so it cannot log in.
var liveMonitorRolePassword = builder.Configuration["Database:LiveMonitorRolePassword"];

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Platform.Migrator");

var ownerDataSource = host.Services.GetRequiredService<NpgsqlDataSource>();

await using (var scope = host.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

    // Another portal's database is refused before a single migration runs on it (PortalStamp).
    var history = (await db.Database.GetAppliedMigrationsAsync()).ToList();
    string? refusal;
    try
    {
        refusal = await PortalStamp.RefusalBeforeMigratingAsync(ownerDataSource, portal, history, CancellationToken.None);
    }
    catch (PortalRefusedException refused)
    {
        refusal = refused.Reason;
    }

    if (refusal is not null)
    {
        MigratorLog.Refused(logger, refusal);
        return PortalStamp.RefusedExitCode;
    }

    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    MigratorLog.Pending(logger, pending.Count, pending);

    // Beside the running game: under a lock timeout, giving way and trying again (LiveMigration).
    await LiveMigration.ApplyAsync(host.Services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, logger, CancellationToken.None);

    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
    MigratorLog.Done(logger, applied.Count, applied.Count > 0 ? applied[^1] : "(none)");
}

// Read back once migrated: the hosts of this version refuse a database whose stamp is not their portal's (PortalGuard).
if (PortalStamp.RefusalOf(portal, await PortalStamp.ReadAsync(ownerDataSource, CancellationToken.None)) is { } stampRefusal)
{
    MigratorLog.Refused(logger, stampRefusal);
    return PortalStamp.RefusedExitCode;
}

MigratorLog.Stamp(logger, portal.Name);

await RuntimeRolePassword.SetAsync(ownerDataSource, appRolePassword, CancellationToken.None);
await RuntimeRolePassword.SetBackofficeAppAsync(ownerDataSource, backofficeRolePassword, CancellationToken.None);
await RuntimeRolePassword.SetLiveMonitorReaderAsync(ownerDataSource, liveMonitorRolePassword, CancellationToken.None);
MigratorLog.RuntimeRolePasswordSet(logger);
MigratorLog.LiveMonitorReader(logger, string.IsNullOrEmpty(liveMonitorRolePassword) ? "cleared (it cannot log in)" : "set (SCRAM verifier)");
return 0;

internal static partial class MigratorLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Pending migrations: {Count} [{Migrations}]")]
    public static partial void Pending(ILogger logger, int count, IReadOnlyList<string> migrations);

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema is current: {Count} migrations applied, latest {Latest}")]
    public static partial void Done(ILogger logger, int count, string latest);

    [LoggerMessage(Level = LogLevel.Information, Message = "Runtime role password set (SCRAM verifier) from configuration")]
    public static partial void RuntimeRolePasswordSet(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The live monitor's read-only role: password {How}")]
    public static partial void LiveMonitorReader(ILogger logger, string how);

    [LoggerMessage(Level = LogLevel.Information, Message = "The database is the portal {Portal}'s, as this migrator is")]
    public static partial void Stamp(ILogger logger, string portal);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Refusing the database: {Reason}")]
    public static partial void Refused(ILogger logger, string reason);
}
