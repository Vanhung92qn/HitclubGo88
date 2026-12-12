using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Hosting;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// The database's portal (V570, <c>platform.portal</c>): stamped once, by the migration that creates it, with the portal the migrator's session
/// names (<see cref="ForMigrator"/>); read before anything else by every process that runs on the database — the migrator, the hosts
/// (<see cref="PortalGuard"/>), the worker's commands, the admin's bootstrap. A process whose <see cref="Portal"/> is not the stamp's refuses the
/// database (docs/cong/README.md §1).
/// </summary>
public static class PortalStamp
{
    /// <summary>
    /// The exit code of a process that refused its database for its portal: sysexits' EX_CONFIG ("configuration error"), which no command of
    /// the worker returns for anything else.
    /// </summary>
    public const int RefusedExitCode = 78;

    /// <summary>The session setting V570 stamps the database with: what the migrator's sessions say (<see cref="ForMigrator"/>).</summary>
    public const string SessionSetting = "platform.portal";

    internal const string ReadSql = "SELECT name FROM platform.portal";

    /// <summary>The migration that creates <c>platform.portal</c> (V570): a database whose history lacks it is from before portals.</summary>
    public static string MigrationId { get; } =
        typeof(Migrations.DatabasePortal).GetCustomAttribute<MigrationAttribute>()?.Id
        ?? throw new InvalidOperationException("The migration DatabasePortal has no [Migration] id.");

    /// <summary>
    /// The migrator's connection string: <paramref name="connectionString"/>, every session of it naming the portal (<c>-c platform.portal=…</c>
    /// among its <c>Options</c>, which it keeps), so that V570, applied in one of them, stamps the database with that portal in the transaction
    /// that creates the stamp.
    /// </summary>
    public static string ForMigrator(string connectionString, Portal portal)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        ArgumentNullException.ThrowIfNull(portal);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var setting = $"-c {SessionSetting}={portal.Name}";
        builder.Options = string.IsNullOrWhiteSpace(builder.Options) ? setting : $"{builder.Options} {setting}";
        return builder.ConnectionString;
    }

    /// <summary>The portal the database says it belongs to; null when it says none (V570 stamps it, and the stamp is never removed).</summary>
    /// <exception cref="PortalRefusedException">The database has no <c>platform.portal</c>: this version's migrator never ran on it.</exception>
    public static async Task<string?> ReadAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(ReadSql, connection);
        try
        {
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
        {
            throw new PortalRefusedException("the database has no portal (platform.portal, V570): this version's migrator never ran on it.", e);
        }
    }

    /// <summary>Why a process of the portal may not run on a database with this stamp; null when it may.</summary>
    public static string? RefusalOf(Portal portal, string? stamp)
    {
        ArgumentNullException.ThrowIfNull(portal);
        if (stamp is null)
        {
            return "the database says no portal (platform.portal is empty), and V570 stamps every database it creates the stamp in.";
        }

        return string.Equals(stamp, portal.Name, StringComparison.Ordinal)
            ? null
            : $"the database belongs to the portal '{stamp}', this process to '{portal}' ({Portal.ConfigurationKey}).";
    }

    /// <summary>
    /// Why the migrator of the portal may not migrate this database, given its history as EF reads it; null when it may.
    /// </summary>
    /// <remarks>
    /// A database without history is new: it becomes the portal's, V570 stamping it. A database whose history lacks V570 is from before
    /// portals, so it is <see cref="Portal.Original"/>'s — the only portal there was. That is also what a new database looks like when the
    /// first migrator stopped before V570: it is refused for any other portal, and since it holds nothing yet, it is dropped and made again.
    /// Past V570 the stamp says.
    /// </remarks>
    public static async Task<string?> RefusalBeforeMigratingAsync(
        NpgsqlDataSource dataSource, Portal portal, IReadOnlyCollection<string> applied, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(applied);
        if (applied.Count == 0)
        {
            return null;
        }

        if (!applied.Contains(MigrationId, StringComparer.Ordinal))
        {
            return portal.OwnsThePortallessDatabase
                ? null
                : $"the database is from before portals, so it is the portal '{Portal.Original}''s, and this migrator is '{portal}''s "
                  + $"({Portal.ConfigurationKey}). A new database the first migrator stopped in is dropped and made again.";
        }

        return RefusalOf(portal, await ReadAsync(dataSource, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Why a one-off command may not run, outside any host and on a pool of its own: the portal and the connection string its configuration
    /// names (<see cref="Portal.ConfigurationKey"/>, <see cref="DatabaseServiceCollectionExtensions.ConnectionStringName"/>); null when it may.
    /// </summary>
    /// <remarks>
    /// Closed when it cannot tell: a portal that is no name, or a stamp it could not read (the database down, a timeout), is a refusal, in one
    /// line — never a crash. No connection string is not one: there is no database to be wrong about, and the command says on its own that it
    /// has none.
    /// </remarks>
    public static async Task<string?> RefusalForCommandAsync(IConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        Portal portal;
        try
        {
            portal = Portal.From(configuration);
        }
        catch (InvalidOperationException invalid)
        {
            return invalid.Message;
        }

        if (configuration.GetConnectionString(DatabaseServiceCollectionExtensions.ConnectionStringName) is not { Length: > 0 } connectionString)
        {
            return null;
        }

        await using var dataSource = NpgsqlDataSource.Create(DatabaseServiceCollectionExtensions.WithPlatformDefaults(connectionString));
        try
        {
            return RefusalOf(portal, await ReadAsync(dataSource, cancellationToken).ConfigureAwait(false));
        }
        catch (PortalRefusedException refused)
        {
            return refused.Reason;
        }
        catch (NpgsqlException unread)
        {
            return $"the database's portal could not be read: {DatabaseErrors.Describe(unread)}";
        }
    }
}

/// <summary>A process refused its database: the database is not its portal's (<see cref="PortalStamp"/>). Nothing was written.</summary>
public sealed class PortalRefusedException(string reason, Exception? innerException = null)
    : InvalidOperationException($"Refusing the database: {reason}", innerException)
{
    /// <summary>Why, in one line.</summary>
    public string Reason { get; } = reason;
}
