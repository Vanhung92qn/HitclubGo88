using Games.Roulette;
using Npgsql;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Roulette;

/// <summary>
/// The client's <c>cancel-bet</c> (docs/THIET-KE-ROULETTE.md §4.6), the money path Roulette alone has, on real PostgreSQL. What can
/// go wrong is a race and a retry: the cancel against the close that freezes the bets, against another cancel, against a batch;
/// and a cancel whose outcome nobody heard. Every test ends on the same question: did the ledger move exactly once.
/// </summary>
public sealed class RouletteCancelTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cancel_gives_everything_back_and_leaves_the_round_as_if_nothing_was_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 3_000), (1, 2_000)));
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (RouletteWorld.Red, 7_000)));
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(other, 1, (RouletteWorld.Red, 1_000)));

        var outcome = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        Assert.Null(outcome.Refusal);
        Assert.Equal(new Dictionary<int, long> { [RouletteWorld.Red] = 7_000, [1] = 2_000 }, outcome.Cancelled);
        Assert.Equal(9_000, outcome.Amount);
        Assert.Empty(outcome.Stakes);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1_000, await world.EscrowAsync(round.Id, Ct));
        // The other player's money stays; a gate emptied keeps a total of 0, to be told.
        var totals = await world.Store.ReadGateTotalsAsync(round.Id, Ct);
        Assert.Equal(1_000, totals[RouletteWorld.Red]);
        Assert.Equal(0, totals[1]);
        Assert.Empty((await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct)).Stakes);
    }

    [Fact]
    public async Task After_a_cancel_the_player_bets_again_from_nothing_and_only_that_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (Gates.StraightOf(17), 10_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        // The client counts its totals from nothing and goes on numbering (GameState3959.ts:245).
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (RouletteWorld.Black, 2_000)));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2, (await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct)).LastIndex);

        await world.CloseAndSettleOnAsync(lease, round.Id, 17, Ct);

        // 17, the number the cancelled straight named, pays nothing for it; black pays 2,000 × 2.
        Assert.Equal(Funds - 2_000 + 4_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(10_000, await db.ScalarAsync<long>($"SELECT cancelled FROM game.roulette_round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
    }

    [Fact]
    public async Task A_player_who_cancelled_and_stayed_out_settles_for_nothing_and_the_round_settles()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        await world.CloseAndSettleOnAsync(lease, round.Id, 1, Ct);

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(RouletteRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_voided_round_gives_back_only_what_a_cancel_did_not()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (RouletteWorld.Black, 3_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task With_nothing_on_the_table_a_cancel_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var outcome = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        Assert.Equal(RouletteCancelRefusal.NothingToCancel, outcome.Refusal);
        Assert.Empty(outcome.Cancelled);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task After_the_close_time_a_cancel_is_refused_even_before_the_close_runs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var outcome = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        Assert.Equal(RouletteCancelRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_closed_round_refuses_a_cancel_and_pays_as_it_stood()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.CloseAsync(lease, round.Id, Ct);

        var outcome = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        Assert.Equal(RouletteCancelRefusal.BettingClosed, outcome.Refusal);
        await world.LayResultAsync(round.Id, 1, Ct);
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds - 5_000 + 10_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_ended_login_cancels_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));

        var outcome = await world.Store.CancelBetsAsync(new RouletteCancelRequest(Guid.NewGuid(), round.Id, player.LoginId + 999_999, player.Id, "c1"), Ct);

        Assert.Equal(RouletteCancelRefusal.SessionEnded, outcome.Refusal);
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- The copies: never twice ----

    [Fact]
    public async Task A_copy_of_the_command_is_answered_from_the_first_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player, "the-command"), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (RouletteWorld.Black, 3_000)));

        // The copy finds what the first did; the bet placed since stays.
        var copy = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player, "the-command"), Ct);

        Assert.Null(copy.Refusal);
        Assert.Equal(new Dictionary<int, long> { [RouletteWorld.Red] = 5_000 }, copy.Cancelled);
        Assert.Equal(new Dictionary<int, long> { [RouletteWorld.Black] = 3_000 }, copy.Stakes);
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_cancel WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task The_same_request_sent_again_after_its_answer_was_lost_moves_nothing_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        var request = RouletteWorld.Cancel(round.Id, player);

        await world.Store.CancelBetsAsync(request, Ct);
        var again = await world.Store.CancelBetsAsync(request, Ct);

        Assert.Null(again.Refusal);
        Assert.Equal(5_000, again.Amount);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'rl:cancel:%'"));
    }

    [Fact]
    public async Task A_cancel_killed_before_its_commit_leaves_nothing_and_the_same_request_then_applies_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        var request = RouletteWorld.Cancel(round.Id, player);

        db.Ledger.FaultInjector = (point, _, _) =>
            point == LedgerFaultPoint.AfterEntriesInserted ? throw new InvalidOperationException("The host died here.") : Task.CompletedTask;
        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.CancelBetsAsync(request, Ct));
        db.Ledger.FaultInjector = null;

        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.roulette_cancel WHERE round_id = {round.Id}"));
        Assert.Single((await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct)).Stakes);

        var outcome = await world.Store.CancelBetsAsync(request, Ct);

        Assert.Null(outcome.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_late_copy_of_a_bet_taken_before_the_cancel_is_not_taken_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var bet = RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000));
        await world.BetAsync(round.Id, Ct, bet);
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);

        var late = await world.BetAsync(round.Id, Ct, new BetRequest(Guid.NewGuid(), player.LoginId, player.Id, 1, bet.Stakes));

        Assert.Equal(RouletteBetFate.Refused, late.Answers.Single().Value.Fate);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- The races, on real connections ----

    /// <summary>
    /// A batch's fate is what the writer answers once the round has closed. A request of a batch applied before a cancel was taken, and it holds nothing now: the money it took came
    /// back with the cancel. A request that was never applied is not taken by being read, whatever the cancel left.
    /// </summary>
    [Fact]
    public async Task The_fate_of_a_batch_read_after_a_cancel_says_what_it_came_to_and_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var applied = RouletteWorld.Batch(round.Id, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.PostBetBatchAsync(applied, global::Games.Roulette.GateLimits.Approved, Ct);
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        var neverApplied = RouletteWorld.Batch(round.Id, RouletteWorld.Request(player, 2, (RouletteWorld.Red, 5_000)));

        Assert.Null(await world.Store.ReadBetBatchFateAsync(applied, Ct));
        await world.CloseAsync(lease, round.Id, Ct);

        var taken = await world.Store.ReadBetBatchFateAsync(applied, Ct);
        var answer = taken!.Answers[applied.Requests[0].RequestId];
        Assert.Equal(RouletteBetFate.Taken, answer.Fate);
        Assert.Empty(answer.Stakes);

        var never = await world.Store.ReadBetBatchFateAsync(neverApplied, Ct);
        Assert.Equal(RouletteBetFate.Refused, never!.Answers[neverApplied.Requests[0].RequestId].Fate);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>The cancel holds the round FOR SHARE when the close comes: the close waits, and finds the money already gone.</summary>
    [Fact]
    public async Task A_close_that_comes_during_a_cancel_waits_for_it_and_the_money_is_back_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        // The close time a moment ahead: the cancel starts before it, the close after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(17_500), Ct);
        Task<RouletteClose>? closing = null;
        var closeTime = (await world.Store.ReadRoundAsync(round.Id, Ct))!.Times.Closes;

        db.Ledger.FaultInjector = async (point, _, ct) =>
        {
            if (point != LedgerFaultPoint.AfterEntriesInserted || closing is not null)
            {
                return;
            }

            // Inside the cancel's transaction, its entries written, the round held FOR SHARE: let the close time pass.
            var wait = closeTime - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(200);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct);
            }

            closing = Task.Run(() => world.Store.CloseAsync(lease, round.Id, Ct), Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);
            Assert.False(closing.IsCompleted, "The close did not wait for the cancel.");
        };

        var outcome = await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        db.Ledger.FaultInjector = null;
        var close = await closing!;

        Assert.Null(outcome.Refusal);
        Assert.True(close.Closed);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.LayResultAsync(round.Id, 1, Ct);    // 1 is red: the cancelled bet must not be paid.
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>The close has the round when the cancel comes: the cancel waits, finds it closed, moves nothing.</summary>
    [Fact]
    public async Task A_cancel_that_comes_during_a_close_waits_for_it_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));

        // A close in flight: the round's row written, the transaction not yet committed.
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var close = new NpgsqlCommand($"UPDATE game.roulette_round SET status = 2, closed_at = now(), result = 2 WHERE id = {round.Id}", connection, transaction))
        {
            Assert.Equal(1, await close.ExecuteNonQueryAsync(Ct));
        }

        var cancel = Task.Run(() => world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct), Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        Assert.False(cancel.IsCompleted, "The cancel did not wait for the close.");
        await transaction.CommitAsync(Ct);
        var outcome = await cancel;

        Assert.Equal(RouletteCancelRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        await world.SettleAsync(lease, round.Id, Ct);   // 2 is black: the red bet, which stayed, loses.
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>Whichever way it falls with no help: all back or nothing, never both, and the books balance.</summary>
    [Fact]
    public async Task A_cancel_racing_the_close_gives_all_back_or_nothing_never_both()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        for (var i = 0; i < 15; i++)
        {
            var round = await world.BettingAsync(lease, Ct);
            var player = await world.Players.PlayerAsync(Funds, Ct);
            await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));

            // The close time just ahead, nearer each run: both go at it at once.
            await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(18_800 + (i * 10)), Ct);
            var cancel = Task.Run(() => world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct), Ct);
            RouletteClose close;
            do
            {
                close = await world.Store.CloseAsync(lease, round.Id, Ct);
            }
            while (!close.Closed);

            var outcome = await cancel;
            await world.LayResultAsync(round.Id, 2, Ct);    // 2 is black: the red bet, if it stayed, loses.
            await world.SettleAsync(lease, round.Id, Ct);

            Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
            Assert.Equal(outcome.Refusal is null ? Funds : Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        }
    }

    [Fact]
    public async Task Eight_cancels_at_once_give_the_money_back_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000), (1, 1_000)));

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct), Ct)));

        Assert.Single(outcomes, outcome => outcome.Refusal is null);
        Assert.Equal(7, outcomes.Count(outcome => outcome.Refusal == RouletteCancelRefusal.NothingToCancel));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Cancels_and_batches_at_once_leave_every_record_of_the_stakes_agreeing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var work = new List<Task>();
        for (var i = 1; i <= 12; i++)
        {
            var index = i;
            work.Add(Task.Run(() => world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, index, (RouletteWorld.Red, 1_000 * index)), RouletteWorld.Request(other, index, (RouletteWorld.Black, 1_000 * index))), Ct));
            if (i % 3 == 0)
            {
                work.Add(Task.Run(() => world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct), Ct));
            }
        }

        await Task.WhenAll(work);

        var held = (await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct)).Stakes.Values.Sum();
        var heldOther = (await world.Store.ReadPlayerRoundAsync(round.Id, other.Id, Ct)).Stakes.Values.Sum();
        Assert.Equal(held + heldOther, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(Funds - held, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(Funds - heldOther, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(held, await db.ScalarAsync<long>($"SELECT stake FROM game.roulette_round_player WHERE round_id = {round.Id} AND player_id = {player.Id}"));
        Assert.Equal(held + heldOther, (await world.Store.ReadGateTotalsAsync(round.Id, Ct)).Values.Sum());

        await world.CloseAndSettleOnAsync(lease, round.Id, 1, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }
}
