using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Hit;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Hit;

/// <summary>
/// The HITCLUB feed's betting windows (docs/cong/THIET-KE-LIVE-DOI-B.md §3 item 5, §4 L2c): a round written by it always has its
/// close — what the frame says is left of betting, or now when betting is over — and its window in seconds. Before, a round first
/// seen in a state frame (the answer to every subscribe, so again on every reconnect) was written with no close and its window in
/// milliseconds where seconds belong: a betting window of ~13 hours on a round the upstream had closed.
/// </summary>
public sealed class HitFeedWindowTests(PostgresFixture fixture)
{
    /// <summary>Generation-B Live Tài Xỉu (V587), the game the HITCLUB source feeds on the portals.</summary>
    private const short Game = 2305;

    private const long Funds = 1_000_000;

    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{"cmd":15005,"sid":9,"tFB":48000,"rmTSed":47000}""", 47.0, 48)]
    [InlineData("""{"cmd":15005,"sid":9,"tFB":48000}""", 48.0, 48)]
    [InlineData("""{"cmd":15005,"sid":9,"rmTSed":30500}""", 30.5, null)]
    [InlineData("""{"cmd":15005,"sid":9,"tFB":0,"rmTSed":-5}""", 0.0, null)]
    [InlineData("""{"cmd":15005,"sid":9}""", 0.0, null)]
    public void An_opening_frame_closes_betting_at_what_it_says_is_left_and_gives_its_window_in_seconds(string frame, double closesIn, int? timeBet)
    {
        using var body = JsonDocument.Parse(frame);
        var window = HitFeedClient.OpenWindow(body.RootElement, Now);

        Assert.Equal(Now.AddSeconds(closesIn), window.CloseAt);
        Assert.Equal(timeBet, window.TimeBet);
    }

    [Theory]
    [InlineData("""{"cmd":15000,"sid":9,"gS":2,"rmT":20000,"tFB":48000}""", 20.0, 48)]
    [InlineData("""{"cmd":14000,"sid":9,"gS":2,"rmT":20000,"tFB":30000}""", 20.0, 30)]
    [InlineData("""{"cmd":15000,"sid":9,"gS":2,"rmT":0,"tFB":48000}""", 0.0, 48)]
    [InlineData("""{"cmd":15000,"sid":9,"gS":1,"rmT":20000,"tFB":48000}""", 0.0, 48)]
    [InlineData("""{"cmd":15000,"sid":9,"gS":3,"rmT":9000,"tFB":48000}""", 0.0, 48)]
    [InlineData("""{"cmd":15000,"sid":9,"rmT":20000}""", 0.0, null)]
    public void A_state_frame_has_betting_open_only_in_state_2_with_time_left(string frame, double closesIn, int? timeBet)
    {
        using var body = JsonDocument.Parse(frame);
        var window = HitFeedClient.StateWindow(body.RootElement, Now);

        Assert.Equal(Now.AddSeconds(closesIn), window.CloseAt);
        Assert.Equal(timeBet, window.TimeBet);
    }

    [Fact]
    public void A_state_frame_told_again_never_moves_a_rounds_close_later_and_an_opening_frame_sets_it()
    {
        var memory = new HitFeedMemory();
        var close = Now.AddSeconds(30);

        Assert.Equal(close, memory.Opened(7, close));
        Assert.Equal(close, memory.Seen(7, close.AddSeconds(25)));   // a reconnect's state frame saying more is left: kept
        Assert.Equal(close.AddSeconds(-4), memory.Seen(7, close.AddSeconds(-4))); // saying less: taken
        Assert.Equal(close.AddSeconds(90), memory.Seen(8, close.AddSeconds(90))); // another round: its own
        Assert.Equal(close.AddSeconds(120), memory.Opened(8, close.AddSeconds(120))); // a round's opening frame sets its close
    }

    [Fact]
    public async Task A_round_opened_by_its_opening_frame_has_its_window_in_seconds_ending_at_its_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: Game);
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15005,"sid":101,"tFB":48000,"rmTSed":48000,"iJp":false,"dlN":"An"}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });

        await RunFeedAsync(world, upstream, async () =>
        {
            await WaitAsync(db, $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND session_id = 101");
            Assert.Equal(48, await db.ScalarAsync<int>($"SELECT time_bet FROM game.live_round WHERE game_id = {Game} AND session_id = 101"));
            var skew = await ClockSkewAsync(db);
            var drift = await db.ScalarAsync<double>(
                $"SELECT extract(epoch FROM first_seen_at + time_bet * interval '1 second' - bet_close_at)::float8 FROM game.live_round WHERE game_id = {Game} AND session_id = 101");
            Assert.True(Math.Abs(drift - skew) <= 1, $"first seen + time_bet is {drift} s off the close, the clocks {skew} s apart");
        });
    }

    [Fact]
    public async Task A_round_first_seen_in_a_state_frame_betting_closes_at_what_is_left_and_a_bet_past_it_is_refused_with_nothing_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: Game);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15000,"sid":202,"gS":2,"rmT":20000,"tFB":48000,"htr":[]}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });

        await RunFeedAsync(world, upstream, async () =>
        {
            await WaitAsync(db, $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND session_id = 202");
            var round = await world.Store.OpenNextAsync(lease, Timing, Ct);
            Assert.NotNull(round);

            // Ours closes the margin before what the frame said was left: 20 s from when the feed first saw the round.
            var skew = await ClockSkewAsync(db);
            var closesIn = await db.ScalarAsync<double>(
                $"SELECT extract(epoch FROM r.closes_at - l.first_seen_at)::float8 FROM game.live_bet_round r JOIN game.live_round l USING (game_id, session_id) WHERE r.id = {round.Id}");
            var expected = 20 - Timing.CloseMargin.TotalSeconds - skew;
            Assert.True(Math.Abs(closesIn - expected) <= 1, $"our round closes {closesIn} s after the round was first seen, not ~{expected} s (clocks {skew} s apart)");

            // 25 s on, a bet is refused and nothing is written.
            var alice = await world.Players.PlayerAsync(Funds, Ct);
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
            var request = Request(alice, (A, 10_000));
            var outcome = await world.BetAsync(round.Id, Ct, request);
            Assert.Equal(LiveBetRefusal.RoundClosed, outcome.Answers[request.RequestId].Refusal);
            Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
            Assert.Equal(0L, await world.TransactionsAsync(round.Id));
        });
    }

    [Fact]
    public async Task A_round_first_seen_in_a_state_frame_past_its_betting_opens_no_round_of_ours()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: Game);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15000,"sid":303,"gS":1,"rmT":20000,"tFB":48000,"htr":[]}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });

        await RunFeedAsync(world, upstream, async () =>
        {
            await WaitAsync(db, $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND session_id = 303");
            var skew = await ClockSkewAsync(db);
            var closedAfter = await db.ScalarAsync<double>(
                $"SELECT coalesce(extract(epoch FROM bet_close_at - first_seen_at), 'Infinity')::float8 FROM game.live_round WHERE game_id = {Game} AND session_id = 303");
            Assert.True(closedAfter + skew <= 1, $"betting closes {closedAfter} s after the round was first seen (clocks {skew} s apart; Infinity: no close)");
            Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));
        });
    }

    [Fact]
    public async Task A_reconnect_in_the_middle_of_a_round_never_makes_its_betting_last_longer()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, game: Game);
        var connection = 0;
        await using var upstream = await FakeLiveUpstream.StartAsync(async (socket, ready, ct) =>
        {
            var sending = await HitUpstream.HandshakeAsync(socket, ct);
            ready();
            if (Interlocked.Increment(ref connection) == 1)
            {
                // The round opens with 30 s to bet; then the socket drops.
                await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15005,"sid":404,"tFB":48000,"rmTSed":30000,"dlN":"A"}]""", ct);
                await Task.Delay(300, ct);
                await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "bye", ct);
                return;
            }

            // The reconnect's state frame says more is left than the round had: never believed.
            await FakeLiveUpstream.SendAsync(sending, socket, """[5,{"cmd":15000,"sid":404,"gS":2,"rmT":60000,"tFB":48000,"dlN":"B","htr":[]}]""", ct);
            await HitUpstream.HoldAsync(socket, ct);
        });

        await RunFeedAsync(world, upstream, async () =>
        {
            await WaitAsync(db, $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND session_id = 404");
            var close = $"SELECT coalesce(extract(epoch FROM bet_close_at), -1)::float8 FROM game.live_round WHERE game_id = {Game} AND session_id = 404";
            var first = await db.ScalarAsync<double>(close);
            await WaitAsync(db, $"SELECT count(*) FROM game.live_round WHERE game_id = {Game} AND session_id = 404 AND dealer_name = 'B'");

            var after = await db.ScalarAsync<double>(close);
            Assert.True(first > 0, "the opening frame wrote no close");
            Assert.True(after > 0 && after <= first, string.Create(CultureInfo.InvariantCulture, $"the close moved from {first} to {after} (-1: none)"));
        });
    }

    private static async Task RunFeedAsync(LiveWorld world, FakeLiveUpstream upstream, Func<Task> check)
    {
        var feed = new HitFeedClient(world.Mirror, SunwinProxy.From(null), TimeProvider.System, NullLogger<HitFeedClient>.Instance);
        using var stop = new CancellationTokenSource();
        var running = feed.RunAsync(HitGame.TaiXiu(Game, "https://hit.test"), HitUpstream.Seeds(Game, upstream), stop.Token);
        try
        {
            await check();
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await running.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            }
            catch (OperationCanceledException)
            {
                // The feed ends with its cancellation.
            }
        }
    }

    /// <summary>
    /// The database's clock less this machine's, in seconds. The feed stamps a round's close with this machine's clock
    /// (<see cref="TimeProvider.System"/>, <see cref="RunFeedAsync"/>), the database its first sight with its own (<c>now()</c>): one clock on
    /// production (one Linux host), but on the Windows workstation the PostgreSQL container's Docker VM ran 1.0–1.3 s behind Windows (measured
    /// 2026-12-14 with <c>clock_timestamp()</c> between two readings of the machine's clock) — past these tests' 1 s, so they were red 2 runs in 3.
    /// </summary>
    private static async Task<double> ClockSkewAsync(TestDatabase db)
    {
        var before = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;
        var database = await db.ScalarAsync<double>("SELECT extract(epoch FROM clock_timestamp())::float8");
        var after = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0;
        return database - ((before + after) / 2);
    }

    private static async Task WaitAsync(TestDatabase db, string count)
    {
        for (var waited = TimeSpan.Zero; await db.ScalarAsync<long>(count) < 1; waited += TimeSpan.FromMilliseconds(100))
        {
            Assert.True(waited < TimeSpan.FromSeconds(20), $"Not seen in 20 s: {count}");
            await Task.Delay(100, Ct);
        }
    }
}
