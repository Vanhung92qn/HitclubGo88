using System.Globalization;
using System.Net.WebSockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// A C5 Dealer round's lock and lightning (live-core-11; the owner, 2026-11-18: Roulette C5 435 pays its straights by the Dealer's
/// multiplier of the round) on real PostgreSQL, through the runtime role. The Dealer locks, then names the multipliers — maybe a frame
/// late ('{}' first: Baccarat Long Bảo, capture of 17/11) —, so: the lock is kept once, from the first frame past betting; the lightning
/// shown may change until the result; the result is written with the multipliers of its own frame ('&lt;result&gt;|&lt;lightning&gt;'), and
/// kept; no round of ours opens and no bet is taken once the round is locked — by the store, and by the database behind it (V451),
/// whatever races — and the round pays by its lightning, once.
/// </summary>
public sealed class LiveLightningTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>The tests' lucky A: a winning A pays three times its stake (LiveWorld.TestRules with lightning).</summary>
    private const string LuckyA = "a=3";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // -----------------------------------------------------------------------------------------------------------------
    // The mirror
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_lock_is_kept_once_the_lightning_shown_may_change_and_the_result_brings_the_final_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);

        // A round not seen open: nothing created for it.
        Assert.False(await world.DealerLocksAsync(7, LuckyA, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round"));

        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        Assert.True(await world.DealerLocksAsync(7, null, Ct));
        var lockedAt = await LockedAtAsync(db, world, 7);
        Assert.Equal("1 - -", await MirrorAsync(db, world, 7));

        // Shown '{}' first, then the multipliers a frame later: the lightning shown changes, the lock stays as first seen.
        Assert.True(await world.DealerLocksAsync(7, "", Ct));
        Assert.Equal("1 - ", await MirrorAsync(db, world, 7));
        Assert.True(await world.DealerLocksAsync(7, LuckyA, Ct));
        Assert.Equal("1 - a=3", await MirrorAsync(db, world, 7));
        Assert.Equal(lockedAt, await LockedAtAsync(db, world, 7));

        // The result with its own multipliers.
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.Settled, "A|a=3"), await world.DealerResultWithLightningAsync(7, "A", LuckyA, Ct));
        // Once the result is in, a lock changes nothing.
        Assert.False(await world.DealerLocksAsync(7, "a=9", Ct));
        // The same again (the 'starting' frame, the history): a harmless repeat. Contradicted: recorded, never applied.
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadySameResult, "A|a=3"), await world.DealerResultWithLightningAsync(7, "A", LuckyA, Ct));
        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.AlreadyDifferentResult, "A|a=3"), await world.DealerResultWithLightningAsync(7, "A", "a=9", Ct));
        Assert.Equal("A|a=9 > A|a=3", await db.ScalarAsync<string>("SELECT incoming_raw || ' > ' || stored_raw FROM game.live_round_conflict"));
        Assert.Equal("2 A|a=3 a=3", await MirrorAsync(db, world, 7));
        Assert.Equal(lockedAt, await LockedAtAsync(db, world, 7));
    }

    /// <summary>
    /// What the pages were shown is not what the round pays by: the multipliers of the result's own frame are — the case of a lightning
    /// that came a frame late ('{}' shown at the lock).
    /// </summary>
    [Fact]
    public async Task The_result_is_written_with_the_lightning_of_its_own_frame_whatever_was_shown_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        await world.DealerOpensAsync(8, TimeSpan.FromMinutes(1), Ct);
        await world.DealerLocksAsync(8, "", Ct);

        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.Settled, "A|a=3"), await world.DealerResultWithLightningAsync(8, "A", LuckyA, Ct));
        Assert.Equal("2 A|a=3 a=3", await MirrorAsync(db, world, 8));
    }

    [Fact]
    public async Task A_round_first_seen_in_a_history_row_is_written_locked_and_a_result_that_holds_the_separator_reads_back_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);

        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.Settled, "A|a=2"), await world.DealerResultWithLightningAsync(9, "A", "a=2", Ct));
        Assert.Equal("2 A|a=2 a=2", await MirrorAsync(db, world, 9));
        Assert.NotNull(await LockedAtAsync(db, world, 9));

        // Baccarat Long Bảo's result holds the separator of its own: composed on the last one, read back whole.
        const string LongBao = "s4v5-s1v9|s2v12-s2v8|banker::1.95-banker_dragon:natural_win:2";
        var settled = await world.DealerResultWithLightningAsync(10, LongBao, "player_pair=20", Ct);
        Assert.Equal($"{LongBao}|player_pair=20", settled.StoredResultRaw);
        Assert.True(LiveLightning.TryRead(settled.StoredResultRaw, out var result, out var lightning));
        Assert.Equal((LongBao, "player_pair", 20), (result, lightning.Single().Key, lightning.Single().Value));
    }

    [Fact]
    public async Task The_database_keeps_the_lock_once_the_final_lightning_with_the_result_and_a_result_beside_one_carries_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var game = world.Rules.GameId;
        await world.DealerOpensAsync(10, TimeSpan.FromMinutes(1), Ct);
        await world.DealerLocksAsync(10, LuckyA, Ct);

        // Open: the lock is kept, the lightning shown never taken away (it may change: the next frame shows another).
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 10, "locked_at = locked_at - interval '1 second'"))).SqlState);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 10, "locked_at = NULL"))).SqlState);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 10, "lightning = NULL"))).SqlState);
        await UpdateAsync(db, game, 10, "lightning = 'a=4'");

        // A result written without it — the plain settle a table without lightning takes — is refused: the round would pay as plain.
        var plain = await Assert.ThrowsAsync<PostgresException>(() => world.Mirror.SettleAsync(game, 10, "A", null, null, null, false, DateTimeOffset.UtcNow, Ct));
        Assert.Equal(("23514", "ck_live_round_result_carries_lightning"), (plain.SqlState, plain.ConstraintName));
        Assert.Equal("1 - a=4", await MirrorAsync(db, world, 10));

        // With the result: nothing of the lightning or the lock moves.
        await world.DealerResultWithLightningAsync(10, "A", LuckyA, Ct);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 10, "lightning = 'a=5'"))).SqlState);
        Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 10, "locked_at = now()"))).SqlState);

        // Not in its one form, or a multiplier past 10 000: refused.
        await world.DealerOpensAsync(11, TimeSpan.FromMinutes(1), Ct);
        foreach (var form in new[] { "A=3", "a=0", "a=3,", "a=03", "a 3", "a=3|b=2", "a=10001" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => UpdateAsync(db, game, 11, $"lightning = '{form}'"));
            Assert.Equal("ck_live_round_lightning", refused.ConstraintName);
        }

        await UpdateAsync(db, game, 11, "lightning = 'a=10000'");
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The money
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>The usual order: our close, the Dealer's lock ('{}' shown), its result with the multipliers — the round pays by them, once.</summary>
    [Theory]
    [InlineData(LuckyA, 30_000)]
    [InlineData("", 19_500)]
    [InlineData("b=7", 19_500)]
    public async Task A_round_pays_by_the_lightning_of_its_result_once_whoever_settles_it_again(string lightning, long returned)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 10_000)));

        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerLocksAsync(7, "", Ct);
        Assert.Equal(LiveSettleResult.Settled, (await world.DealerResultWithLightningAsync(7, "A", lightning, Ct)).Result);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Sent again: once.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        // The history contradicting the lightning after the payment: recorded, nothing moves.
        Assert.Equal(LiveSettleResult.AlreadyDifferentResult, (await world.DealerResultWithLightningAsync(7, "A", "a=1000", Ct)).Result);

        Assert.Equal(Funds - 10_000 + returned, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal($"3 A|{lightning}", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "result_raw")}");
        Assert.Equal(2L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The Dealer locked before our close (its clock ahead, the feed late), showing '{}' — no multiplier yet: the bets in before stand and
    /// are paid by the result's lightning; none is taken after, though our round is still open. The table shows the lock from then on.
    /// </summary>
    [Fact]
    public async Task No_bet_is_taken_once_the_Dealers_round_is_locked_even_while_ours_is_still_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var before = Request(alice, (A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(round.Id, Ct, before)).Answers[before.RequestId].Fate);

        await world.DealerLocksAsync(7, "", Ct);
        var after = Request(bob, (A, 10_000));
        var refused = await world.BetAsync(round.Id, Ct, after);

        Assert.Equal(LiveBetRefusal.RoundClosed, refused.Answers[after.RequestId].Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(bob.Main, Ct));
        var dealer = (await world.Store.ReadTableAsync(world.Rules.GameId, Ct)).Dealer;
        Assert.Equal(("", true), (dealer?.Lightning, dealer?.LockedAt is not null));

        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerResultWithLightningAsync(7, "A", LuckyA, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 10_000 + 30_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(bob.Main, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// Bets racing the lock: every bet that went in was placed before the lock was recorded — a batch holds the Dealer's round FOR SHARE,
    /// so the lock waits for it, or it finds the lock there — and none of them errs.
    /// </summary>
    [Fact]
    public async Task Bets_racing_the_lock_go_in_only_before_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var answers = 0;
        for (var session = 7L; session <= 11; session++)
        {
            var round = await world.OpenAsync(lease, session, Ct);
            var players = new List<TestPlayer>();
            for (var i = 0; i < 12; i++)
            {
                players.Add(await world.Players.PlayerAsync(Funds, Ct));
            }

            var locking = session;
            var bets = players.Select(player => Task.Run(() => world.BetAsync(round.Id, Ct, Request(player, (A, 1_000))), Ct)).ToList();
            var lockTask = Task.Run(
                async () =>
                {
                    await Task.Delay((int)(locking - 7) * 3, Ct);
                    return await world.DealerLocksAsync(locking, null, Ct);
                },
                Ct);
            var outcomes = await Task.WhenAll(bets);
            Assert.True(await lockTask);
            answers += outcomes.Sum(outcome => outcome.Answers.Count);
            await world.CloseAsync(lease, round.Id, Ct);
            await world.DealerResultWithLightningAsync(session, "B", "", Ct);
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        }

        Assert.Equal(5 * 12, answers);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*)
              FROM game.live_bet AS b
              JOIN game.live_bet_round AS r ON r.id = b.round_id
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE b.placed_at >= l.locked_at
            """));
        await AssertLedgerHoldsAsync(db);
    }

    /// <summary>
    /// The race the many-bet test reaches only by luck, built step by step: a bet batch holds the Dealer's round FOR SHARE; the lock
    /// comes and waits behind it; a second batch comes while the lock waits — share locks wait for no one, so it goes in. Its
    /// transaction began after the lock was asked for, so the lock's instant must be taken once the lock HOLDS the round, not when it
    /// is asked (review of live-core-11, round 2): no bet that went in is at or after it.
    /// </summary>
    [Fact]
    public async Task A_bet_that_comes_while_the_lock_waits_goes_in_before_the_locks_instant()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);

        await using var holder = await db.App.OpenConnectionAsync(Ct);
        await using var held = await holder.BeginTransactionAsync(Ct);
        await using (var share = new NpgsqlCommand(
            $"SELECT 1 FROM game.live_round WHERE game_id = {GameId.ToString(CultureInfo.InvariantCulture)} AND session_id = 7 FOR SHARE", holder, held))
        {
            Assert.NotNull(await share.ExecuteScalarAsync(Ct));
        }

        var locking = world.DealerLocksAsync(7, "a=3", Ct);
        await WaitAsync(
            db,
            """
            SELECT count(*)
              FROM pg_locks AS k
              JOIN pg_stat_activity AS a ON a.pid = k.pid
             WHERE NOT k.granted AND a.datname = current_database()
            """,
            1);

        var request = Request(alice, (A, 1_000));
        var betting = world.BetAsync(round.Id, Ct, request);
        var cameThrough = await Task.WhenAny(betting, Task.Delay(TimeSpan.FromSeconds(10), Ct)) == betting;
        await held.RollbackAsync(Ct);
        Assert.True(cameThrough, "A share lock waits for no one: the second batch comes through while the lock waits.");
        Assert.Equal(LiveBetFate.Taken, (await betting).Answers[request.RequestId].Fate);
        Assert.True(await locking);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*)
              FROM game.live_bet AS b
              JOIN game.live_bet_round AS r ON r.id = b.round_id
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE l.locked_at IS NULL OR b.placed_at >= l.locked_at
            """));
    }

    [Fact]
    public async Task No_round_of_ours_opens_on_a_Dealer_round_seen_locked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        await world.DealerLocksAsync(7, null, Ct);

        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet_round"));
    }

    /// <summary>The database behind the store (V451): a position written straight by the runtime role on a round whose Dealer locked.</summary>
    [Fact]
    public async Task Even_a_direct_insert_of_the_runtime_role_writes_no_position_once_the_Dealers_round_is_locked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.DealerLocksAsync(7, null, Ct);

        await using var insert = db.App.CreateCommand(
            $"INSERT INTO game.live_bet_player (round_id, player_id, stake) VALUES ({round.Id.ToString(CultureInfo.InvariantCulture)}, {alice.Id.ToString(CultureInfo.InvariantCulture)}, 1000)");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));

        Assert.Equal("GAM03", refused.SqlState);
        Assert.Contains("locked the round", refused.MessageText, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The fake Dealer and the C5 feed
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_fake_lightning_round_locks_as_betting_ends_and_its_result_carries_the_lightning()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var feed = new LiveFakeFeed(new LiveRoundStore(db.App), TimeProvider.System);

        var played = await feed.PlayAsync(435, "19", TimeSpan.FromSeconds(1), TimeSpan.Zero, "straight:15=40,straight:5=200", Ct);

        Assert.Equal(new LiveSettleOutcome(LiveSettleResult.Settled, "19|straight:15=40,straight:5=200"), played.Outcome);
        Assert.Equal("straight:15=40,straight:5=200 t", await db.ScalarAsync<string>(
            $"SELECT lightning || ' ' || (CASE WHEN locked_at IS NOT NULL THEN 't' ELSE 'f' END) FROM game.live_round WHERE game_id = 435 AND session_id = {played.SessionId.ToString(CultureInfo.InvariantCulture)}"));
    }

    /// <summary>
    /// The C5 feed of a lightning table, as captured from Roulette C5 (17/11): the history rows carry their multipliers; a round's betting
    /// frames none, its 'locked' frames them (here '{}' first, then the numbers), its 'result' frame the result and them, its 104 the result
    /// alone. The round is recorded locked, and its result with the result frame's multipliers; the 104 is not used; a history row without
    /// multipliers is not recorded; a result frame without them is not either, and the 'starting' frame that carries them is.
    /// </summary>
    [Fact]
    public async Task The_C5_feed_records_a_lightning_tables_lock_and_its_results_with_their_own_multipliers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var upstream = await FakeLiveUpstream.StartAsync(RouletteRounds);
        var (feed, game) = Feed(db, upstream, 435, "77886", "roul_77886");
        using var stop = new CancellationTokenSource();
        var running = feed.ServeAsync(game, "token", stop.Token);

        try
        {
            await WaitAsync(db, "SELECT count(*) FROM game.live_round WHERE game_id = 435 AND phase = 2", 3);
        }
        finally
        {
            await StopAsync(stop, running);
        }

        Assert.Equal(
            "900000:7|straight:7=50:t 900001:19|straight:15=40,straight:5=200:t 900002:5|straight:9=88:t",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(session_id || ':' || result_raw || ':' || (CASE WHEN locked_at IS NOT NULL THEN 't' ELSE 'f' END), ' ' ORDER BY session_id)
                  FROM game.live_round WHERE game_id = 435 AND phase = 2
                """));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_round WHERE game_id = 435 AND session_id = 899999"));
    }

    /// <summary>
    /// Baccarat Long Bảo's frames (capture of 17/11), were it a lightning table: '{}' on every betting frame — no lock, our round may open —;
    /// '{}' on the first 'locked' frame and the multiplier a second later; its result holds the separator of its own.
    /// </summary>
    [Fact]
    public async Task The_C5_feed_takes_no_betting_frame_for_a_lock_and_a_late_multiplier_for_the_round_s_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var betting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var upstream = await FakeLiveUpstream.StartAsync((socket, ready, ct) => LongBaoRound(socket, ready, betting.Task, ct));
        var (feed, game) = Feed(db, upstream, 328, "77779", "bacca_77779");
        using var stop = new CancellationTokenSource();
        var running = feed.ServeAsync(game, "token", stop.Token);

        try
        {
            await WaitAsync(db, "SELECT count(*) FROM game.live_round WHERE game_id = 328 AND session_id = 242741", 1);
            await Task.Delay(500, Ct); // the second betting frame read too
            Assert.Equal("1 - - f", await LongBaoAsync(db));
            betting.SetResult();
            await WaitAsync(db, "SELECT count(*) FROM game.live_round WHERE game_id = 328 AND phase = 2", 1);
        }
        finally
        {
            betting.TrySetResult();
            await StopAsync(stop, running);
        }

        Assert.Equal("2 s1v11-s1v4-s2v2|s4v1-s2v2-s1v3|tie::9|either_pair=20 either_pair=20 t", await LongBaoAsync(db));
    }

    /// <summary>Any 101 state but 'betting' is past the Dealer's lock — one not known yet too (a brake fails closed); no state says nothing.</summary>
    [Theory]
    [InlineData("betting", false)]
    [InlineData("locked", true)]
    [InlineData("waiting", true)]
    [InlineData("result", true)]
    [InlineData("starting", true)]
    [InlineData("showResults", true)]
    [InlineData("dealing", true)]
    [InlineData(null, false)]
    public void A_frame_past_betting_is_a_lock_whatever_its_state_is_called(string? state, bool locked)
    {
        var frame = state is null ? """{"code":101,"roundNumber":1}""" : $$"""{"code":101,"roundNumber":1,"state":"{{state}}"}""";
        using var document = System.Text.Json.JsonDocument.Parse(frame);

        Assert.Equal(locked, C5FeedClient.IsLocked(document.RootElement));
    }

    private static async Task RouletteRounds(WebSocket socket, Action ready, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's ask on open
        foreach (var frame in new[]
                 {
                     """{"code":100,"roundNumber":900001,"roundId":"r-900001","state":"betting","history":[{"roundId":"r-900000","roundNumber":900000,"result":"7","multipliers":{"straight:7":50}},{"roundId":"r-899999","roundNumber":899999,"result":"3"}]}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"betting","timer":30,"dealerName":"SAPPHIRE"}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"locked","timer":0,"multipliers":{}}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"locked","timer":0,"multipliers":{"straight:5":200,"straight:15":40}}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"waiting","timer":0,"multipliers":{"straight:5":200,"straight:15":40}}""",
                     """{"code":104,"roundId":"r-900001","tableId":"77886","result":"0","win_options":["straight:0"],"win":{}}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"result","timer":0,"result":"19","multipliers":{"straight:5":200,"straight:15":40}}""",
                     """{"code":101,"roundNumber":900001,"roundId":"r-900001","state":"starting","timer":0,"result":"19","multipliers":{"straight:5":200,"straight:15":40}}""",
                     """{"code":101,"roundNumber":900002,"roundId":"r-900002","state":"betting","timer":30,"dealerName":"SAPPHIRE"}""",
                     """{"code":101,"roundNumber":900002,"roundId":"r-900002","state":"locked","timer":0,"multipliers":{"straight:9":88}}""",
                     """{"code":101,"roundNumber":900002,"roundId":"r-900002","state":"result","timer":0,"result":"5"}""",
                     """{"code":101,"roundNumber":900002,"roundId":"r-900002","state":"starting","timer":0,"result":"5","multipliers":{"straight:9":88}}""",
                 })
        {
            await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
        }

        ready();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    private static async Task LongBaoRound(WebSocket socket, Action ready, Task betting, CancellationToken cancellationToken)
    {
        using var sending = new SemaphoreSlim(1, 1);
        _ = await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken); // the feed's ask on open
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":242741,"roundId":"77779-1","state":"betting","timer":30,"dealerName":"Mai","multipliers":{}}""", cancellationToken);
        await FakeLiveUpstream.SendAsync(sending, socket,
            """{"code":101,"roundNumber":242741,"roundId":"77779-1","state":"betting","timer":29,"dealerName":"Mai","multipliers":{}}""", cancellationToken);
        await betting.WaitAsync(cancellationToken);
        foreach (var frame in new[]
                 {
                     """{"code":101,"roundNumber":242741,"roundId":"77779-1","state":"locked","timer":0,"multipliers":{}}""",
                     """{"code":101,"roundNumber":242741,"roundId":"77779-1","state":"locked","timer":0,"multipliers":{"either_pair":20}}""",
                     """{"code":101,"roundNumber":242741,"roundId":"77779-1","state":"result","timer":0,"result":"s1v11-s1v4-s2v2|s4v1-s2v2-s1v3|tie::9","multipliers":{"either_pair":20}}""",
                 })
        {
            await FakeLiveUpstream.SendAsync(sending, socket, frame, cancellationToken);
        }

        ready();
        while (await FakeLiveUpstream.ReceiveTextAsync(socket, cancellationToken) is not null)
        {
        }
    }

    private static (C5FeedClient Feed, C5GameOptions Game) Feed(TestDatabase db, FakeLiveUpstream upstream, int gameId, string table, string serverGameId) =>
        (new C5FeedClient(
             new LiveRoundStore(db.App),
             SunwinProxy.From(null),
             new LiveConfigResolver(new ServiceCollection().AddHttpClient().BuildServiceProvider().GetRequiredService<IHttpClientFactory>(), NullLogger<LiveConfigResolver>.Instance),
             TimeProvider.System,
             NullLogger<C5FeedClient>.Instance),
         new C5GameOptions(gameId, "test", table, serverGameId, upstream.Url.ToString(), "", "", "", "", false, Jackpot: null, HasLightning: true));

    private static async Task WaitAsync(TestDatabase db, string count, long least)
    {
        for (var waited = TimeSpan.Zero; await db.ScalarAsync<long>(count) < least; waited += TimeSpan.FromMilliseconds(100))
        {
            Assert.True(waited < TimeSpan.FromSeconds(20), $"Not seen in 20 s: {count}");
            await Task.Delay(100, Ct);
        }
    }

    private static async Task StopAsync(CancellationTokenSource stop, Task running)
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

    private static Task<string> LongBaoAsync(TestDatabase db) =>
        db.ScalarAsync<string>(
            """
            SELECT phase || ' ' || coalesce(result_raw, '-') || ' ' || coalesce(lightning, '-') || ' ' || (CASE WHEN locked_at IS NOT NULL THEN 't' ELSE 'f' END)
              FROM game.live_round WHERE game_id = 328 AND session_id = 242741
            """);

    private static Task<string> MirrorAsync(TestDatabase db, LiveWorld world, long session) =>
        db.ScalarAsync<string>(
            $"""
            SELECT phase || ' ' || coalesce(result_raw, '-') || ' ' || coalesce(lightning, '-')
              FROM game.live_round
             WHERE game_id = {world.Rules.GameId.ToString(CultureInfo.InvariantCulture)} AND session_id = {session.ToString(CultureInfo.InvariantCulture)}
            """);

    private static Task<string> LockedAtAsync(TestDatabase db, LiveWorld world, long session) =>
        db.ScalarAsync<string>(
            $"""
            SELECT coalesce(locked_at::text, '-')
              FROM game.live_round
             WHERE game_id = {world.Rules.GameId.ToString(CultureInfo.InvariantCulture)} AND session_id = {session.ToString(CultureInfo.InvariantCulture)}
            """);

    private static async Task UpdateAsync(TestDatabase db, short game, long session, string set)
    {
        await using var command = db.App.CreateCommand(
            $"UPDATE game.live_round SET {set} WHERE game_id = {game.ToString(CultureInfo.InvariantCulture)} AND session_id = {session.ToString(CultureInfo.InvariantCulture)}");
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }
}
