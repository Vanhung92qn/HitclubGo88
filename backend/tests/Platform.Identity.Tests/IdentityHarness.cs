using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>A clock tests move by hand. Only "now" is faked: timers and delays still run on real time.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>The log lines a test needs to see (a Critical that must be raised), level and text.</summary>
internal sealed class CapturedLogger<T> : ILogger<T>
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Text)> _lines = new();

    public IReadOnlyList<(LogLevel Level, string Text)> Lines => [.. _lines];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _lines.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>What the identity service told the cluster, in order (docs/THIET-KE-P4.md §4.4).</summary>
internal sealed class RecordingClusterBus : IClusterBus
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<ClusterEvent> _published = new();

    public IReadOnlyList<ClusterEvent> Published => [.. _published];

    public void Publish(ClusterEvent clusterEvent) => _published.Enqueue(clusterEvent);

    public Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken) => throw new NotSupportedException();

    public IDisposable Subscribe(IClusterSubscriber handler) => throw new NotSupportedException();
}

/// <summary>
/// <see cref="PostgresIdentityService"/> over a fresh migrated database, connected as the RUNTIME role like the hosts,
/// posting through the database's own ledger (so tests can inject faults into it) on a clock the test controls.
/// </summary>
internal sealed class IdentityHarness : IAsyncDisposable
{
    public const long Grant = 10_000_000;

    public static readonly ClientInfo Client = new("device-0001", 4, IPAddress.Parse("203.0.113.7"), "test-agent/1.0");

    private IdentityHarness(TestDatabase db)
    {
        Db = db;
        Clock = new ManualClock(new DateTimeOffset(2026, 10, 5, 3, 0, 0, TimeSpan.Zero));
        Throttle = new SignInThrottle(Clock);
        var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .Build());
        Service = new PostgresIdentityService(
            db.App, db.Ledger, new PasswordHashing(), Throttle, options, Bus, Clock, NullLogger<PostgresIdentityService>.Instance);
        Housekeeping = new IdentityHousekeeping(db.App, Clock, NullLogger<IdentityHousekeeping>.Instance);
    }

    public TestDatabase Db { get; }

    public ManualClock Clock { get; }

    public SignInThrottle Throttle { get; }

    public RecordingClusterBus Bus { get; } = new();

    public PostgresIdentityService Service { get; }

    public IdentityHousekeeping Housekeeping { get; }

    public static async Task<IdentityHarness> CreateAsync(PostgresFixture fixture) => new(await fixture.CreateDatabaseAsync());

    /// <summary>
    /// The same service over another ledger (a proxied connection, say) or with a logger the test reads, sharing this
    /// harness's clock and throttle.
    /// </summary>
    public PostgresIdentityService ServiceOver(PostgresLedger ledger, ILogger<PostgresIdentityService>? logger = null)
    {
        var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = Grant.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .Build());
        return new PostgresIdentityService(
            Db.App, ledger, new PasswordHashing(), Throttle, options, Bus, Clock, logger ?? NullLogger<PostgresIdentityService>.Instance);
    }

    /// <summary>
    /// A referral chain <paramref name="depth"/> players deep, inserted as the owner (no ledger accounts: only the
    /// tree is under test). Returns the ids from the root down.
    /// </summary>
    public async Task<long[]> BuildReferralChainAsync(int depth)
    {
        await using var command = Db.Admin.CreateCommand(
            """
            SELECT array_agg(s.id ORDER BY s.id)
              FROM (SELECT nextval('identity.player_id_seq') AS id FROM generate_series(1, $1)) AS s
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = depth });
        var ids = (long[])(await command.ExecuteScalarAsync(CancellationToken.None))!;

        for (var i = 0; i < ids.Length; i++)
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referrer_id, referral_path)
                SELECT $1, 1, 'chain' || lpad($3::text, 4, '0'), 'chainshow' || lpad($3::text, 4, '0'),
                       'AQAAAAIAAYagAAAAEPlaceholderHashForChainTestsOnly==',
                       'zz' || translate(lpad($3::text, 6, '0'), '01', 'ab'),
                       $2, coalesce((SELECT r.referral_path FROM identity.player AS r WHERE r.id = $2), ''::ltree) || text2ltree($1::text)
                """);
            insert.Parameters.Add(new NpgsqlParameter { Value = ids[i] });
            insert.Parameters.Add(new NpgsqlParameter { Value = i == 0 ? DBNull.Value : ids[i - 1], NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint });
            insert.Parameters.Add(new NpgsqlParameter { Value = i + 1 });
            await insert.ExecuteNonQueryAsync(CancellationToken.None);
        }

        return ids;
    }

    /// <summary>Signs up and asserts success.</summary>
    public async Task<SignedIn> SignUpAsync(string username, string displayName, string password = "secret123", string? inviteCode = null)
    {
        var result = await Service.SignUpAsync(new SignupRequest(username, password, displayName, inviteCode, Client), CancellationToken.None);
        Assert.True(result.Succeeded, result.Error?.Message);
        return result.Value!;
    }

    public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

    public async ValueTask DisposeAsync()
    {
        Housekeeping.Dispose();
        await Db.DisposeAsync();
    }
}
