using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Infrastructure.Games.Volta;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// A relay's receiving server on real PostgreSQL (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11, step 4): a source database whose rows the feeds'
/// doors write and the source side reads (<see cref="LiveRelaySource"/>), and a receiving database the <see cref="LiveRelayApplier"/> writes
/// through the same doors — the source's instants kept, each row whole in one transaction, a newer row only, no new round while the clocks
/// disagree — and our money layer plays on (<see cref="LiveWorld"/>).
/// </summary>
public sealed class LiveRelayReceiverTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset At = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_feeds_doors_stamp_the_databases_clock_and_the_relays_writer_keeps_the_instants_it_is_given()
    {
        // A day before the run (never a fixed date: a stamp tells the clock only if the instant it carried is not the clock's too).
        var past = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds());

        // The feeds: every stamp the database's clock, whatever instant the call carried (production's writes, unchanged by step 4).
        await using (var db = await fixture.CreateDatabaseAsync())
        {
            var rounds = new LiveRoundStore(db.App);
            var volta = new VoltaMatchStore(db.App);
            await rounds.OpenWithKeyAsync(305, 1, "305-1", past, past.AddSeconds(30), 30, false, "Rully", Ct);
            Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(305, 1, "345", null, null, null, false, past.AddSeconds(40), Ct)).Result);
            await rounds.OpenWithKeyAsync(435, 2, "77886-2", past, past.AddSeconds(30), 30, false, "Mia", Ct);
            Assert.True(await rounds.RecordLockAsync(435, 2, "straight:5=200", Ct));
            // A round first seen with its result (a history row): seen, locked and recorded by the clock.
            Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleWithLightningAsync(435, 3, "19", "straight:5=200", null, null, false, past.AddSeconds(45), Ct)).Result);
            await volta.RecordFrameAsync(313, "https://player/", Ct);
            await volta.RecordJackpotAsync(325, 7_000, "1,2,3,4,5", false, Ct);

            Assert.Equal(
                "305:1 seen=now locked=- recorded=now; 435:2 seen=now locked=now recorded=-; 435:3 seen=now locked=now recorded=now | 313 frame=now jackpot=-; 325 frame=now jackpot=now",
                await InstantsAsync(db, past));
        }

        // The relay's writer, on the caller's transaction: exactly the instants it is given.
        await using (var db = await fixture.CreateDatabaseAsync())
        {
            await using var connection = await db.App.OpenConnectionAsync(Ct);
            await using (var transaction = await connection.BeginTransactionAsync(Ct))
            {
                var writer = new LiveRoundStore(db.App).On(connection, transaction);
                await writer.OpenWithKeyAsync(305, 1, "305-1", past, past.AddSeconds(30), 30, false, "Rully", past.AddSeconds(1), Ct);
                Assert.Equal(LiveSettleResult.Settled, (await writer.SettleAsync(305, 1, "345", null, null, null, false, past.AddSeconds(40), past.AddSeconds(41), Ct)).Result);
                await writer.OpenWithKeyAsync(435, 2, "77886-2", past, past.AddSeconds(30), 30, false, "Mia", past.AddSeconds(2), Ct);
                Assert.True(await writer.RecordLockAsync(435, 2, "straight:5=200", past.AddSeconds(28), Ct));
                await writer.OpenWithKeyAsync(435, 3, "77886-3", past, past.AddSeconds(30), 30, false, "Mia", past.AddSeconds(3), Ct);
                Assert.Equal(
                    LiveSettleResult.Settled,
                    (await writer.SettleWithLightningAsync(435, 3, "19", "straight:5=200", null, null, false, past.AddSeconds(45), past.AddSeconds(46), past.AddSeconds(29), Ct)).Result);
                var feed = new VoltaMatchStore(db.App).On(connection, transaction);
                await feed.RecordFrameAsync(313, "https://player/", past.AddSeconds(4), Ct);
                await feed.RecordJackpotAsync(325, 7_000, "1,2,3,4,5", false, past.AddSeconds(5), Ct);
                await transaction.CommitAsync(Ct);
            }

            Assert.Equal(
                "305:1 seen=1 locked=- recorded=41; 435:2 seen=2 locked=28 recorded=-; 435:3 seen=3 locked=29 recorded=46 | 313 frame=4 jackpot=-; 325 frame=5 jackpot=5",
                await InstantsAsync(db, past));
        }
    }

    [Fact]
    public async Task A_row_handed_again_or_an_older_version_behind_a_newer_one_never_takes_the_receivers_row_back()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        var start = await relay.ReadAsync(null, Ct);
        await WriteVersionAsync(source, "old");
        var older = await relay.ReadAsync(Cursor(start), Ct);
        await WriteVersionAsync(source, "new");
        var newer = await relay.ReadAsync(Cursor(older), Ct);
        Assert.Equal((4, 4), (older.Count, newer.Count));

        Assert.Equal(new LiveRelayApplied(4, 0, 0, 0), await ApplyAsync(receiver, newer));
        await RelayMirror.AssertMirrorsAsync(source.App, receiver.App, Ct);

        // The older version behind the newer one (a read that failed, read again after a newer row came): nothing taken back.
        Assert.Equal(new LiveRelayApplied(0, 4, 0, 0), await ApplyAsync(receiver, older));
        // The newer one handed again (a read applied whose cursor was not saved): nothing written twice.
        Assert.Equal(new LiveRelayApplied(0, 4, 0, 0), await ApplyAsync(receiver, newer));
        await RelayMirror.AssertMirrorsAsync(source.App, receiver.App, Ct);
    }

    [Fact]
    public async Task After_the_source_is_restored_into_a_new_cluster_its_full_read_is_applied_whatever_the_marks_say()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        await WriteVersionAsync(source, "before");
        Assert.Equal(new LiveRelayApplied(4, 0, 0, 0), await ApplyAsync(receiver, await relay.ReadAsync(null, Ct)));

        // A restored source's numbers start low again: every mark the receiver holds stands above anything it will write.
        foreach (var table in new[] { "live_round", "live_video_token", "volta_match", "volta_feed" })
        {
            await ExecuteAsOwnerAsync(receiver, $"UPDATE game.{table} SET relay_xid = '900000000000000'::xid8");
        }

        await WriteVersionAsync(source, "after");
        var full = await relay.ReadAsync(null, Ct);
        Assert.Equal(new LiveRelayApplied(0, 4, 0, 0), await ApplyAsync(receiver, full));
        Assert.Equal(new LiveRelayApplied(4, 0, 0, 0), await ApplyAsync(receiver, full, restored: true));
        await RelayMirror.AssertMirrorsAsync(source.App, receiver.App, Ct);
    }

    [Fact]
    public async Task While_the_clocks_disagree_no_new_open_round_is_taken_and_a_round_already_here_goes_on_to_its_result()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        var rounds = new LiveRoundStore(source.App);
        var now = DateTimeOffset.UtcNow;
        await rounds.OpenAsync(GameId, 1, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        var first = await relay.ReadAsync(null, Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, first));

        // Round 1, here, gets its result; round 2 is new and open; round 3 is new with its result (no round to bet on).
        Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(GameId, 1, "A", null, null, null, false, now, Ct)).Result);
        await rounds.OpenAsync(GameId, 2, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleFromHistoryAsync(GameId, 3, now, "B", null, null, null, false, now, Ct)).Result);
        var skewed = await relay.ReadAsync(Cursor(first), Ct);
        Assert.Equal(new LiveRelayApplied(2, 0, 1, 0), await ApplyAsync(receiver, skewed, newRoundsAllowed: false));
        Assert.Equal("1:2 3:2", await PhasesAsync(receiver));
        var world = await LiveWorld.CreateAsync(receiver, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));

        // The source's next frame of round 2, the clocks agreeing again: taken, and our round opens on it.
        await rounds.OpenAsync(GameId, 2, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, await relay.ReadAsync(Cursor(skewed), Ct)));
        Assert.Equal((long?)2, (await world.Store.OpenNextAsync(lease, Timing, Ct))?.SessionId);
    }

    [Fact]
    public async Task An_open_time_the_source_writes_after_the_result_reaches_a_receiver_holding_the_round_settled_and_never_replaces_one()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        var rounds = new LiveRoundStore(source.App);
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        // A round first seen in a history: its result, then its open time in a transaction of its own (SettleFromHistoryAsync's two writes,
        // the step 6 trial's 305 round 2553749). The receiver reads between the two.
        Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(GameId, 7, "B", null, null, null, false, now, Ct)).Result);
        var settled = await relay.ReadAsync(null, Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, settled));
        Assert.Equal("7:-", await OpenTimesAsync(receiver, now));

        Assert.Equal(
            LiveSettleResult.AlreadySameResult,
            (await rounds.SettleFromHistoryAsync(GameId, 7, now.AddSeconds(-50), "B", null, null, null, false, now, Ct)).Result);
        var opened = await relay.ReadAsync(Cursor(settled), Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, opened));
        Assert.Equal("7:-50", await OpenTimesAsync(receiver, now));
        await RelayMirror.AssertMirrorsAsync(source.App, receiver.App, Ct);

        // A newer row naming another open time (no source writes one over another): the one held is kept, as at the source.
        var round = Assert.Single(opened.Rounds);
        var another = opened with { Rounds = [round with { BetOpenAt = now.AddSeconds(-10), WrittenXid = round.WrittenXid + 1 }] };
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, another));
        Assert.Equal("7:-50", await OpenTimesAsync(receiver, now));
    }

    [Fact]
    public async Task A_round_whose_write_fails_half_way_leaves_nothing_behind_for_our_round_opener_to_open_on()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var rounds = new LiveRoundStore(source.App);
        var now = DateTimeOffset.UtcNow;
        // A Roulette C5 round its Dealer has locked — the lucky numbers shown — while its betting time runs on.
        await rounds.OpenWithKeyAsync(435, 9, "77886-9", now, now.AddMinutes(1), 60, false, "Mia", Ct);
        Assert.True(await rounds.RecordLockAsync(435, 9, "straight:5=200", Ct));
        var changes = await Source(source).ReadAsync(null, Ct);

        // The receiver's write fails once the row is opened, at its lock (any failure after the first statement: the connection, a timeout).
        await ExecuteAsOwnerAsync(
            receiver,
            """
            CREATE FUNCTION game.test_refuse_lock() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.locked_at IS NOT NULL THEN RAISE EXCEPTION 'test: the lock does not go through'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER trg_test_refuse_lock BEFORE UPDATE ON game.live_round FOR EACH ROW EXECUTE FUNCTION game.test_refuse_lock();
            """);
        await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(receiver, changes));
        Assert.Equal("", await PhasesAsync(receiver));
        var world = await LiveWorld.CreateAsync(receiver, Ct, game: 435, lightning: true);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));

        // Once the write goes through, the row comes whole — locked: still no round of ours on it.
        await ExecuteAsOwnerAsync(receiver, "DROP TRIGGER trg_test_refuse_lock ON game.live_round");
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, changes));
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));
        await RelayMirror.AssertMirrorsAsync(source.App, receiver.App, Ct);
    }

    [Fact]
    public async Task Our_round_opener_is_never_held_up_by_the_relay_writing_its_Dealer_round()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        var rounds = new LiveRoundStore(source.App);
        var now = DateTimeOffset.UtcNow;
        await rounds.OpenAsync(GameId, 16, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        var first = await relay.ReadAsync(null, Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, first));

        // The Dealer round's next frame, and a write of it on the receiver that takes its time (3 s in the row's update).
        await rounds.OpenAsync(GameId, 16, now, now.AddMinutes(1), 60, false, "Mai", Ct);
        var next = await relay.ReadAsync(Cursor(first), Ct);
        await ExecuteAsOwnerAsync(
            receiver,
            """
            CREATE FUNCTION game.test_slow_round() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN PERFORM pg_sleep(3); RETURN NEW; END $$;
            CREATE TRIGGER trg_test_slow_round BEFORE UPDATE ON game.live_round FOR EACH ROW EXECUTE FUNCTION game.test_slow_round();
            """);
        var world = await LiveWorld.CreateAsync(receiver, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var applying = ApplyAsync(receiver, next);
        await UntilHeldAsync(receiver);

        // Our round opens on that very Dealer round meanwhile: its key to it (KEY SHARE) is not the relay's to hold (FOR NO KEY UPDATE).
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);
        var took = clock.Elapsed;
        Assert.Equal((long?)16, round?.SessionId);
        Assert.True(took < TimeSpan.FromSeconds(1.5), $"the opener waited {took} for the relay's write");
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await applying);
    }

    /// <summary>Until a session of the receiver's database sleeps in the test's slow trigger, the Dealer round's row held.</summary>
    private static async Task UntilHeldAsync(TestDatabase receiver)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(10);
        while (await receiver.ScalarAsync<long>(
                   "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event = 'PgSleep'") == 0)
        {
            Assert.True(DateTimeOffset.UtcNow < until, "the relay's write never got to the row");
            await Task.Delay(50, Ct);
        }
    }

    [Fact]
    public async Task A_result_the_source_recorded_before_our_close_voids_our_round_however_late_it_arrives()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        var relay = Source(source);
        var rounds = new LiveRoundStore(source.App);
        var world = await LiveWorld.CreateAsync(receiver, Ct);
        var now = DateTimeOffset.UtcNow;
        await rounds.OpenAsync(GameId, 7, now, now.AddMinutes(1), 60, false, "Lan", Ct);
        var first = await relay.ReadAsync(null, Ct);
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, first));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.Store.OpenNextAsync(lease, Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);

        // The Dealer's result, recorded at the source a second before our close — and handed to the receiver only after it.
        Assert.Equal(LiveSettleResult.Settled, (await rounds.SettleAsync(GameId, 7, "A", null, null, null, false, now, Ct)).Result);
        var beforeClose = await receiver.ScalarAsync<string>(
            $"SELECT (closes_at - interval '1 second')::text FROM game.live_bet_round WHERE id = {round.Id.ToString(CultureInfo.InvariantCulture)}");
        await AsOwnerAsync(
            source,
            $"UPDATE game.live_round SET result_recorded_at = '{beforeClose}'::timestamptz, written_xid = pg_current_xact_id() WHERE game_id = {GameId} AND session_id = 7");
        Assert.Equal(new LiveRelayApplied(1, 0, 0, 0), await ApplyAsync(receiver, await relay.ReadAsync(Cursor(first), Ct)));

        Assert.Equal(LiveRoundDue.FreezeResultBeforeClose, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.ResultBeforeClose, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));
        Assert.Equal(100_000L, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(beforeClose, await receiver.ScalarAsync<string>($"SELECT result_recorded_at::text FROM game.live_round WHERE game_id = {GameId} AND session_id = 7"));
    }

    [Fact]
    public async Task A_result_the_receiver_can_never_write_is_passed_over_and_the_rows_beside_it_are_applied()
    {
        await using var source = await fixture.CreateDatabaseAsync();
        await using var receiver = await fixture.CreateDatabaseAsync();
        // Xóc Đĩa Jackpot 329's round recorded plain before its table carried a lightning (live-core-15): its doors never write one now.
        await AsOwnerAsync(
            source,
            """
            INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at, written_xid)
            VALUES (329, 1, 2, '3', now(), now(), pg_current_xact_id())
            """);
        await new LiveRoundStore(source.App).OpenAsync(305, 2, At, At.AddSeconds(30), 30, false, "Rully", Ct);
        var full = await Source(source).ReadAsync(null, Ct);
        // And three no source writes: a result that does not end with its lightning, and two lightnings out of their one form — a round
        // still open, locked (the lock's door refuses it with an ArgumentException), and one with its result (so does the composing).
        var open = full.Rounds.Single(r => r.GameId == 305);
        var crooked = open with { GameId = 435, SessionId = 3, Phase = 2, Lightning = "a=2", ResultRaw = "19|b=2" };
        var lockedOutOfForm = open with { GameId = 435, SessionId = 4, LockedAt = At.AddSeconds(25), Lightning = "B=2" };
        var settledOutOfForm = open with { GameId = 435, SessionId = 5, Phase = 2, Lightning = "a=0", ResultRaw = "19|a=0" };
        var changes = full with { Rounds = [.. full.Rounds, crooked, lockedOutOfForm, settledOutOfForm] };

        Assert.Equal(new LiveRelayApplied(1, 0, 0, 4), await ApplyAsync(receiver, changes));
        Assert.Equal("2:1", await PhasesAsync(receiver));
    }

    private static LiveRelaySource Source(TestDatabase db) => new(db.App, NullLogger<LiveRelaySource>.Instance);

    private static LiveRelayCursor Cursor(LiveRelayChanges changes) =>
        LiveRelayCursor.TryRead(changes.Next) ?? throw new InvalidOperationException($"not a cursor: {changes.Next}");

    private static async Task<LiveRelayApplied> ApplyAsync(
        TestDatabase receiver, LiveRelayChanges changes, bool restored = false, bool newRoundsAllowed = true)
    {
        var applier = new LiveRelayApplier(new LiveRoundStore(receiver.App), new LiveTokenVault(receiver.App), new VoltaMatchStore(receiver.App));
        await using var connection = await receiver.App.OpenConnectionAsync(Ct);
        return await applier.ApplyAsync(connection, changes, restored, newRoundsAllowed, Ct);
    }

    /// <summary>One version of a row in each of the four tables, written by the feeds' doors, <paramref name="word"/> in it.</summary>
    private static async Task WriteVersionAsync(TestDatabase db, string word)
    {
        await new LiveRoundStore(db.App).OpenWithKeyAsync(305, 1, "305-1", At, At.AddSeconds(30), 30, false, word, Ct);
        await new LiveTokenVault(db.App).WriteVideoTokenAsync(
            new LiveVideoToken(305, "Nanocosmos", "stream-305", word, At, At.AddMinutes(20), At.AddMinutes(30), "https://player.example/stream", null), Ct);
        var volta = new VoltaMatchStore(db.App);
        await volta.RecordMatchAsync(
            VoltaMatchSighting.Of(313, 406203, "Napoli", "Tottenham", At, null, "https://logo/home.png", null, $"https://cdn/{word}.m3u8", "6ad3c6ba", "_{1,0}_", null)!,
            Ct);
        await volta.RecordFrameAsync(313, $"https://player/{word}/", Ct);
    }

    /// <summary>Each round's session and phase on <paramref name="db"/>, in order.</summary>
    private static Task<string> PhasesAsync(TestDatabase db) =>
        db.ScalarAsync<string>("SELECT coalesce(string_agg(concat(session_id, ':', phase), ' ' ORDER BY game_id, session_id), '') FROM game.live_round");

    /// <summary>Each round's session and open time, in seconds from <paramref name="from"/> ('-' when it has none).</summary>
    private static async Task<string> OpenTimesAsync(TestDatabase db, DateTimeOffset from)
    {
        await using var command = db.App.CreateCommand(
            """
            SELECT coalesce(string_agg(concat(session_id, ':', coalesce((extract(epoch FROM bet_open_at - $1))::int::text, '-')), ' '
                                       ORDER BY game_id, session_id), '')
              FROM game.live_round
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = from });
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    /// <summary>The instants the doors stamp: 'now' when within a minute of the database's clock, else seconds after <paramref name="past"/>.</summary>
    private static async Task<string> InstantsAsync(TestDatabase db, DateTimeOffset past)
    {
        static string I(string column) =>
            $"CASE WHEN {column} IS NULL THEN '-' WHEN abs(extract(epoch FROM clock_timestamp() - {column})) < 60 THEN 'now' "
            + $"ELSE (extract(epoch FROM {column} - $1))::int::text END";
        await using var command = db.App.CreateCommand(
            $"""
            SELECT concat(
              (SELECT string_agg(concat(game_id, ':', session_id, ' seen=', {I("first_seen_at")}, ' locked=', {I("locked_at")}, ' recorded=', {I("result_recorded_at")}), '; ' ORDER BY game_id, session_id)
                 FROM game.live_round),
              ' | ',
              (SELECT string_agg(concat(game_id, ' frame=', {I("last_frame_at")}, ' jackpot=', {I("jackpot_seen_at")}), '; ' ORDER BY game_id) FROM game.volta_feed))
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = past });
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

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
}
