using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// What runs at the same time cannot break a round (docs/THIET-KE-P5.md §7, V8 and V9): closing and voiding exclude each
/// other, settling and refunding too; a bet either made it into the frozen set or moved no money. The races are made
/// deterministic where they can be — an owner's transaction holds the round row as a close or a batch would — and run
/// many times where they cannot.
/// </summary>
public sealed class TaiXiuRaceTests(PostgresFixture fixture)
{
    private const int Rounds = 1_000;

    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// V8: a thousand rounds, each raced by a close and a freeze-to-void, then by a settlement and a refund: every round
    /// ends exactly one way, no player is both paid and refunded, and every escrow ends at zero. Every tenth round carries
    /// bets, so both money paths run through the ledger.
    /// </summary>
    /// <remarks>
    /// Which of the close and the freeze of a stop applies is the database's clock's to say (review P5.6 round 3, D3-2):
    /// a round that is due is closed, one that is not is frozen, whichever statement arrives first. So a third of the
    /// rounds are due, a third are not, and a third are raced ON THE EDGE — their close time a few milliseconds away
    /// when the two statements leave, both asked again until one applies: there either may win, and never both.
    /// What the edge third does NOT show (review P5.6 round 4, M4-8): that any round had the two statements in flight
    /// across its close time, or that both ends happened there — on a slow machine every edge round is simply due by
    /// the time its statements arrive, and the two counts below are met by the other two thirds alone. The straddle is
    /// made, not hoped for, in <see cref="A_freeze_and_a_close_in_flight_across_the_close_time_end_the_round_one_way"/>.
    /// </remarks>
    [Fact]
    public async Task A_thousand_rounds_raced_by_close_and_void_each_end_one_way_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(1_000_000_000, Ct);
        var xiu = await world.PlayerAsync(1_000_000_000, Ct);
        var (closes, voids, withBets) = (0, 0, 0);

        for (var i = 0; i < Rounds; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            if (i % 10 == 0)
            {
                withBets++;
                await world.Store.PostBetBatchAsync(
                    TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 1_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
            }

            // 0: due — only the close can apply. 1: not due — only the freeze. 2: on the edge — one of them, asked until it does.
            var kind = i % 3;
            if (kind == 0)
            {
                await world.MakeDueAsync(round.Id, Ct);
            }
            else if (kind == 2)
            {
                await world.CloseInAsync(round.Id, TimeSpan.FromMilliseconds(3), Ct);
            }

            var (closed, frozen) = (false, false);
            do
            {
                var close = Task.Run(() => world.Store.CloseAsync(lease, round.Id, Thirteen, Ct), Ct);
                var freeze = Task.Run(() => world.Store.FreezeForVoidAsync(lease, round.Id, Ct), Ct);
                (closed, frozen) = (await close, await freeze);
                Assert.False(closed && frozen, $"round {i}: closed AND frozen");
            }
            while (!closed && !frozen);

            Assert.True(kind == 2 || closed == (kind == 0), $"round {i} of kind {kind}: close {closed}, freeze {frozen}");

            var settle = Task.Run(() => world.Store.SettleAsync(lease, round.Id, Ct), Ct);
            var refund = Task.Run(() => world.Store.VoidAsync(lease, round.Id, Ct), Ct);
            var (settled, refunded) = (await settle, await refund);
            Assert.True(settled == closed && refunded == frozen, $"round {i}: settled {settled}, refunded {refunded} after close {closed}");
            (closes, voids) = closed ? (closes + 1, voids) : (closes, voids + 1);
        }

        // Both ends happened: a third of the rounds each way at the least, and the edge's on top of them.
        Assert.True(closes >= Rounds / 3 && voids >= Rounds / 3, $"closes {closes}, voids {voids}");
        Assert.Equal(Rounds, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE status IN (3, 4)"));
        Assert.Equal(0, await db.ScalarAsync<long>(
            "SELECT count(*) FROM ledger.account WHERE kind = 20 AND balance <> 0"));
        // Exactly one money transaction out of every round that had bets, never both.
        Assert.Equal(0, await db.ScalarAsync<long>(
            $"""
            SELECT count(*) FROM (
                SELECT t.reference_id FROM ledger.transaction AS t
                 WHERE t.reference_kind = {LedgerReferenceKind.GameRound} AND t.kind IN (21, 22)
                 GROUP BY t.reference_id HAVING count(*) <> 1) AS twice
            """));
        Assert.Equal(withBets, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.GameRound} AND kind IN (21, 22)"));
        await LedgerProbe.AssertReconciledAsync(db, expectedTransactions: 2 + (2L * withBets), Ct);
    }

    /// <summary>
    /// One straddle of a close time, built (review P5.6 round 4, M4-8). A batch in flight holds the round's row. The
    /// stop's freeze arrives BEFORE the close time — the round is not due, by the reading of the clock the freeze makes
    /// — and waits for the row. The close time passes. The close arrives — the round is due, by ITS reading — and waits
    /// behind the freeze. Both statements are in flight, each one eligible by its own reading; the batch ends. Exactly
    /// one of them applies: the freeze, first in line; the close finds the round no longer open and is refused. The
    /// round is refunded whole, no dice were stored, and its stake is back — one end, never two.
    /// </summary>
    [Fact]
    public async Task A_freeze_and_a_close_in_flight_across_the_close_time_end_the_round_one_way()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 5_000)), Ct);
        await world.CloseInAsync(round.Id, TimeSpan.FromSeconds(3), Ct);
        // The two statements wait for the row as long as it takes: not the runtime role's five seconds for a lock.
        await using var patient = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(db.AppConnectionString) { Options = "-c lock_timeout=0" }.ConnectionString);
        var store = new TaiXiuRoundStore(patient, TestDatabase.LedgerOver(patient), TimeProvider.System, TaiXiuClassicGame.GameId);

        // The batch in flight: the round's row held FOR SHARE, as a batch holds it.
        await using var batch = await db.Admin.OpenConnectionAsync(Ct);
        await using var holding = await batch.BeginTransactionAsync(Ct);
        await using (var share = new NpgsqlCommand($"SELECT 1 FROM game.round WHERE id = {round.Id} FOR SHARE", batch, holding))
        {
            await share.ExecuteScalarAsync(Ct);
        }

        var freeze = store.FreezeForVoidAsync(lease, round.Id, Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, batch.ProcessID, 1, Ct));
        // The scenario is what the database says it is, not what a stopwatch suggests: the freeze is waiting — it has made
        // its reading of the clock — and the round's close time has still not come.
        Assert.True(
            await db.ScalarAsync<bool>($"SELECT clock_timestamp() < closes_at FROM game.round WHERE id = {round.Id}"),
            "The straddle was not built: the close time had passed before the freeze was seen waiting (the machine stalled for seconds). Run it again.");
        var freezing = await db.ScalarAsync<int>($"SELECT s.pid FROM pg_stat_activity AS s WHERE {batch.ProcessID} = ANY (pg_blocking_pids(s.pid))");
        while (!await db.ScalarAsync<bool>($"SELECT clock_timestamp() > closes_at FROM game.round WHERE id = {round.Id}"))
        {
            await Task.Delay(50, Ct);
        }

        // The close, asked once the round is due: it waits BEHIND the freeze, for the same row.
        var close = store.CloseAsync(lease, round.Id, Thirteen, Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, freezing, 1, Ct));
        await holding.CommitAsync(Ct);
        var (frozen, closed) = (await freeze, await close);

        Assert.True(frozen, "The freeze, asked before the close time and first in line, did not apply.");
        Assert.False(closed, "The round was frozen AND closed.");
        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((RoundStatus.Voiding, (Dice?)null), (ended!.Status, ended.Dice));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// V9, the batch side: while a close holds the round row, a batch waits on its FOR SHARE — and once the round is no
    /// longer open, every bet is refused and no money moves. A batch that read the round without that lock would take
    /// the bet behind the close's back.
    /// </summary>
    [Fact]
    public async Task A_batch_waits_for_a_close_in_progress_and_is_then_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        var bet = TaiXiuWorld.Bet(player, Side.Tai, 5_000);

        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await connection.BeginTransactionAsync(Ct);
        await ExecuteAsync(connection, closing, $"SELECT 1 FROM game.round WHERE id = {round.Id} FOR NO KEY UPDATE");

        var batch = world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bet), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(batch.IsCompleted, "The batch went through while the round row was held by a close.");

        await ExecuteAsync(connection, closing, $"UPDATE game.round SET status = 5, closed_at = now() WHERE id = {round.Id}");
        await closing.CommitAsync(Ct);
        var outcome = await batch;

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refused[bet.RequestId]);
        Assert.Equal(10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM game.bet WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// V9, the close side: a batch in flight holds the round FOR SHARE; the close waits for it, and only then reads the
    /// bets — so the batch's bet is in the frozen set and gets its balancing refund written. A close that read the bets
    /// before its lock would leave it out.
    /// </summary>
    [Fact]
    public async Task A_close_waits_for_a_batch_in_flight_and_its_bets_are_in_the_frozen_set()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(0, Ct);
        await world.MakeDueAsync(round.Id, Ct);

        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var inFlight = await connection.BeginTransactionAsync(Ct);
        await ExecuteAsync(connection, inFlight, $"SELECT 1 FROM game.round WHERE id = {round.Id} FOR SHARE");
        await ExecuteAsync(connection, inFlight,
            $"INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ({round.Id}, {player.Id}, 1, 5000, 1)");
        await ExecuteAsync(connection, inFlight,
            $"INSERT INTO game.bet (request_id, round_id, player_id, login_id, side, amount) VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 1, 5000)");

        var close = world.Store.CloseAsync(lease, round.Id, Thirteen, Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(close.IsCompleted, "The close went ahead while a batch held the round.");

        await inFlight.CommitAsync(Ct);

        Assert.True(await close);
        // Alone on its side, the bet is refunded whole by balancing: it was in the set the close resolved.
        Assert.Equal(5_000, await db.ScalarAsync<long>($"SELECT refund FROM game.bet WHERE round_id = {round.Id}"));
        Assert.Equal(5_000, await db.ScalarAsync<long>($"SELECT refund FROM game.round_player WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// Why a batch's fate may be READ once its round is no longer open (review P5.6 round 2, M2-1): whatever takes the
    /// round out of "open" waits for the batches in flight, so none is still undecided when the new status shows. Here a
    /// batch is held just before its COMMIT while a freeze is asked: the freeze waits, and the fate is not told (the round
    /// is still open). Then the batch ends — its COMMIT goes through, or its session dies and the COMMIT finds no answer —
    /// the freeze follows, and the fate read says which: the bet is in the round, or it is not.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_fate_of_a_batch_is_sealed_only_once_the_batch_in_flight_has_ended(bool commits)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        var bet = TaiXiuWorld.Bet(player, Side.Tai, 5_000);
        var batch = TaiXiuWorld.Batch(round.Id, bet);
        var atCommit = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        db.Ledger.FaultInjector = async (point, connection, _) =>
        {
            if (point == LedgerFaultPoint.BeforeCommit)
            {
                atCommit.TrySetResult(connection.ProcessID);
                await release.Task;
            }
        };
        var posting = world.Store.PostBetBatchAsync(batch, Ct);
        var inFlight = await atCommit.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var freeze = world.Store.FreezeForVoidAsync(lease, round.Id, Ct);
        Assert.Equal(1L, await Backends.WaitForBlockedAsync(db.Admin, inFlight, 1, Ct));
        Assert.Null(await world.Store.ReadBetBatchFateAsync(batch, Ct));

        if (!commits)
        {
            Assert.True(await Backends.TerminateAsync(db.Admin, inFlight, Ct));
        }

        release.SetResult();
        var posted = await Record.ExceptionAsync(() => posting);
        Assert.True(await freeze);
        var fate = await world.Store.ReadBetBatchFateAsync(batch, Ct);

        Assert.NotNull(fate);
        if (commits)
        {
            Assert.Null(posted);
            Assert.Equal(new BetReceipt(5_000, 5_000, 1), Assert.Single(fate.Taken, t => t.Key == bet.RequestId).Value);
            Assert.Equal(5_000, await world.BalanceAsync(player.Main, Ct));
        }
        else
        {
            // The COMMIT was sent to a session that was gone: the ledger cannot know, and says so.
            Assert.Equal(UnknownOutcomeCause.CommitUnanswered, Assert.IsType<LedgerOutcomeUnknownException>(posted).Cause);
            Assert.Empty(fate.Taken);
            Assert.Null(Assert.Single(fate.Refused, r => r.Key == bet.RequestId).Value);
            Assert.Equal(10_000, await world.BalanceAsync(player.Main, Ct));
        }
    }

    /// <summary>
    /// The close checks its lease twice, and the second time is the one that counts (review P5.6 round 1, M-10). Its
    /// claim reads the lease in a snapshot taken BEFORE it waits for the batches in flight — up to the lock timeout —
    /// and a wait that ends without the round row having changed is not checked again. Here the lease changes hands
    /// during that wait: the claim still passes, and only the fence on the close's last statement keeps a host that no
    /// longer drives from closing the round with its own dice.
    /// </summary>
    [Fact]
    public async Task A_close_whose_lease_was_taken_while_it_waited_for_a_batch_closes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var a = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(a, Ct);
        var player = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(player, Side.Tai, 5_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);

        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var inFlight = await connection.BeginTransactionAsync(Ct);
        await ExecuteAsync(connection, inFlight, $"SELECT 1 FROM game.round WHERE id = {round.Id} FOR SHARE");

        var close = world.Store.CloseAsync(a, round.Id, Thirteen, Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(close.IsCompleted, "The close went ahead while a batch held the round.");
        // The lease runs out during the wait, and another host takes it. (Since review P5.6 round 2 it cannot change
        // hands as an OFFER here: an offered lease is not handed over while an open round is past its close time.)
        await world.ExpireLeaseAsync(Ct);
        var b = await world.LeaseAsync("host-b", Ct);
        await inFlight.CommitAsync(Ct);

        Assert.False(await close);
        var open = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((RoundStatus.Open, (Dice?)null), (open!.Status, open.Dice));
        Assert.Equal(0, await db.ScalarAsync<long>(
            $"SELECT (SELECT count(*) FROM game.bet WHERE round_id = {round.Id} AND refund IS NOT NULL) + (SELECT count(*) FROM game.round_player WHERE round_id = {round.Id} AND refund IS NOT NULL)"));
        // The host that drives now took the lease after the round's close time: it was not there, and refunds the round
        // (the owner's E7) — the round is its to end, not the first host's.
        Assert.True(await world.Store.FreezeMissedCloseAsync(b, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(b, round.Id, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- A settlement or void whose first look at the round is out of date (review P5.6 round 1, M-1) ----
    //
    // The store reads a round's positions before its transaction, to know which accounts to lock. Nothing makes that read
    // true by the time the round ends: these tests stop the call right after it (OneConnectionStore) and let the round
    // take bets and freeze before the call goes on.

    /// <summary>
    /// The read found no position, the round then took two bets and froze: the statement that ends a round nobody bet in
    /// must leave it alone. Ended there, the round would be settled (or voided) for good with every stake still in its
    /// escrow — and no transition leads out of a terminal status.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_round_that_took_bets_after_it_was_seen_empty_is_not_ended_with_its_escrow_full(bool settle)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await using var stopped = new OneConnectionStore(db);

        var (ending, gate) = await stopped.StopAfterFirstStatementAsync(store => EndAsync(store, lease, round.Id, settle), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await FreezeAsync(world, lease, round.Id, settle);
        Assert.False(ending.IsCompleted, "The call was not stopped between its read and its statement: nothing was raced.");
        await gate.DisposeAsync();

        Assert.False(await ending);
        Assert.Equal(settle ? RoundStatus.Closed : RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        // The next call starts from the frozen round and ends it with its money.
        Assert.True(await EndAsync(world.Store, lease, round.Id, settle));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(settle ? 10_000 - 5_000 + 9_900 : 10_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(settle ? 10_000 - 5_000 : 10_000, await world.BalanceAsync(b.Main, Ct));
    }

    /// <summary>
    /// The same refusal at the level of the statement alone, with no race: the very text the store sends to end a round
    /// nobody bet in — taken from the server's record of the store's own session, never copied here — is run by the runtime
    /// role, under a valid lease, against a frozen round that HAS positions. It must touch no row.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_statement_that_ends_a_round_nobody_bet_in_refuses_a_round_with_positions(bool settle)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await using var watched = new OneConnectionStore(db);
        var empty = await world.OpenAsync(lease, Ct);
        await FreezeAsync(world, lease, empty.Id, settle);
        Assert.True(await EndAsync(watched.Store, lease, empty.Id, settle));
        // The session's last statement, as the server recorded it.
        var statement = await db.ScalarAsync<string>($"SELECT query FROM pg_stat_activity WHERE application_name = '{watched.ApplicationName}'");
        Assert.StartsWith("UPDATE game.round", statement, StringComparison.Ordinal);

        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await FreezeAsync(world, lease, round.Id, settle);
        await using var command = db.App.CreateCommand(statement);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = lease.HolderId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = lease.Epoch });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = TaiXiuClassicGame.GameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = round.Id });
        // No delay asked: nothing but the positions is left to refuse it.
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = 0L });

        Assert.Equal(0, await command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(settle ? RoundStatus.Closed : RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// The read saw one stake of 5,000; the player then staked 3,000 more and the round froze. The refund is what the round
    /// holds when the void takes it — read inside the transaction, after the transition — not what was read before it.
    /// </summary>
    [Fact]
    public async Task A_void_refunds_what_the_frozen_round_holds_not_what_was_read_before_its_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await using var stopped = new OneConnectionStore(db);

        var (voiding, gate) = await stopped.StopAfterFirstStatementAsync(store => store.VoidAsync(lease, round.Id, Ct), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 3_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.False(voiding.IsCompleted, "The call was not stopped between its read and its transaction: nothing was raced.");
        await gate.DisposeAsync();

        Assert.True(await voiding);
        Assert.Equal(10_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// A player bet after the read: the frozen round names an account the transaction did not lock. Nothing is applied —
    /// neither the status nor a coin — the call answers "not done", and the next one, whose read is of the frozen round,
    /// pays everybody.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ending_whose_lock_list_missed_a_player_applies_nothing_and_the_next_call_pays(bool settle)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await using var stopped = new OneConnectionStore(db);

        var (ending, gate) = await stopped.StopAfterFirstStatementAsync(store => EndAsync(store, lease, round.Id, settle), Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await FreezeAsync(world, lease, round.Id, settle);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.False(ending.IsCompleted, "The call was not stopped between its read and its transaction: nothing was raced.");
        await gate.DisposeAsync();

        Assert.False(await ending);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(settle ? RoundStatus.Closed : RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await EndAsync(world.Store, lease, round.Id, settle));
        Assert.Equal(settle ? 10_000 - 5_000 + 9_900 : 10_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(settle ? 10_000 - 5_000 : 10_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// Both players were read, but before the close: no outcome yet, so no rake, so the rake account was not locked. The
    /// frozen round has a rake to book: again nothing is applied, and the next call settles it.
    /// </summary>
    [Fact]
    public async Task A_settlement_whose_lock_list_missed_the_rake_account_applies_nothing_and_the_next_call_pays()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        var b = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000), TaiXiuWorld.Bet(b, Side.Xiu, 5_000)), Ct);
        await using var stopped = new OneConnectionStore(db);

        var (settling, gate) = await stopped.StopAfterFirstStatementAsync(store => store.SettleAsync(lease, round.Id, Ct), Ct);
        await FreezeAsync(world, lease, round.Id, settle: true);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);
        var houseBefore = await world.HouseRakeAsync(Ct);
        Assert.False(settling.IsCompleted, "The call was not stopped between its read and its transaction: nothing was raced.");
        await gate.DisposeAsync();

        Assert.False(await settling);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(houseBefore + 100, await world.HouseRakeAsync(Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A position whose player has no main account is a broken invariant (sign-up opens both in one transaction), not a
    /// lock list out of date: it is reported as such, loudly — never as "not done", which a driver would repeat for ever.
    /// </summary>
    [Fact]
    public async Task A_position_of_a_player_without_a_main_account_is_an_error_not_a_call_to_repeat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.PlayerAsync(10_000, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(a, Side.Tai, 5_000)), Ct);
        await using (var orphan = db.Admin.CreateCommand(
            $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (77, 1, 'user77', 'name77', repeat('h', 20), 'zzzzzz77', text2ltree('77'));
            INSERT INTO game.round_player (round_id, player_id, side, stake, bets) VALUES ({round.Id}, 77, 2, 5000, 1)
            """))
        {
            await orphan.ExecuteNonQueryAsync(Ct);
        }

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var broken = await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Contains("players without a main account: 77.", broken.Message, StringComparison.Ordinal);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(RoundStatus.Voiding, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    private static Task<bool> EndAsync(TaiXiuRoundStore store, TaiXiuLease lease, long roundId, bool settle) =>
        settle ? store.SettleAsync(lease, roundId, Ct) : store.VoidAsync(lease, roundId, Ct);

    /// <summary>Freezes an open round as its ending needs it: closed with dice to be settled, or frozen to be voided.</summary>
    private static async Task FreezeAsync(TaiXiuWorld world, TaiXiuLease lease, long roundId, bool settle)
    {
        if (settle)
        {
            await world.MakeDueAsync(roundId, Ct);
            Assert.True(await world.Store.CloseAsync(lease, roundId, Thirteen, Ct));
        }
        else
        {
            Assert.True(await world.Store.FreezeForVoidAsync(lease, roundId, Ct));
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
