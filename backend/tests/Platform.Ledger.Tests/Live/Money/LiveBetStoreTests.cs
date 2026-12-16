using System.Globalization;
using Npgsql;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The live games' money on real PostgreSQL, through the runtime role (docs/THIET-KE-LIVE.md §5, CLAUDE.md §3): a round of ours
/// opens on the Dealer's round with our own window; bets are taken in one ledger transaction per batch and only while the round
/// is open on the database's clock AND the Dealer still bets; the settlement pays on the Dealer's result in one ledger transaction,
/// once, whoever runs it; a result recorded before our close, none in time, or one the rules cannot read freezes the round to a
/// refund; a late result pays nothing; and the escrow must hold every stake, or nothing moves.
/// </summary>
public sealed class LiveBetStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // -----------------------------------------------------------------------------------------------------------------
    // Opening
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_opens_on_the_newest_betting_Dealer_round_closing_the_margin_before_the_Dealer_and_only_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.DealerOpensAsync(7, TimeSpan.FromSeconds(30), Ct);

        var round = await world.Store.OpenNextAsync(lease, Timing, Ct);

        Assert.NotNull(round);
        Assert.Equal(7L, round.SessionId);
        Assert.Equal(LiveBetRoundStatus.Open, round.Status);
        Assert.Equal(Timing.CloseMargin, round.DealerClosesAt - round.ClosesAt);
        Assert.InRange(round.ClosesAt - round.OpensAt, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(27.5));
        // The same Dealer round again, and a second open round of the game: neither.
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));
        await world.DealerOpensAsync(8, TimeSpan.FromSeconds(30), Ct);
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));
    }

    [Fact]
    public async Task No_round_opens_on_a_Dealer_round_seen_too_late_with_the_switch_closed_without_the_lease_or_without_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // 7 s to the Dealer's close: 4 s left after the margin, under the least window.
        await world.DealerOpensAsync(7, TimeSpan.FromSeconds(7), Ct);
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));

        await world.DealerOpensAsync(8, TimeSpan.FromSeconds(60), Ct);
        var stale = lease with { Epoch = lease.Epoch - 1 };
        Assert.Null(await world.Store.OpenNextAsync(stale, Timing, Ct));
        var noRules = new LiveBetStore(db.App, db.Ledger, new TestCatalog(new OtherGameRules(new TestRules(0))), TimeProvider.System);
        Assert.Null(await noRules.OpenNextAsync(lease, Timing, Ct));
        Assert.NotNull(await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(GameId, open: false, "the tests", "closed", Ct));
        Assert.Null(await world.Store.OpenNextAsync(lease, Timing, Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet_round"));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Bets
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_batch_takes_its_requests_whole_in_one_transaction_and_refuses_the_others_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        var takenA = Request(alice, (A, 10_000), (Tie, 2_000));
        var exclusive = Request(alice, (B, 1_000));
        var tooMuch = Request(bob, (A, 200_000));
        var takenB = Request(bob, (B, 5_000));

        var outcome = await world.BetAsync(round.Id, Ct, takenA, exclusive, tooMuch, takenB);

        Assert.Equal(LiveBetFate.Taken, outcome.Answers[takenA.RequestId].Fate);
        Assert.Equal((LiveBetFate.Refused, LiveBetRefusal.ExclusiveGate), (outcome.Answers[exclusive.RequestId].Fate, outcome.Answers[exclusive.RequestId].Refusal));
        Assert.Equal(LiveBetRefusal.InsufficientFunds, outcome.Answers[tooMuch.RequestId].Refusal);
        Assert.Equal(LiveBetFate.Taken, outcome.Answers[takenB.RequestId].Fate);
        Assert.Equal(Funds - 12_000, outcome.Answers[takenA.RequestId].Balance);
        Assert.Equal(10_000, outcome.Answers[takenA.RequestId].Stakes[A]);
        Assert.Equal(Funds - 12_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(17_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await world.TransactionsAsync(round.Id));
        Assert.Equal("12000,5000", await db.ScalarAsync<string>("SELECT string_agg(stake::text, ',' ORDER BY player_id) FROM game.live_bet_player"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_batch_sent_again_under_its_key_moves_its_money_once_and_its_requests_read_as_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var batch = Batch(round.Id, Request(alice, (A, 10_000)));

        await world.Store.PostBetBatchAsync(batch, Ct);
        var again = await world.Store.PostBetBatchAsync(batch, Ct);
        // And the same request in a NEW batch: already in the round, not taken twice.
        var anew = await world.Store.PostBetBatchAsync(Batch(round.Id, batch.Requests[0]), Ct);

        Assert.Equal(LiveBetFate.Taken, again.Answers[batch.Requests[0].RequestId].Fate);
        Assert.Equal(LiveBetFate.AlreadyTaken, anew.Answers[batch.Requests[0].RequestId].Fate);
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await world.TransactionsAsync(round.Id));
    }

    [Theory]
    [InlineData(LedgerFaultPoint.AfterKeyClaimed)]
    [InlineData(LedgerFaultPoint.AfterPostingsResolved)]
    [InlineData(LedgerFaultPoint.AfterEntriesInserted)]
    [InlineData(LedgerFaultPoint.BeforeCommit)]
    public async Task A_batch_killed_anywhere_inside_and_sent_again_applies_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var batch = Batch(round.Id, Request(alice, (A, 10_000), (Tie, 1_000)));
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        // Whatever the attempt said, the writer sends the same batch again: the rows decide.
        _ = await Record.ExceptionAsync(() => world.Store.PostBetBatchAsync(batch, Ct));
        Assert.True(fault.Fired);
        db.Ledger.FaultInjector = null;
        var outcome = await world.Store.PostBetBatchAsync(batch, Ct);

        Assert.Equal(LiveBetFate.Taken, outcome.Answers[batch.Requests[0].RequestId].Fate);
        Assert.Equal(Funds - 11_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(11_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet"));
        Assert.Equal(1L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task No_bet_is_taken_once_the_Dealer_has_its_result_even_while_our_round_is_still_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.DealerResultAsync(7, "A", Ct);

        var request = Request(alice, (A, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);

        Assert.Equal(LiveBetRefusal.RoundClosed, outcome.Answers[request.RequestId].Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Equal(0L, await world.TransactionsAsync(round.Id));
    }

    [Fact]
    public async Task No_bet_is_taken_past_our_close_time_even_before_the_driver_closes_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);

        var request = Request(alice, (A, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);

        Assert.Equal("1", await world.RoundAsync(round.Id, "status"));
        Assert.Equal(LiveBetRefusal.RoundClosed, outcome.Answers[request.RequestId].Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
    }

    [Fact]
    public async Task A_close_that_comes_during_a_batch_waits_for_it_and_the_bet_is_in_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        // Our close a moment ahead (57 s to it, moved 55.5 s nearer): the batch starts before it, the close comes after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromMilliseconds(55_500), Ct);
        Task<int>? closing = null;
        db.Ledger.FaultInjector = async (point, _, ct) =>
        {
            if (point != LedgerFaultPoint.AfterEntriesInserted || closing is not null)
            {
                return;
            }

            // Inside the batch's transaction, its entries written, the round held FOR SHARE: the close time passes, the close comes.
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            closing = Task.Run(() => world.Store.CloseDueAsync(lease, Ct), Ct);
            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);
            Assert.False(closing.IsCompleted, "The close did not wait for the batch.");
        };

        var request = Request(alice, (A, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);
        db.Ledger.FaultInjector = null;

        Assert.Equal(1, await closing!);
        Assert.Equal(LiveBetFate.Taken, outcome.Answers[request.RequestId].Fate);
        Assert.Equal("2", await world.RoundAsync(round.Id, "status"));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Settlement
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_settlement_pays_every_player_on_the_Dealers_result_in_one_transaction_the_rake_and_the_house_their_part()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, rakeBp: 500);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 20_000)));

        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);

        // A pays 19 500 on 10 000: a win of 9 500, its rake 475 (5 %); B loses its 20 000.
        Assert.Equal(Funds - 10_000 + 19_025, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(475, await world.HouseRakeAsync());
        Assert.Equal(30_000 - 19_025 - 475, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal("3 A", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "result_raw")}");
        Assert.Equal("19025 475|0 0", await db.ScalarAsync<string>(
            "SELECT string_agg(returned || ' ' || rake, '|' ORDER BY player_id) FROM game.live_bet_player"));
        Assert.Equal(2L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Two_settlers_at_once_settle_once_and_a_second_settlement_later_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerResultAsync(7, "A", Ct);

        var settled = await Task.WhenAll(
            Task.Run(() => world.Store.SettleAsync(lease, round.Id, Ct), Ct),
            Task.Run(() => world.Store.SettleAsync(lease, round.Id, Ct), Ct));
        var later = await world.Store.SettleAsync(lease, round.Id, Ct);

        // The two may both report "settled" (one of them found the key applied): the money moved once.
        Assert.Contains(true, settled);
        Assert.False(later);
        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_result_the_upstream_changes_after_the_payout_is_kept_as_a_conflict_and_pays_nothing_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)), Request(bob, (B, 10_000)));
        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);

        var changed = await world.DealerResultAsync(7, "B", Ct);

        Assert.Equal(LiveSettleResult.AlreadyDifferentResult, changed.Result);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_round_conflict WHERE game_id = {GameId} AND session_id = 7"));
    }

    [Fact]
    public async Task The_escrow_brake_pays_nothing_when_the_escrow_does_not_hold_the_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerResultAsync(7, "A", Ct);
        // A position that says more than the escrow holds (as the OWNER, its triggers off).
        await using (var tamper = db.Admin.CreateCommand(
            "BEGIN; SET LOCAL session_replication_role = replica; UPDATE game.live_bet_player SET stake = stake + 1000; UPDATE game.live_bet SET amount = amount + 1000; COMMIT"))
        {
            await tamper.ExecuteNonQueryAsync(Ct);
        }

        var refused = await Assert.ThrowsAsync<LiveEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(round.Id, refused.RoundId);
        Assert.Equal("2", await world.RoundAsync(round.Id, "status"));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Freezing and refunds
    // -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_result_recorded_before_our_close_freezes_the_round_and_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.DealerResultAsync(7, "A", Ct);

        var due = Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct));
        Assert.Equal(LiveRoundDue.FreezeResultBeforeClose, due.Due);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.ResultBeforeClose, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));

        Assert.Equal("4 2", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "void_reason")}");
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_round_with_no_result_in_time_is_refunded_and_a_result_that_comes_after_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        // Not yet: the void-after has not passed.
        Assert.False(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);

        Assert.Equal(LiveRoundDue.FreezeNoResult, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        await world.DealerResultAsync(7, "A", Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal("4 1", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "void_reason")}");
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_late_result_that_comes_before_the_freeze_is_paid_and_the_freeze_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);
        // Past the void-after, the result comes before the driver froze the round: whichever comes first decides, never both.
        await world.DealerResultAsync(7, "A", Ct);

        Assert.Equal(LiveRoundDue.Settle, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.False(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
    }

    [Fact]
    public async Task A_result_the_rules_cannot_read_is_never_paid_the_round_is_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.DealerResultAsync(7, "Z", Ct);

        var due = Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct));
        Assert.Equal(LiveRoundDue.FreezeUnreadable, due.Due);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Refused for a result the rules CAN read: only the string that was judged unreadable freezes.
        Assert.False(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.UnreadableResult, Timing, "A", Ct));
        Assert.True(await world.Store.FreezeAsync(lease, round.Id, LiveVoidReason.UnreadableResult, Timing, due.ResultRaw, Ct));
        Assert.True(await world.Store.RefundAsync(lease, round.Id, Ct));

        Assert.Equal("4 3", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "void_reason")}");
        Assert.Equal(Funds, await world.BalanceAsync(alice.Main, Ct));
    }

    /// <summary>
    /// Review of C2.6: a result the rules read but whose returns leave out a gate the round holds bets on cannot settle THAT round — it is
    /// refunded, never paid and never left closed for ever (it would hold its game's other rounds). A round without such a bet is settled on
    /// the very same result, and keeps the rake it was settled with.
    /// </summary>
    [Fact]
    public async Task A_round_whose_bets_the_rules_cannot_price_on_the_result_is_refunded_and_one_they_can_price_is_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, rakeBp: 500);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        var bob = await world.Players.PlayerAsync(Funds, Ct);

        // "AB" prices A and B, not Tie. A round with no Tie bet: settled on it, 475 of alice's win raked.
        var priced = await world.OpenAsync(lease, 1, Ct);
        await world.BetAsync(priced.Id, Ct, Request(alice, (A, 10_000)));
        await world.CloseAsync(lease, priced.Id, Ct);
        await world.DealerResultAsync(1, "AB", Ct);
        Assert.Equal(LiveRoundDue.Settle, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.True(await world.Store.SettleAsync(lease, priced.Id, Ct));
        Assert.Equal("3 500", $"{await world.RoundAsync(priced.Id, "status")} {await world.RoundAsync(priced.Id, "rake_bp")}");
        Assert.Equal(Funds - 10_000 + 19_025, await world.BalanceAsync(alice.Main, Ct));

        // A round with a Tie bet on the same result: nothing paid, frozen as unreadable, every stake back.
        var unpriced = await world.OpenAsync(lease, 2, Ct);
        await world.BetAsync(unpriced.Id, Ct, Request(alice, (Tie, 2_000)), Request(bob, (A, 5_000)));
        await world.CloseAsync(lease, unpriced.Id, Ct);
        await world.DealerResultAsync(2, "AB", Ct);
        var due = Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct));
        Assert.Equal((unpriced.Id, LiveRoundDue.FreezeUnreadable), (due.RoundId, due.Due));
        Assert.False(await world.Store.SettleAsync(lease, unpriced.Id, Ct));
        Assert.True(await world.Store.FreezeAsync(lease, unpriced.Id, LiveVoidReason.UnreadableResult, Timing, due.ResultRaw, Ct));
        Assert.True(await world.Store.RefundAsync(lease, unpriced.Id, Ct));

        Assert.Equal("4 3 -", $"{await world.RoundAsync(unpriced.Id, "status")} {await world.RoundAsync(unpriced.Id, "void_reason")} {await world.RoundAsync(unpriced.Id, "rake_bp")}");
        Assert.Equal(Funds - 10_000 + 19_025, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(unpriced.Id, Ct));
    }

    [Fact]
    public async Task What_is_due_for_each_round_follows_its_status_its_close_and_the_Dealers_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // Open, its close come — and the result came after our close time while the driver was late: close it, then settle it.
        var late = await world.OpenAsync(lease, 7, Ct);
        await world.ShiftAsync(late.Id, TimeSpan.FromMinutes(2), Ct);
        await world.DealerResultAsync(7, "A", Ct);
        Assert.Equal(LiveRoundDue.Close, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.Equal(1, await world.Store.CloseDueAsync(lease, Ct));
        Assert.Equal(LiveRoundDue.Settle, Assert.Single(await world.Store.ReadDueAsync(GameId, Timing, Ct)).Due);
        Assert.True(await world.Store.SettleAsync(lease, late.Id, Ct));
        Assert.Empty(await world.Store.ReadDueAsync(GameId, Timing, Ct));

        // Open and betting, no result: nothing yet.
        await world.OpenAsync(lease, 8, Ct);
        Assert.Empty(await world.Store.ReadDueAsync(GameId, Timing, Ct));
    }

    [Fact]
    public async Task A_holder_whose_lease_was_taken_over_moves_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, Request(alice, (A, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        Assert.True(await world.Store.OfferLeaseAsync(lease, Ct));
        var taken = await world.LeaseAsync("host-b", Ct);

        Assert.Equal(0, await world.Store.CloseDueAsync(lease, Ct));
        Assert.Equal(1, await world.Store.CloseDueAsync(taken, Ct));
        await world.DealerResultAsync(7, "A", Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(alice.Main, Ct));
        Assert.True(await world.Store.SettleAsync(taken, round.Id, Ct));
        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Đợt Live 2 (V450, live-core-10): the new games plug into the money layer as it is
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Each game V450 brings and this repository keeps — Volta 313, Baccarat Long Bảo C5 328, Roulette C5 435 (Volta S 325 went with V736) — runs the money
    /// layer through the runtime role exactly as the nine: its lease and switch are there, the Dealer's round enters the mirror, our
    /// round opens on it, a bet is taken in one transaction and the settlement pays on the Dealer's result. Before V450 the
    /// database refused each of them (ck_live_round_game, ck_live_bet_round_game).
    /// </summary>
    [Theory]
    [InlineData(313)]
    [InlineData(328)]
    [InlineData(435)]
    public async Task Each_new_live_game_opens_takes_a_bet_and_pays_through_the_runtime_role(short game)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A table whose results carry a lightning (Roulette C5 435) settles with one, never without (live-core-15): here none named.
        var lightning = LiveRoundStore.CarriesLightning.Contains(game);
        var world = await LiveWorld.CreateAsync(db, Ct, game: game, lightning: lightning);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, 7, Ct);
        var alice = await world.Players.PlayerAsync(Funds, Ct);

        var request = Request(alice, (A, 10_000));
        var bet = await world.BetAsync(round.Id, Ct, request);
        Assert.Equal(LiveBetFate.Taken, bet.Answers[request.RequestId].Fate);
        if (lightning)
        {
            await world.CloseAsync(lease, round.Id, Ct);
            Assert.Equal(LiveSettleResult.Settled, (await world.DealerResultWithLightningAsync(round.SessionId, "A", "", Ct)).Result);
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        }
        else
        {
            await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        }

        Assert.Equal(game.ToString(CultureInfo.InvariantCulture), await world.RoundAsync(round.Id, "game_id"));
        Assert.Equal(lightning ? "3 A|" : "3 A", $"{await world.RoundAsync(round.Id, "status")} {await world.RoundAsync(round.Id, "result_raw")}");
        Assert.Equal(Funds - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(2L, await world.TransactionsAsync(round.Id));
        await AssertLedgerHoldsAsync(db);
    }

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }

    /// <summary>Rules of another game: the catalog has none for the tests' game.</summary>
    private sealed class OtherGameRules(ILiveRules rules) : ILiveRules
    {
        public short GameId => 999;

        public IReadOnlyList<short> Gates => rules.Gates;

        public LiveStakeLimits Limits => rules.Limits;

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => rules.ExclusiveGates;

        public int RakeBp => rules.RakeBp;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => rules.Returns(resultRaw);

        public string GateWords(short gate) => rules.GateWords(gate);

        public string ResultWords(string resultRaw) => rules.ResultWords(resultRaw);
    }
}
