using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Platform.Infrastructure.Persistence;

public static class DatabaseServiceCollectionExtensions
{
    public const string ConnectionStringName = "Platform";

    /// <summary>
    /// What opening a connection is given, in every process of the platform, unless its connection string says
    /// otherwise ("Timeout"; Npgsql's own default is 15 s). The database is on the same private network: a connection
    /// that is not there within three seconds is not coming. It is also — and this is why it is set here — what Npgsql
    /// gives the connection it opens to CANCEL a command, the second half of what a statement costs on a connection
    /// that died without a reset (<see cref="BoundedStatements"/>).
    /// </summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Registers ONE connection pool (<see cref="NpgsqlDataSource"/>) shared by EF Core and the ledger.
    /// A missing connection string stops the host at startup.
    /// </summary>
    public static IServiceCollection AddPlatformDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' is not configured.");

        var pooled = WithPlatformDefaults(connectionString);
        services.AddSingleton(_ => NpgsqlDataSource.Create(pooled));
        services.AddDbContext<PlatformDbContext>(
            (provider, options) => options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        return services;
    }

    /// <summary>
    /// The connection string as the platform's pool uses it: what the environment gave, and
    /// <see cref="ConnectTimeout"/> where it names no "Timeout" of its own. Nothing else is touched — the command
    /// timeout stays Npgsql's 30 s: a settlement of a large round and a migration may rightly take that long, and the
    /// statements that must not say so themselves (<see cref="BoundedStatements"/>). The reconciler's checks, which may
    /// take longer, run on a pool of their own
    /// (<see cref="Reconciliation.ReconciliationServiceCollectionExtensions.ReconciliationConnectionString"/>).
    /// </summary>
    public static string WithPlatformDefaults(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        // Asked of the text itself: Npgsql's builder answers for every keyword it knows, set or not, and forgets one
        // that was set to its own default.
        if (!new DbConnectionStringBuilder { ConnectionString = connectionString }.ContainsKey("Timeout"))
        {
            builder.Timeout = (int)ConnectTimeout.TotalSeconds;
        }

        return builder.ConnectionString;
    }
}
