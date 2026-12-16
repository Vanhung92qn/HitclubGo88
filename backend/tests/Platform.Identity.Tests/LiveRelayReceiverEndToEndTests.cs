using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Api.Live;
using Platform.Core.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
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

    private const string AuthStreamPath = "/api100/gameapi/public/livestream/auth-stream";

    /// <summary>What Tài Xỉu Live's page reads of its ticket (TaiXiuLiveStreamController.ts:1006-1010), and the patched client's two pages.</summary>
    private static readonly string[] TicketNames = ["streamName", "token", "provider", "url", "urlNoSound"];
    private const string StreamTokenPath = "/gw/live/c5/stream-token";
    private const string SunwinPage = "https://web.operator.test/internal/livestream_page/taixiulive_withautoplay_213_017d.html";
    private const string SunwinPageNoSound = "https://web.operator.test/internal/livestream_page/taixiulive_nosound_213_017d.html";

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

    /// <summary>
    /// A receiver of Live đời B's step L2d names its own live games on every read (docs/cong/THIET-KE-LIVE-DOI-B.md §5.2): the gen-B
    /// portals' 2305 / 2306 rounds reach its database beside the old games', and every read it sent named them.
    /// </summary>
    [Fact]
    public async Task A_receiver_that_names_its_games_mirrors_the_new_live_games_too()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var dealer = new LiveRoundStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        await dealer.OpenAsync(305, 1, now, now.AddSeconds(40), 40, false, "Lan", Ct);
        await dealer.OpenAsync(2305, 1, now, now.AddSeconds(48), 48, false, "Mai", Ct);
        await dealer.OpenAsync(2306, 1, now, now.AddSeconds(44), 44, false, "Mai", Ct);

        var line = new Line(host);
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>(
                    "SELECT coalesce(string_agg(game_id::text, ',' ORDER BY game_id), '') FROM game.live_round") == "305,2305,2306",
                "the new games' rounds on the receiver");
            await dealer.SettleAsync(2306, 1, "3", null, null, null, false, now.AddSeconds(50), Ct);
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>("SELECT coalesce(result_raw, '') FROM game.live_round WHERE game_id = 2306") == "3",
                "the new game's result on the receiver");
            Assert.NotEmpty(line.Queries);
            Assert.All(line.Queries, query => Assert.Contains($"games={Uri.EscapeDataString(LiveRelayGames.Declared)}", query, StringComparison.Ordinal));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_receivers_players_are_handed_the_sources_video_tickets_and_their_renewals_and_no_log_line_carries_one()
    {
        // Step 5 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §12): the tickets the source's broker minted reach the receiver's own API, which hands
        // them to the receiver's players as the source's does to its own — the operator's player page with them (V-B: a ticket is bound to
        // the operator's domain its page is on, never to ours, so a receiver on another domain plays it all the same).
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        await using var host = Timed(api);
        await using var receiving = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), logs);
        var receiver = receiving.Db;
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var vault = new LiveTokenVault(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        var bauCua = C5GameOptions.All.Single(g => g.GameId == 323);
        var c5Page = $"https://web.operator.test/{bauCua.VideoPage}";
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(305, "Nanocosmos", "XpjSI-tx", "ticket-305-a", now, now.AddMinutes(20), now.AddMinutes(30), SunwinPage, SunwinPageNoSound), Ct);
        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(323, "Nanocosmos", bauCua.StreamName, "ticket-323-a", now, now.AddSeconds(200), now.AddMinutes(5), c5Page, null), Ct);
        // The receiver's own switches: its games open as its owner says.
        var switches = new GameSwitchStore(receiver.App);
        Assert.NotNull(await switches.SetAsync(305, open: true, "the tests", "open", Ct));
        Assert.NotNull(await switches.SetAsync(323, open: true, "the tests", "open", Ct));
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var client = Client(receiver, new Line(host), key, logger: loggers.CreateLogger<LiveRelayClient>());
        await client.StartAsync(Ct);
        try
        {
            var players = receiving.CreateClient();
            var access = await SignUpAsync(players, "relayvid1");
            var bauCuaAsks = JsonSerializer.Serialize(new { groupId = bauCua.GroupId, streamId = bauCua.StreamName, site = "receiver.example" });

            await UntilAsync(
                async () => await SunwinTicketAsync(players, access) == "XpjSI-tx ticket-305-a Nanocosmos " + SunwinPage + " " + SunwinPageNoSound,
                "Tài Xỉu Live's ticket of the source, handed by the receiver");
            await UntilAsync(
                async () => await PostAsync(players, StreamTokenPath, bauCuaAsks, null)
                            == $$$"""{"success":1,"data":{"token":"ticket-323-a","url":"{{{c5Page}}}"}}""",
                "Bầu Cua Live's ticket of the source, handed by the receiver");

            // Renewed at the source: the receiver's players have the new one within a read.
            await vault.WriteVideoTokenAsync(
                new LiveVideoToken(305, "Nanocosmos", "XpjSI-tx", "ticket-305-b", now, now.AddMinutes(20), now.AddMinutes(30), SunwinPage, SunwinPageNoSound), Ct);
            await UntilAsync(
                async () => (await SunwinTicketAsync(players, access)).Contains("ticket-305-b", StringComparison.Ordinal), "the renewed ticket");

            // A ticket that would open a connection 20 s more at the source: by the receiver's clock it would not — none handed.
            await vault.WriteVideoTokenAsync(
                new LiveVideoToken(323, "Nanocosmos", bauCua.StreamName, "ticket-323-old", now.AddMinutes(-5), now.AddSeconds(-1), now.AddSeconds(20), c5Page, null), Ct);
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>("SELECT token FROM game.live_video_token WHERE game_id = 323") == "ticket-323-old",
                "the spent ticket on the receiver");
            Assert.Equal("""{"success":0}""", await PostAsync(players, StreamTokenPath, bauCuaAsks, null));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }

        // A ticket is a credential that rides in the page's query: no line of the source, the relay or the receiver carries one.
        Assert.NotEmpty(logs.Messages);
        Assert.DoesNotContain(logs.Messages, m => m.Contains("ticket-3", StringComparison.Ordinal));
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
    public async Task A_reply_the_receiver_cannot_use_fails_its_read_and_never_the_worker()
    {
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var now = DateTimeOffset.UtcNow;
        await new LiveRoundStore(api.Db.App).OpenAsync(GameId, 15, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        // The first reply carries no rows' lists at all (a source half upgraded, a proxy's page): its rows cannot even be walked.
        var bad = "{\"after\":null,\"next\":\"1/1:1:\",\"source_time\":\"" + now.ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                  + "\",\"system_identifier\":\"1\",\"full\":true}";
        var line = new Line(host)
        {
            Answer = () => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(bad, System.Text.Encoding.UTF8, "application/json"),
            },
        };
        var client = Client(receiver, line, key);
        await client.StartAsync(Ct);
        try
        {
            await UntilAsync(() => Task.FromResult(line.Answered >= 2), "the bad reply, and a read after it");
            await UntilAsync(async () => await PhaseAsync(receiver, 15) == "1:", "the round, read again from the source");
            Assert.False(client.ExecuteTask!.IsCompleted);
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }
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

    /// <summary>
    /// A source that ignores the games its receiver names hands every game it has (the Sunwin stack's source: the cleanup plan's R1,
    /// docs/KE-HOACH-DON-SUNWIN.md step 0.3). A receiver that serves fewer games — the four the cleanup drops gone, as after its package
    /// 2G — and whose database refuses them, as after its step 4: their rows are passed over and never written, the served games' rows are
    /// written, the passing over is logged with its games, and the cursor goes on.
    /// </summary>
    [Fact]
    public async Task Rows_of_games_the_receiver_does_not_serve_are_passed_over_and_logged_and_its_cursor_goes_on()
    {
        int[] dropped = [305, 306, 325, 329];
        var served = LiveFakeFeed.Games.Except(dropped).ToHashSet();
        var logs = new CapturedLogs();
        await using var api = new ApiOverDatabase(await fixture.CreateDatabaseAsync(), null);
        await using var host = Timed(api);
        await using var receiver = await fixture.CreateDatabaseAsync();
        var key = (await new LiveRelayConsumers(api.Db.App).AddAsync("vps-2", Ct))!;
        var dealer = new LiveRoundStore(api.Db.App);
        var vault = new LiveTokenVault(api.Db.App);
        var volta = new VoltaMatchStore(api.Db.App);
        var now = DateTimeOffset.UtcNow;
        // A row of each kind for a dropped game and for a served one.
        foreach (var game in new[] { 305, GameId })
        {
            await dealer.OpenAsync(game, 1, now, now.AddMinutes(1), 60, false, "Lan", Ct);
            await vault.WriteVideoTokenAsync(
                new LiveVideoToken(game, "Nanocosmos", $"stream-{game}", "ticket", now, now.AddMinutes(20), now.AddMinutes(30), "https://player.example/stream", null),
                Ct);
        }

        foreach (short game in new short[] { 325, 313 })
        {
            await volta.RecordMatchAsync(
                VoltaMatchSighting.Of(game, 406203, "Napoli", "Tottenham", now, null, "https://logo/home.png", null, null, "6ad3c6ba", "_{1,0}_", null)!, Ct);
            await volta.RecordFrameAsync(game, "https://player/", Ct);
        }

        // The receiver's database admits its served games only.
        var admitted = string.Join(", ", served.Order());
        await ExecuteAsOwnerAsync(
            receiver,
            $"""
            ALTER TABLE game.live_round DROP CONSTRAINT ck_live_round_game, ADD CONSTRAINT ck_live_round_game CHECK (game_id IN ({admitted}));
            ALTER TABLE game.live_video_token DROP CONSTRAINT ck_live_video_token_game, ADD CONSTRAINT ck_live_video_token_game CHECK (game_id IN ({admitted}));
            ALTER TABLE game.volta_match DROP CONSTRAINT volta_match_game_id_check, ADD CONSTRAINT volta_match_game_id_check CHECK (game_id IN ({admitted}));
            ALTER TABLE game.volta_feed DROP CONSTRAINT volta_feed_game_id_check, ADD CONSTRAINT volta_feed_game_id_check CHECK (game_id IN ({admitted}));
            """);
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var line = new Line(host) { WithoutGames = true };
        var client = Client(receiver, line, key, logger: loggers.CreateLogger<LiveRelayClient>(), served: served);
        await client.StartAsync(Ct);
        try
        {
            const string ServedRows =
                """
                SELECT concat_ws(' ',
                  (SELECT string_agg(concat(game_id, ':', session_id), ',' ORDER BY game_id, session_id) FROM game.live_round),
                  (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.live_video_token),
                  (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.volta_match),
                  (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.volta_feed))
                """;
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>(ServedRows) == $"{GameId}:1 {GameId} 313 313"
                            && await receiver.ScalarAsync<long>("SELECT count(*) FROM game.live_relay_cursor") == 1,
                "the served games' rows on the receiver, and its cursor saved", seconds: 30);
            var first = await receiver.ScalarAsync<string>("SELECT cursor FROM game.live_relay_cursor");

            // The source's next rounds: the served one written, the dropped one passed over, the cursor past both.
            await dealer.OpenAsync(305, 2, now, now.AddMinutes(1), 60, false, "Lan", Ct);
            await dealer.OpenAsync(GameId, 2, now, now.AddMinutes(1), 60, false, "Lan", Ct);
            await UntilAsync(
                async () => await receiver.ScalarAsync<string>(ServedRows) == $"{GameId}:1,{GameId}:2 {GameId} 313 313"
                            && await receiver.ScalarAsync<string>("SELECT cursor FROM game.live_relay_cursor") != first,
                "the next served round on the receiver, and its cursor past it", seconds: 30);

            Assert.Contains(line.Queries, query => !query.Contains(LiveRelayGames.QueryName + "=", StringComparison.Ordinal));
            Assert.Equal(
                "0 0 0 0",
                await receiver.ScalarAsync<string>(
                    """
                    SELECT concat_ws(' ',
                      (SELECT count(*) FROM game.live_round WHERE game_id IN (305, 306, 325, 329)),
                      (SELECT count(*) FROM game.live_video_token WHERE game_id IN (305, 306, 325, 329)),
                      (SELECT count(*) FROM game.volta_match WHERE game_id IN (305, 306, 325, 329)),
                      (SELECT count(*) FROM game.volta_feed WHERE game_id IN (305, 306, 325, 329)))
                    """));
        }
        finally
        {
            await client.StopAsync(CancellationToken.None);
        }

        // The first read's four rows of the dropped games, logged with their games; no read failed.
        Assert.Contains(logs.Messages, m => m.Contains("Live relay: 4 row(s) of games this server does not serve (305,325) passed over", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("a read or its rows failed", StringComparison.Ordinal));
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

    private static LiveRelayApplier Applier(TestDatabase receiver, IReadOnlySet<int>? served = null) =>
        new(new LiveRoundStore(receiver.App), new LiveTokenVault(receiver.App), new VoltaMatchStore(receiver.App)) { Served = served ?? LiveFakeFeed.Games };

    private static LiveRelayClient Client(
        TestDatabase receiver,
        Line line,
        string key,
        TimeProvider? time = null,
        NpgsqlDataSource? dataSource = null,
        ILogger<LiveRelayClient>? logger = null,
        IReadOnlySet<int>? served = null) =>
        new(
            dataSource ?? receiver.App,
            new OneClient(new HttpClient(line)),
            Applier(receiver, served),
            new VoltaMatchStore(receiver.App),
            Options.Create(new LiveOptions { Mode = LiveMode.Relay, Relay = { Url = "http://localhost", Key = key } }),
            time ?? TimeProvider.System,
            logger ?? NullLogger<LiveRelayClient>.Instance);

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

    private static async Task<string> SignUpAsync(HttpClient client, string username)
    {
        using var response = await client.PostAsJsonAsync("/id", new { command = "register", username, password = "secret123", displayName = username + "x" }, Ct);
        using var reply = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return reply.RootElement.GetProperty("data").GetProperty("accessToken").GetString()!;
    }

    /// <summary>A POST as the client sends it (an access token raw, no "Bearer"), its body.</summary>
    private static async Task<string> PostAsync(HttpClient client, string path, string body, string? authorization)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await client.SendAsync(request, Ct);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>What Tài Xỉu Live's page reads of auth-stream (status 0: its stream, ticket, provider and two pages), or its status.</summary>
    private static async Task<string> SunwinTicketAsync(HttpClient client, string access)
    {
        using var reply = JsonDocument.Parse(await PostAsync(client, AuthStreamPath, """{"gameId":305,"platformId":5}""", access));
        var root = reply.RootElement;
        if (root.GetProperty("status").GetInt32() != 0)
        {
            return "status " + root.GetProperty("status").GetInt32();
        }

        var data = root.GetProperty("data");
        return string.Join(" ", TicketNames.Select(name => data.GetProperty(name).GetString()));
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
        private int _answer;

        public volatile bool Cut;

        /// <summary>Whether the source is sent no list of the receiver's games: a source older than the list, or one that ignores it.</summary>
        public bool WithoutGames { get; init; }

        /// <summary>A reply of the test's own, given once in place of the source's.</summary>
        public Func<HttpResponseMessage>? Answer { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public int Answered => Volatile.Read(ref _answered);

        public int Failed => Volatile.Read(ref _failed);

        /// <summary>The query of every call sent, in order.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Queries { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            if (WithoutGames && request.RequestUri is { } uri)
            {
                var kept = uri.Query.TrimStart('?').Split('&').Where(item => !item.StartsWith(LiveRelayGames.QueryName + "=", StringComparison.Ordinal));
                request.RequestUri = new UriBuilder(uri) { Query = string.Join('&', kept) }.Uri;
            }

            Queries.Enqueue(request.RequestUri?.Query ?? "");
            if (Cut)
            {
                Interlocked.Increment(ref _failed);
                throw new HttpRequestException("test: the line to the source is cut");
            }

            if (Answer is { } answer && Interlocked.Exchange(ref _answer, 1) == 0)
            {
                Interlocked.Increment(ref _answered);
                return answer();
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
