using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// The migrator: a one-shot container that applies pending EF Core migrations and exits BEFORE any app service of this version starts —
/// but BESIDE the game host of the version before, which serves and drives its round meanwhile (LiveMigration). Any failure ends the
/// process with a non-zero exit code, which stops the rollout before any service is recreated (deploy/scripts/rollout.sh reads this exit
/// code — shown on staging by tools/vps.sh migrator-drill, main 20e5709: 7 of 7); under a plain <c>compose up</c> it keeps the dependent
/// services from starting.
/// </summary>
/// <remarks>
/// It runs the base stream, then each line's stream it is given, in that order (<see cref="LineMigrations"/>;
/// docs/KE-HOACH-TAI-CAU-TRUC.md §2.5): a line's migrations build on the platform's tables. Platform.Migrator gives it none; a line's
/// migrator host gives it the line's stream. The database's portal is checked before the base stream (from its history) and read back
/// after it, before any line's stream runs.
/// </remarks>
public static partial class PlatformMigrator
{
    /// <summary>Runs the migrator over <paramref name="args"/>; returns the process's exit code.</summary>
    public static async Task<int> RunAsync(string[] args, IReadOnlyList<LineMigrations> lines)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(lines);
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

        // A line's stream, on the same pool: its sessions name the portal too.
        LineMigrations.Register(builder.Services, lines);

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

        if (!await MigrateAsync(host.Services, ownerDataSource, portal, lines, TimeProvider.System, logger, CancellationToken.None).ConfigureAwait(false))
        {
            return PortalStamp.RefusedExitCode;
        }

        await RuntimeRolePassword.SetAsync(ownerDataSource, appRolePassword, CancellationToken.None).ConfigureAwait(false);
        await RuntimeRolePassword.SetBackofficeAppAsync(ownerDataSource, backofficeRolePassword, CancellationToken.None).ConfigureAwait(false);
        await RuntimeRolePassword.SetLiveMonitorReaderAsync(ownerDataSource, liveMonitorRolePassword, CancellationToken.None).ConfigureAwait(false);
        Log.RuntimeRolePasswordSet(logger);
        Log.LiveMonitorReader(logger, string.IsNullOrEmpty(liveMonitorRolePassword) ? "cleared (it cannot log in)" : "set (SCRAM verifier)");
        return 0;
    }

    /// <summary>
    /// The base stream, the portal read back, then each line's stream in the order given — every stream through <see cref="LiveMigration"/>.
    /// False when the database was refused for <paramref name="portal"/> (logged): nothing more was migrated.
    /// </summary>
    /// <param name="services">The migrator's services: <see cref="PlatformDbContext"/> and the contexts of <paramref name="lines"/>.</param>
    /// <param name="owner">The owner's pool, the one the contexts use.</param>
    internal static async Task<bool> MigrateAsync(
        IServiceProvider services, NpgsqlDataSource owner, Portal portal, IReadOnlyList<LineMigrations> lines, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var scope = services.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

            // Another portal's database is refused before a single migration runs on it (PortalStamp).
            var history = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
            string? refusal;
            try
            {
                refusal = await PortalStamp.RefusalBeforeMigratingAsync(owner, portal, history, cancellationToken).ConfigureAwait(false);
            }
            catch (PortalRefusedException refused)
            {
                refusal = refused.Reason;
            }

            if (refusal is not null)
            {
                Log.Refused(logger, refusal);
                return false;
            }

            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
            Log.Pending(logger, pending.Count, pending);

            // Beside the running game: under a lock timeout, giving way and trying again (LiveMigration).
            await LiveMigration.ApplyAsync(scopes, time, logger, cancellationToken).ConfigureAwait(false);

            var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
            Log.Done(logger, applied.Count, applied.Count > 0 ? applied[^1] : "(none)");
        }

        // Read back once migrated: the hosts of this version refuse a database whose stamp is not their portal's (PortalGuard). Before any
        // line's stream: a line's migrations run only on a database the base stream has made this portal's.
        if (PortalStamp.RefusalOf(portal, await PortalStamp.ReadAsync(owner, cancellationToken).ConfigureAwait(false)) is { } stampRefusal)
        {
            Log.Refused(logger, stampRefusal);
            return false;
        }

        Log.Stamp(logger, portal.Name);

        foreach (var line in lines)
        {
            var lineScope = services.CreateAsyncScope();
            await using (lineScope.ConfigureAwait(false))
            {
                var db = (DbContext)lineScope.ServiceProvider.GetRequiredService(line.ContextType);
                var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
                Log.LinePending(logger, line.Name, pending.Count, pending);

                await LiveMigration.ApplyAsync(scopes, line, time, logger, cancellationToken).ConfigureAwait(false);

                var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
                Log.LineDone(logger, line.Name, applied.Count, applied.Count > 0 ? applied[^1] : "(none)");
            }
        }

        return true;
    }

    private static partial class Log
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

        [LoggerMessage(Level = LogLevel.Information, Message = "Pending migrations of the line stream {Stream}: {Count} [{Migrations}]")]
        public static partial void LinePending(ILogger logger, string stream, int count, IReadOnlyList<string> migrations);

        [LoggerMessage(Level = LogLevel.Information, Message = "The line stream {Stream} is current: {Count} migrations applied, latest {Latest}")]
        public static partial void LineDone(ILogger logger, string stream, int count, string latest);
    }
}
