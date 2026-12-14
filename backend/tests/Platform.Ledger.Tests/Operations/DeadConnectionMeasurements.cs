using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Npgsql;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// A MEASUREMENT, not a check (it runs only with <c>DEAD_CONNECTION=1</c>, like the benchmarks): how long the platform's
/// statements hold their caller on a connection that DIED WITHOUT A RESET — everything sent is swallowed, nothing is
/// closed (review P5.6 round 2, D2-7, and round 3, D3-1). The numbers behind <see cref="BoundedStatements"/> and
/// docs/THIET-KE-P5.md §4.8, so that they can be measured again when Npgsql, the pool's settings or a statement change.
/// </summary>
/// <remarks>
/// <para>Each statement runs through the real store and ledger, over a pool built as the hosts build theirs
/// (<see cref="DatabaseServiceCollectionExtensions.WithPlatformDefaults"/>), with a pass-through in the path
/// (<see cref="BlackHole"/>). One connection is opened and returned to the pool; the pass-through then stops
/// forwarding in both directions, closing nothing; the statement is sent with a token that is cancelled after two
/// seconds, as the round driver's budget is; the time until the call returns is the measurement. Three kinds of
/// outage, by what a connection opened AFTER it meets — which is what Npgsql's own cancel request meets:</para>
/// <list type="bullet">
/// <item><c>silent</c> — accepted and never answered (a network that swallows, a host that is gone);</item>
/// <item><c>refused</c> — refused at once (the port closed: the server's container stopped);</item>
/// <item><c>served</c> — the server answers it (only the old connection is dead).</item>
/// </list>
/// <para>Knobs: <c>DEAD_CONNECTION_STATEMENTS</c> and <c>DEAD_CONNECTION_OUTAGES</c> (comma-separated names; all when
/// unset), and <c>DEAD_CONNECTION_POOL=npgsql</c> to build the pool WITHOUT the platform's defaults — Npgsql's own 15 s
/// to connect — which is how the pool was before 2026-10-10. A run of everything takes about four minutes; do not
/// read its numbers off a machine that is busy with something else.</para>
/// <para>The second measurement (<c>DEAD_CONNECTION=keeper</c>, under a minute) is the lease's KEEPER, not one
/// statement: three connections warm in the pool, all dead at once, and renewals a renewal period apart as the round
/// driver's keeper sends them — when each began and ended, counted from the last renewal that was answered. It tells
/// whether the attempt after a dead one draws the NEXT dead connection of the pool or a new one (review P5.6 round 4,
/// D4-2): what "one dead connection" costs the keeper against its self-fence and the lease's lifetime.</para>
/// </remarks>
public sealed class DeadConnectionMeasurements(PostgresFixture fixture)
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(2);

    private static readonly (string Name, Func<Subject, CancellationToken, Task> Run)[] Statements =
    [
        ("lease renewal", (s, token) => s.Store.RenewLeaseAsync(s.Lease, TimeSpan.FromSeconds(10), token)),
        ("lease acquisition", (s, token) => s.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromSeconds(10), token)),
        ("lease offer", (s, token) => s.Store.OfferLeaseAsync(s.Lease, token)),
        ("newest round read", (s, token) => s.Store.ReadLatestRoundAsync(token)),
        ("standing read", (s, token) => s.Store.ReadStandingAsync(token)),
        ("balance read", (s, token) => s.Ledger.ReadPlayerBalancesAsync([s.PlayerId], token)),
        ("history read (the pool's default)", (s, token) => s.Store.ReadHistoryAsync(100, token)),
    ];

    private static readonly string[] Outages = ["silent", "refused", "served"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task How_long_each_statement_holds_its_caller_on_a_connection_that_died_without_a_reset()
    {
        if (Environment.GetEnvironmentVariable("DEAD_CONNECTION") != "1")
        {
            Assert.Skip("A measurement, not a CI check: runs only with DEAD_CONNECTION=1 (it waits out timeouts for minutes).");
        }

        var platform = Environment.GetEnvironmentVariable("DEAD_CONNECTION_POOL") != "npgsql";
        var statements = Chosen("DEAD_CONNECTION_STATEMENTS", Statements.Select(s => s.Name));
        var outages = Chosen("DEAD_CONNECTION_OUTAGES", Outages);
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(10_000, Ct);

        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Pool: {(platform ? "the platform's defaults" : "Npgsql's defaults")}; the caller's token is cancelled after {Budget.TotalSeconds:0} s.")
            .AppendLine("statement                            | outage  | held for | ended with");
        foreach (var (name, run) in Statements.Where(s => statements.Contains(s.Name)))
        {
            foreach (var outage in outages)
            {
                var (held, ended) = await MeasureAsync(db, platform, lease, player.Id, run, outage);
                report.AppendLine(CultureInfo.InvariantCulture, $"{name,-36} | {outage,-7} | {held.TotalSeconds,6:0.0} s | {ended}");
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        // Also where a run without a console reads it.
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "dead-connection-measurements.txt"), report.ToString(), Ct);
    }

    [Fact]
    public async Task What_the_keeper_of_the_lease_meets_when_every_pooled_connection_died_without_a_reset()
    {
        if (Environment.GetEnvironmentVariable("DEAD_CONNECTION") != "keeper")
        {
            Assert.Skip("A measurement, not a CI check: runs only with DEAD_CONNECTION=keeper (it waits out timeouts for a minute).");
        }

        var renew = TimeSpan.FromSeconds(2);
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync("host-a", Ct);
        var report = new StringBuilder()
            .AppendLine("Three warm connections, all dead at once; a renewal every 2 s after the one before it ended, each with a budget of 2 s.")
            .AppendLine("Times are from the last renewal that was answered (the keeper's own clock: its next attempt is at 2.0 s).")
            .AppendLine("outage  | attempt | began    | ended    | with");
        foreach (var outage in Chosen("DEAD_CONNECTION_OUTAGES", Outages))
        {
            var direct = new NpgsqlConnectionStringBuilder(db.AppConnectionString);
            await using var hole = new BlackHole(direct.Host!, direct.Port);
            var through = new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Host = "127.0.0.1", Port = hole.Port, MaxPoolSize = 4 }.ConnectionString;
            await using var source = NpgsqlDataSource.Create(DatabaseServiceCollectionExtensions.WithPlatformDefaults(through));
            var store = new TaiXiuRoundStore(source, TestDatabase.LedgerOver(source), TimeProvider.System, TaiXiuClassicGame.GameId);

            // Three connections in use at once, then back in the pool: three idle ones, each to die.
            var warm = new List<NpgsqlConnection>();
            for (var i = 0; i < 3; i++)
            {
                warm.Add(await source.OpenConnectionAsync(Ct));
            }

            foreach (var connection in warm)
            {
                await connection.DisposeAsync();
            }

            Assert.True(await store.RenewLeaseAsync(lease, TimeSpan.FromSeconds(10), Ct));
            var answered = Stopwatch.StartNew();
            hole.Stall(outage);
            for (var attempt = 1; attempt <= 4; attempt++)
            {
                await Task.Delay(renew, Ct);
                var began = answered.Elapsed;
                string ended;
                using (var budget = new CancellationTokenSource(Budget))
                {
                    try
                    {
                        ended = await store.RenewLeaseAsync(lease, TimeSpan.FromSeconds(10), budget.Token) ? "an answer: renewed" : "an answer: refused";
                    }
                    catch (Exception ex)
                    {
                        ended = ex.InnerException is { } inner ? $"{ex.GetType().Name} ({inner.GetType().Name})" : ex.GetType().Name;
                    }
                }

                report.AppendLine(CultureInfo.InvariantCulture, $"{outage,-7} | {attempt,7} | {began.TotalSeconds,6:0.0} s | {answered.Elapsed.TotalSeconds,6:0.0} s | {ended}");
                if (ended.StartsWith("an answer", StringComparison.Ordinal))
                {
                    break;
                }
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "dead-connection-keeper.txt"), report.ToString(), Ct);
    }

    private static async Task<(TimeSpan Held, string Ended)> MeasureAsync(
        TestDatabase db, bool platform, TaiXiuLease lease, long playerId, Func<Subject, CancellationToken, Task> run, string outage)
    {
        var direct = new NpgsqlConnectionStringBuilder(db.AppConnectionString);
        await using var hole = new BlackHole(direct.Host!, direct.Port);
        var through = new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Host = "127.0.0.1", Port = hole.Port, MaxPoolSize = 2 }.ConnectionString;
        await using var source = NpgsqlDataSource.Create(platform ? DatabaseServiceCollectionExtensions.WithPlatformDefaults(through) : through);
        var subject = new Subject(new TaiXiuRoundStore(source, TestDatabase.LedgerOver(source), TimeProvider.System, TaiXiuClassicGame.GameId), TestDatabase.LedgerOver(source), lease, playerId);

        // One connection, used and back in the pool: the statement measured goes out on it, with its reset ahead of it.
        await using (var warm = source.CreateCommand("SELECT 1"))
        {
            await warm.ExecuteScalarAsync(Ct);
        }

        hole.Stall(outage);
        using var budget = new CancellationTokenSource(Budget);
        var watch = Stopwatch.StartNew();
        string ended;
        try
        {
            await run(subject, budget.Token);
            ended = "an answer";
        }
        catch (Exception ex)
        {
            ended = ex.InnerException is { } inner ? $"{ex.GetType().Name} ({inner.GetType().Name})" : ex.GetType().Name;
        }

        return (watch.Elapsed, ended);
    }

    private static HashSet<string> Chosen(string variable, IEnumerable<string> all) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } names
            ? [.. names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)]
            : [.. all];

    private sealed record Subject(TaiXiuRoundStore Store, Platform.Infrastructure.Ledger.PostgresLedger Ledger, TaiXiuLease Lease, long PlayerId);

    /// <summary>
    /// A pass-through to the server that can stop forwarding the links it has, in both directions, without closing
    /// anything — and then meets new connections as the outage it plays would.
    /// </summary>
    private sealed class BlackHole : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly IPEndPoint _target;
        private readonly CancellationTokenSource _stop = new();
        private readonly List<TcpClient> _clients = [];
        private volatile bool _stalled;
        private volatile string _later = "served";

        public BlackHole(string host, int port)
        {
            _target = new IPEndPoint(IPAddress.Parse(host), port);
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <param name="later">What a connection opened from now on meets: "silent", "refused" or "served".</param>
        public void Stall(string later)
        {
            _later = later;
            _stalled = true;
            if (later == "refused")
            {
                _listener.Stop();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            lock (_clients)
            {
                foreach (var client in _clients)
                {
                    client.Dispose();
                }
            }

            _stop.Dispose();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    lock (_clients)
                    {
                        _clients.Add(client);
                    }

                    if (_stalled && _later == "silent")
                    {
                        // Accepted by the kernel, never served: a black hole for new connections too.
                        continue;
                    }

                    var upstream = new TcpClient();
                    await upstream.ConnectAsync(_target, _stop.Token);
                    lock (_clients)
                    {
                        _clients.Add(upstream);
                    }

                    var born = _stalled;
                    _ = PumpAsync(client, upstream, born);
                    _ = PumpAsync(upstream, client, born);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // Stopped, or refusing from now on.
            }
        }

        /// <summary>Forwards until the hole stalls; a link born after the stall is served to its end, its close included.</summary>
        private async Task PumpAsync(TcpClient from, TcpClient to, bool bornAfterStall)
        {
            var buffer = new byte[8192];
            try
            {
                while (true)
                {
                    var read = await from.GetStream().ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        return;
                    }

                    if (_stalled && !bornAfterStall)
                    {
                        // Swallowed: neither forwarded nor answered, and nothing is closed.
                        continue;
                    }

                    await to.GetStream().WriteAsync(buffer.AsMemory(0, read), _stop.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or SocketException or InvalidOperationException)
            {
                // The link ended: the server resets a cancel request's connection once it has it (so it ends here, not on a read of 0).
            }
            finally
            {
                if (bornAfterStall || !_stalled)
                {
                    // The peer closed, or reset: so does this link, both ways. A link the hole swallows is left as it is.
                    to.Close();
                    from.Close();
                }
            }
        }
    }
}
