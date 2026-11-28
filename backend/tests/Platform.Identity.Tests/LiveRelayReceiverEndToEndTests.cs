using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Api.Live;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Infrastructure.Games.Volta;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.Live.Relay;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Identity.Tests;

/// <summary>
/// A relay end to end on two real databases (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, the lead's item 8): the source is the real API over its
/// database, its Dealer the feeds' store (a fake Dealer); the receiver is the worker's <see cref="LiveRelayClient"/> over another database,
/// with our live money layer playing on it (<see cref="LiveWorld"/>). The mirror matches column by column, our round plays to its settlement,
/// a differing result is kept as a conflict, a cut source voids on time, a clock 3 s off opens nothing — and one applier a database, a read
/// whose rows fail read again, a restored source's full read applied.
/// </summary>
public sealed class LiveRelayReceiverEndToEndTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_receiver_mirrors_its_source_plays_our_round_on_it_to_its_settlement_and_keeps_a_differing_result_as_a_conflict()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var dealer = new LiveRoundStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        await dealer.OpenWithKeyAsync(GameId, 7, "77777-7", now, now.AddMinutes(1), 60, false, "Lan", Ct);
        await dealer.RecordJackpotAsync(GameId, 7, new LiveJackpotSighting(Amount: 5_000_000), Ct);
        await new LiveTokenVault(api.Db.App).WriteVideoTokenAsync(
            new LiveVideoToken(305, "Nanocosmos", "stream-305", "ticket", now, now.AddMinutes(20), now.AddMinutes(30), "https://player.example/stream", null), Ct);
        var volta = new VoltaMatchStore(api.Db.App);
        await volta.RecordMatchAsync(
            VoltaMatchSighting.Of(313, 406203, "Napoli", "Tottenham", now, null, "https://logo/home.png", null, null, "6ad3c6ba", "_{1,0}_", null)!, Ct);
        await volta.RecordFrameAsync(313, "https://player/", Ct);
        await volta.RecordJackpotAsync(325, 7_000, "1,2,3,4,5", false, Ct);

        var line = new Line(host);
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilMirroredAsync(api.Db, receiver);

            // Our round on the Dealer's, bets, its close; the Dealer's result through the relay; settled on it.
            var world = await LiveWorld.CreateAsync(receiver, Ct);
            var lease = await world.LeaseAsync(cancellationToken: Ct);
            var round = await world.Store.OpenNextAsync(lease, Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
            Assert.Equal(7, round.SessionId);
            var alice = await world.Players.PlayerAsync(Funds, Ct);
            await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
            await world.CloseAsync(lease, round.Id, Ct);
            Assert.Equal(LiveSettleResult.Settled, (await dealer.SettleAsync(GameId, 7, "A", null, null, null, false, now.AddSeconds(55), Ct)).Result);
            await UntilAsync(async () => await PhaseAsync(receiver, 7) == "2:A", "the Dealer's result on the receiver");
            Assert.Equal(LiveRoundDue.Settle, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
            Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
            Assert.Equal(await RecordedAsync(api.Db, 7), await RecordedAsync(receiver, 7));

            // The source's result changed after it was handed (a restore, a migration of its form): a conflict here, never applied.
            await AsOwnerAsync(
                api.Db,
                $"UPDATE game.live_round SET result_raw = 'B', written_xid = pg_current_xact_id() WHERE game_id = {GameId} AND session_id = 7");
            await UntilAsync(
                async () => await receiver.ScalarAsync<long>(
                    $"SELECT count(*) FROM game.live_round_conflict WHERE game_id = {GameId} AND session_id = 7 AND incoming_raw = 'B' AND stored_raw = 'A'") == 1,
                "the conflict on the receiver");
            Assert.Equal("2:A", await PhaseAsync(receiver, 7));
            Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_receiver_cut_from_its_source_voids_our_round_on_time_and_a_result_that_comes_after_pays_nothing()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var dealer = new LiveRoundStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        await dealer.OpenAsync(GameId, 8, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        var line = new Line(host);
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(async () => await PhaseAsync(receiver, 8) == "1:", "the Dealer's round on the receiver");
            var world = await LiveWorld.CreateAsync(receiver, Ct);
            var lease = await world.LeaseAsync(cancellationToken: Ct);
            var round = await world.Store.OpenNextAsync(lease, Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
            var alice = await world.Players.PlayerAsync(Funds, Ct);
            await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));

            // The source is cut: the receiver's reads fail; the Dealer's result never comes in time; our round voids as a stalled feed's does.
            line.Cut = true;
            var calls = line.Calls;
            await UntilAsync(() => Task.FromResult(line.Failed > 0), "a failed read");
            await world.CloseAsync(lease, round.Id, Ct);
            await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);
            Assert.Equal(LiveRoundDue.FreezeNoResult, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
            Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
            Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));
            Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));

            // The line back, the result with it: on the mirror, and it pays nothing.
            Assert.Equal(LiveSettleResult.Settled, (await dealer.SettleAsync(GameId, 8, "A", null, null, null, false, now, Ct)).Result);
            line.Cut = false;
            await UntilAsync(async () => await PhaseAsync(receiver, 8) == "2:A", "the late result on the receiver");
            Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
            Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
            Assert.True(line.Calls > calls);
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_receiver_whose_clock_is_three_seconds_off_takes_no_new_round_and_opens_none()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var now = DateTimeOffset.UtcNow;
        await new LiveRoundStore(api.Db.App).OpenAsync(GameId, 9, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        var line = new Line(host);
        // The receiver's clock 3 s slow: the source's reads 3 s ahead of it.
        var client = Client(receiver, line, key, new OffsetTime(TimeSpan.FromSeconds(-3)));
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(() => Task.FromResult(line.Answered >= 2 && client.Clock.Skew is not null), "two reads measured");
            Assert.InRange(client.Clock.Skew!.Value, TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(3.5));
            Assert.False(client.Clock.NewRoundsAllowed);
            Assert.Equal("", await PhaseAsync(receiver, 9));
            var world = await LiveWorld.CreateAsync(receiver, Ct);
            Assert.Null(await world.Store.OpenNextAsync(await world.LeaseAsync(cancellationToken: Ct), Timing, Ct));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Two_clients_on_one_database_one_applies_and_the_other_waits_for_the_lock_and_takes_over_when_it_is_let_go()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var consumers = new LiveRelayConsumers(api.Db.App);
        var dealer = new LiveRoundStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        await dealer.OpenAsync(GameId, 10, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        // Two workers — a deploy's overlap, one run by mistake — each with a key of its own (the source would let a key one call at a time).
        var (first, second) = (new Line(host), new Line(host));
        var clients = new[]
        {
            Client(receiver, first, (await consumers.AddAsync("vps-2", Ct))!),
            Client(receiver, second, (await consumers.AddAsync("vps-2b", Ct))!),
        };
        await Task.WhenAll(clients.Select(c => c.StartAsync(Ct)));
        try
        {
            await UntilAsync(async () => await PhaseAsync(receiver, 10) == "1:" && first.Answered + second.Answered >= 3, "the round applied, and reads after it");
            await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            var (holder, waiter) = first.Calls > 0 ? (0, 1) : (1, 0);
            var lines = new[] { first, second };
            Assert.Equal(0, lines[waiter].Calls);
            Assert.Equal(1L, await LocksAsync(receiver));

            // The holder stops: the other takes the lock within its retry, and the next change comes through it.
            await clients[holder].StopAsync(CancellationToken.None);
            await dealer.OpenAsync(GameId, 11, now, now.AddMinutes(1), 60, false, "Lan", Ct);
            await UntilAsync(async () => await PhaseAsync(receiver, 11) == "1:", "the next round, through the other client", seconds: 30);
            Assert.True(lines[waiter].Calls > 0);
        }
        finally
        {
            foreach (var client in clients)
            {
                await client.StopAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task A_client_that_stops_lets_its_lock_go_though_its_pool_keeps_the_connection()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var now = DateTimeOffset.UtcNow;
        await new LiveRoundStore(api.Db.App).OpenAsync(GameId, 14, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        // The client's own pool, kept open after it stops: a session lock on a connection handed back to a pool outlives the hand-back
        // (the pool resets the session at the connection's next use) — a worker whose loop restarts on a failed read would wait on itself.
        await using var pool = NpgsqlDataSource.Create(receiver.AppConnectionString);
        var line = new Line(host);
        var client = Client(receiver, line, key, dataSource: pool);
        await client.StartAsync(Ct);
        await UntilAsync(async () => await PhaseAsync(receiver, 14) == "1:", "the round applied");
        Assert.Equal(1L, await LocksAsync(receiver));

        await client.StopAsync(CancellationToken.None);
        Assert.Equal(0L, await LocksAsync(receiver));
    }

    [Fact]
    public async Task A_read_whose_rows_fail_is_read_again_from_the_saved_cursor_until_they_go_through()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var now = DateTimeOffset.UtcNow;
        // Written once at the source: if the receiver passes it over, nothing hands it again.
        await new LiveRoundStore(api.Db.App).OpenAsync(GameId, 12, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        // The receiver's writes of it fail (a worker that dies half way, a database that refuses for a while).
        await ExecuteAsOwnerAsync(
            receiver,
            """
            CREATE FUNCTION game.test_refuse_round() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'test: the round does not go through'; END $$;
            CREATE TRIGGER trg_test_refuse_round BEFORE INSERT ON game.live_round FOR EACH ROW EXECUTE FUNCTION game.test_refuse_round();
            """);
        var line = new Line(host);
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(() => Task.FromResult(line.Answered >= 2), "the read, and the same read again");
            Assert.Equal(0L, await receiver.ScalarAsync<long>("SELECT count(*) FROM game.live_relay_cursor"));

            await ExecuteAsOwnerAsync(receiver, "DROP TRIGGER trg_test_refuse_round ON game.live_round");
            await UntilAsync(async () => await PhaseAsync(receiver, 12) == "1:", "the round, once its write goes through");
            await UntilAsync(async () => await receiver.ScalarAsync<long>("SELECT count(*) FROM game.live_relay_cursor") == 1, "the cursor saved");
            await UntilMirroredAsync(api.Db, receiver);
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_source_restored_into_a_new_cluster_has_its_full_read_applied_over_the_receivers_marks()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var dealer = new LiveRoundStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        await dealer.OpenAsync(GameId, 13, now, now.AddMinutes(1), 60, false, "Before", Ct);
        var source = new LiveRelaySource(api.Db.App, NullLogger<LiveRelaySource>.Instance);
        var before = await source.ReadAsync(null, Ct);
        await using (var connection = await receiver.App.OpenConnectionAsync(Ct))
        {
            Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await Applier(receiver).ApplyAsync(connection, before, false, true, Ct));
            // What the receiver was left with by its source's old cluster: that cluster's cursor, and marks above anything the new one writes.
            await LiveRelayCursors.SaveAsync(connection, "1", "1/" + before.Next.Split('/')[1], Ct);
        }

        await ExecuteAsOwnerAsync(receiver, "UPDATE game.live_round SET relay_xid = '900000000000000'::xid8");
        await dealer.OpenAsync(GameId, 13, now, now.AddMinutes(1), 60, false, "After", Ct);
        var line = new Line(host);
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>($"SELECT dealer_name FROM game.live_round WHERE game_id = {GameId} AND session_id = 13") == "After",
                "the restored source's row over the receiver's mark");
            await UntilMirroredAsync(api.Db, receiver);
            Assert.Equal(before.SystemIdentifier, await receiver.ScalarAsync<string>("SELECT system_identifier FROM game.live_relay_cursor"));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>The source's endpoint answering fast: a read every 100 ms, a long poll of a second at most.</summary>
    private static WebApplicationFactory<Program> Timed(ApiOverDatabase api) =>
        api.WithWebHostBuilder(web => web.ConfigureServices(
            services => services.AddSingleton(new LiveRelayTimings(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1)))));

    private static LiveRelayApplier Applier(TestDatabase receiver) =>
        new(new LiveRoundStore(receiver.App), new LiveTokenVault(receiver.App), new VoltaMatchStore(receiver.App));

    private static LiveRelayClient Client(TestDatabase receiver, Line line, string key, TimeProvider? time = null, NpgsqlDataSource? dataSource = null) =>
        new(
            dataSource ?? receiver.App,
            new OneClient(new HttpClient(line)),
            Applier(receiver),
            new VoltaMatchStore(receiver.App),
            Options.Create(new LiveOptions { Mode = LiveMode.Relay, Relay = { Url = "http://localhost", Key = key } }),
            time ?? TimeProvider.System,
            NullLogger<LiveRelayClient>.Instance);

    private static async Task UntilMirroredAsync(TestDatabase source, TestDatabase receiver) =>
        await UntilAsync(
            async () => await RelayMirror.RowsAsync(source.App, Ct) == await RelayMirror.RowsAsync(receiver.App, Ct)
                        && await RelayMirror.MarksAsync(source.App, "written_xid", Ct) == await RelayMirror.MarksAsync(receiver.App, "relay_xid", Ct),
            "the receiver's mirror equal to its source's, column by column");

    private static async Task UntilAsync(Func<Task<bool>> done, string what, int seconds = 20)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(seconds);
        while (!await done())
        {
            if (DateTimeOffset.UtcNow > until)
            {
                Assert.Fail($"Not within {seconds} s: {what}.");
            }

            await Task.Delay(100, Ct);
        }
    }

    /// <summary>The relay's advisory lock as held on the receiver's cluster.</summary>
    private static Task<long> LocksAsync(TestDatabase receiver) =>
        receiver.ScalarAsync<long>(
            $"SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND granted AND ((classid::bigint << 32) | objid::bigint) = {LiveRelayClient.LockKey}");

    /// <summary>A round's phase and result on <paramref name="db"/>: '' when it has no such row.</summary>
    private static Task<string> PhaseAsync(TestDatabase db, long session) =>
        db.ScalarAsync<string>(
            $"SELECT coalesce((SELECT concat(phase, ':', result_raw) FROM game.live_round WHERE game_id = {GameId} AND session_id = {session}), '')");

    private static Task<string> RecordedAsync(TestDatabase db, long session) =>
        db.ScalarAsync<string>($"SELECT result_recorded_at::text FROM game.live_round WHERE game_id = {GameId} AND session_id = {session}");

    /// <summary>A write no role of the game may make, as the owner with the triggers off (the stamp included: the statement sets it).</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await write.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task ExecuteAsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The line to the source: counts the calls and their answers, and can be cut (a read then fails as a dead source's does).</summary>
    private sealed class Line(WebApplicationFactory<Program> host) : DelegatingHandler(host.Server.CreateHandler())
    {
        private int _calls;
        private int _answered;
        private int _failed;

        public volatile bool Cut;

        public int Calls => Volatile.Read(ref _calls);

        public int Answered => Volatile.Read(ref _answered);

        public int Failed => Volatile.Read(ref _failed);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (Cut)
            {
                Interlocked.Increment(ref _failed);
                throw new HttpRequestException("test: the line to the source is cut");
            }

            var response = await base.SendAsync(request, cancellationToken);
            Interlocked.Increment(ref _answered);
            return response;
        }
    }

    private sealed class OneClient(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    /// <summary>The system's clock moved by <paramref name="offset"/>: a receiving server whose clock is off.</summary>
    private sealed class OffsetTime(TimeSpan offset) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + offset;
    }
}
