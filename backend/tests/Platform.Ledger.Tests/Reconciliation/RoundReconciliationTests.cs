using System.Globalization;
using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;
using Games.TaiXiu.Classic;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of game rounds (docs/THIET-KE-P5.md §4.13), against rounds played through the real store. Each
/// check gets its own break — a ledger transaction no game would post, or a row rewritten as the OWNER — and must report
/// exactly it: the right check, the right round, nothing spurious.
/// </summary>
public sealed class RoundReconciliationTests(PostgresFixture fixture)
{
    private static readonly Dice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rounds_settled_voided_and_open_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var open = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.Store.PostBetBatchAsync(TaiXiuWorld.Batch(open.Id, TaiXiuWorld.Bet(played.Tai, Side.Tai, 2_000)), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // An OPEN game, its switch last changed a day ago: nothing to say of it.
        Assert.Empty(report.Notices);
    }

    /// <summary>
    /// Rounds nobody bet in — one settled, one refunded, one open — have no escrow account at all: a round's first bet
    /// batch opens it, not its opening (review P5.6 round 2, M2-6). They reconcile clean: no check takes a round for one
    /// that has an account.
    /// </summary>
    [Fact]
    public async Task Rounds_nobody_bet_in_have_no_escrow_account_and_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var settled = await world.OpenAsync(lease, Ct);
        await world.MakeDueAsync(settled.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        await world.OpenAsync(lease, Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.round"));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.RoundEscrow}"));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:round:escrow", played.Tai.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.EndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var open = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.Store.PostBetBatchAsync(TaiXiuWorld.Batch(open.Id, TaiXiuWorld.Bet(played.Tai, Side.Tai, 2_000)), Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.RoundEscrow, open.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:round:live", escrow, played.Tai.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.LiveRoundEscrowHoldsItsBets, open.Id);
    }

    [Fact]
    public async Task A_stored_outcome_that_does_not_return_the_stakes_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Tai.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        // Once every outcome is there, returning the stakes follows from each outcome following the dice and both sides
        // holding the same: it cannot break alone. The payout written here is also not the dice's, and not what was paid.
        AssertExactly(
            report,
            log,
            played.Settled.Id,
            ReconciliationCheck.RoundOutcomeReturnsItsStakes,
            ReconciliationCheck.RoundOutcomeFollowsItsDice,
            ReconciliationCheck.RoundPaidEachPlayerItsOutcome);
    }

    /// <summary>
    /// A round with dice whose positions lack their outcome (review P5.6 round 1, M-5). SQL's sum over nothing but NULLs is
    /// NULL, and a comparison with NULL is not true: the check used to drop exactly the round where EVERY outcome is missing.
    /// And a loser's outcome is three zeros: with only the loser's missing, the others still return every stake.
    /// </summary>
    [Theory]
    [InlineData("UPDATE game.round_player SET refund = NULL, payout = NULL, rake = NULL WHERE round_id = {0}", 2)]
    [InlineData("UPDATE game.round_player SET refund = NULL, payout = NULL, rake = NULL WHERE round_id = {0} AND side = 2", 1)]
    public async Task A_round_with_dice_and_a_position_without_its_outcome_is_reported(string reset, int rows)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var closed = await CloseAsync(db);
        await CorruptAsync(db, string.Format(CultureInfo.InvariantCulture, reset, closed.Round.Id), rows);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundOutcomeReturnsItsStakes, closed.Round.Id);
    }

    [Fact]
    public async Task Rake_booked_unlike_the_rake_the_positions_stored_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        // The outcome still returns the stakes: only the split between payout and rake changed.
        await CorruptAsync(
            db,
            $"UPDATE game.round_player SET payout = payout - 1, rake = rake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Tai.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        // The split written here is not the dice's either, and the payout no longer what the settlement paid.
        AssertExactly(
            report,
            log,
            played.Settled.Id,
            ReconciliationCheck.RoundRakeIsBooked,
            ReconciliationCheck.RoundOutcomeFollowsItsDice,
            ReconciliationCheck.RoundPaidEachPlayerItsOutcome);
    }

    // ---- Who was paid what (review P5.6 round 1, M-3) ----
    //
    // The checks above compare a round's TOTALS. Money paid to the wrong player, or an outcome that contradicts the dice,
    // keeps every total: each check below looks at one player, or one side, and each has a break that only it reports.

    /// <summary>
    /// The finding itself: winner and loser swap payout and rake before the settlement. The escrow brake sees the same
    /// sums and pays the loser; the escrow empties, the outcome returns the stakes, the rake booked is the rake stored.
    /// </summary>
    [Fact]
    public async Task An_outcome_that_pays_the_loser_is_reported_though_every_total_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var closed = await CloseAsync(db);
        await CorruptAsync(
            db,
            $"""
            UPDATE game.round_player AS p SET payout = o.payout, rake = o.rake
              FROM game.round_player AS o
             WHERE p.round_id = {closed.Round.Id} AND o.round_id = p.round_id AND o.player_id <> p.player_id
            """,
            rows: 2);
        Assert.True(await closed.World.Store.SettleAsync(closed.Lease, closed.Round.Id, Ct));
        Assert.Equal(100_000 - 3_000 + 5_940, await closed.World.BalanceAsync(closed.Xiu.Main, Ct));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundOutcomeFollowsItsDice, closed.Round.Id);
        // Both rows are wrong, each its own way: the winner holds a loser's outcome and the loser a winner's.
        Assert.Contains("2 positions", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>The rake alone: the payout is still the dice's, the rake stored is one more than the round's rate gives.</summary>
    [Fact]
    public async Task A_rake_that_is_not_the_rounds_rate_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.round_player SET rake = rake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Tai.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(
            report,
            log,
            played.Settled.Id,
            ReconciliationCheck.RoundOutcomeFollowsItsDice,
            ReconciliationCheck.RoundOutcomeReturnsItsStakes,
            ReconciliationCheck.RoundRakeIsBooked);
    }

    /// <summary>
    /// What the real rules store never contradicts the reconciler's own reading of them: the edge of Tài and Xỉu (10 and
    /// 11), a triple, a rake that does not divide, other rates than the default, a side nobody bet on.
    /// </summary>
    [Theory]
    [InlineData(1, 3, 6, 5_000, 3_000, 200)]
    [InlineData(1, 4, 6, 5_000, 3_000, 200)]
    [InlineData(6, 6, 6, 3_000, 5_000, 200)]
    [InlineData(1, 1, 1, 3_000, 5_000, 200)]
    [InlineData(2, 5, 6, 1_234, 1_234, 200)]
    [InlineData(2, 5, 6, 3_000, 5_000, 333)]
    [InlineData(2, 5, 6, 4_000, 4_000, 0)]
    [InlineData(2, 5, 6, 4_000, 4_000, 10_000)]
    [InlineData(2, 5, 6, 5_000, 0, 200)]
    public async Task Rounds_resolved_by_the_real_rules_reconcile_clean(int first, int second, int third, long taiStake, long xiuStake, int rakeBasisPoints)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var parameters = new RoundParameters(TaiXiuWorld.Parameters.Betting, TaiXiuWorld.Parameters.Paying, rakeBasisPoints, TaiXiuWorld.Parameters.MinimumStake);
        var round = await world.Store.OpenAsync(lease, parameters, Ct);
        var bets = new List<BetRequest> { TaiXiuWorld.Bet(tai, Side.Tai, taiStake) };
        if (xiuStake > 0)
        {
            bets.Add(TaiXiuWorld.Bet(xiu, Side.Xiu, xiuStake));
        }

        Assert.Empty((await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round!.Id, [.. bets]), Ct)).Refused);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, new Dice(first, second, third), Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// A round whose id is also a player's id — the winner's. An escrow account is owned by a round, a main account by a
    /// player, and both owners are plain numbers: what a player was paid is read from MAIN accounts only, or this player
    /// would be charged with its round's escrow going out.
    /// </summary>
    [Fact]
    public async Task A_round_with_the_same_id_as_one_of_its_players_reconciles_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        await db.ScalarAsync<long>($"SELECT setval(pg_get_serial_sequence('game.round', 'id'), {tai.Id - 1})");
        var round = await world.OpenAsync(lease, Ct);
        Assert.Equal(tai.Id, round.Id);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task A_matched_total_that_is_not_what_each_side_holds_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.round SET matched = matched + 1 WHERE id = {played.Settled.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundMatchedIsEachSidesStake, played.Settled.Id);
    }

    /// <summary>
    /// One side's refund rewritten: that side no longer holds the round's matched total — and everything computed from the
    /// refund breaks with it. Each side in turn, so that the comparison of each is seen to report.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refund_rewritten_on_one_side_is_reported_by_every_check_it_breaks(bool onTai)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        // Tài was refunded 2,000 of its 5,000: one less. Xỉu, the loser, was refunded nothing: one more.
        await CorruptAsync(db, onTai
            ? $"UPDATE game.round_player SET refund = refund - 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Tai.Id}"
            : $"UPDATE game.round_player SET refund = refund + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Xiu.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        ReconciliationCheck[] broken =
        [
            ReconciliationCheck.RoundMatchedIsEachSidesStake,
            ReconciliationCheck.RoundOutcomeReturnsItsStakes,
            ReconciliationCheck.RoundPositionsEqualTheirBets,
            ReconciliationCheck.RoundPaidEachPlayerItsOutcome,
        ];
        // The winner's payout is twice its matched stake: with another refund it is no longer the dice's. A loser is paid
        // nothing whatever its refund.
        AssertExactly(report, log, played.Settled.Id, onTai ? [.. broken, ReconciliationCheck.RoundOutcomeFollowsItsDice] : broken);
    }

    [Theory]
    [InlineData("UPDATE game.bet SET amount = amount + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.bet SET refund = refund - 1 WHERE round_id = {0} AND player_id = {1}")]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Tai.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundPositionsEqualTheirBets, played.Settled.Id);
    }

    /// <summary>
    /// A bet WITHOUT its refund in a round that has dice (review P5.6 round 2, M2-5). The comparison of a position's refund
    /// with the sum of its bets' saw none of these: a sum skips a NULL, and is NULL over nothing else — which no
    /// comparison finds. Every bet of the round; the loser's one bet, refunded nothing; and one bet of the winner's two,
    /// the one refunded nothing, where the other alone still sums to the position's refund. Nothing else reads a bet's
    /// refund: the first to notice was a player asking for the session's detail (cmd 1007), which throws on it.
    /// </summary>
    [Theory]
    [InlineData("UPDATE game.bet SET refund = NULL WHERE round_id = {0}", 3)]
    [InlineData("UPDATE game.bet SET refund = NULL WHERE round_id = {0} AND player_id = {2}", 1)]
    [InlineData("UPDATE game.bet SET refund = NULL WHERE id = (SELECT min(b.id) FROM game.bet AS b WHERE b.round_id = {0} AND b.player_id = {1})", 1)]
    public async Task A_round_with_dice_and_a_bet_without_its_refund_is_reported(string reset, int rows)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Tài in two bets: balancing refunds the newest first — the second whole (2,000), the first nothing.
        var closed = await CloseAsync(db, 3_000, 2_000);
        long[] stored = [0, 2_000];
        Assert.Equal(stored, await RefundsAsync(db, closed.Round.Id, closed.Tai.Id));
        await CorruptAsync(db, string.Format(CultureInfo.InvariantCulture, reset, closed.Round.Id, closed.Tai.Id, closed.Xiu.Id), rows);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundPositionsEqualTheirBets, closed.Round.Id);
    }

    /// <summary>
    /// The right total to the wrong players: after the settlement the two players' positions — and their bets — change
    /// hands. Every position still follows the dice and its bets, every total still holds; only the ledger says that the
    /// player now holding the loser's position was paid the winner's money.
    /// </summary>
    [Fact]
    public async Task A_settlement_that_paid_one_players_outcome_to_another_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(
            db,
            $"""
            UPDATE game.round_player AS p
               SET side = o.side, stake = o.stake, bets = o.bets, refund = o.refund, payout = o.payout, rake = o.rake
              FROM game.round_player AS o
             WHERE p.round_id = {played.Settled.Id} AND o.round_id = p.round_id AND o.player_id <> p.player_id
            """,
            rows: 2);
        await CorruptAsync(
            db,
            $"""
            UPDATE game.bet SET player_id = CASE player_id WHEN {played.Tai.Id} THEN {played.Xiu.Id} ELSE {played.Tai.Id} END
             WHERE round_id = {played.Settled.Id}
            """,
            rows: 2);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundPaidEachPlayerItsOutcome, played.Settled.Id);
    }

    /// <summary>A void refunds each stake whole: a position — and its bet — one coin larger than what was given back.</summary>
    [Fact]
    public async Task A_void_that_did_not_refund_a_players_whole_stake_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.round_player SET stake = stake + 1 WHERE round_id = {played.Refunded!.Id}");
        await CorruptAsync(db, $"UPDATE game.bet SET amount = amount + 1 WHERE round_id = {played.Refunded!.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.RoundPaidEachPlayerItsOutcome, played.Refunded!.Id);
    }

    [Fact]
    public async Task A_round_still_live_long_after_it_should_have_closed_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var stuck = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.MakeDueAsync(stuck.Id, Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.GameKeepsItsSchedule, stuck.Id);
    }

    /// <summary>
    /// A game can also stop BETWEEN two rounds (review P5.6 round 1, M-6): the last one ended — settled or refunded — and
    /// none opens, while a host holds the lease. No round is live, so a check of live rounds has nothing to look at.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_game_whose_last_round_ended_long_ago_and_none_opened_since_is_reported(bool lastWasRefunded)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db, andRefundOne: lastWasRefunded);
        var last = lastWasRefunded ? played.Refunded! : played.Settled;
        await CorruptAsync(db, EndedAnHourAgo(last.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.GameKeepsItsSchedule, last.Id);
    }

    /// <summary>
    /// Closed by its switch (the operator's: docs/THIET-KE-P5.md §4.14): the database opens no round for it, by its own
    /// rule, while a host holds the lease and waits. Not a game standing still — for as long as it is closed: no
    /// VIOLATION. But a pause that somebody forgot must not look healthy (review P5.6 round 4, M4-3): closed for more
    /// than <see cref="LedgerReconciler.ClosedSwitchNotice"/> — a day, here — every run says so, in one line, at
    /// Warning: who closed it, when, why, and how to open it. The run is still clean: nothing is broken.
    /// </summary>
    [Fact]
    public async Task A_game_closed_by_its_switch_is_no_violation_and_closed_for_more_than_an_hour_every_run_says_so_in_a_warning()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TaiXiuClassicGame.GameId, open: false, "the operator", "maintenance", Ct));
        // Closed long ago, too: it is not the grace of a switch just changed that keeps the idle check quiet.
        await CorruptAsync(db, SwitchChangedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);
        var again = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        var notice = Assert.Single(report.Notices);
        Assert.Equal((long?)TaiXiuClassicGame.GameId, notice.Subject);
        Assert.StartsWith("game 100 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.Contains("by the operator, at ", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("(maintenance); it opens no round until it is opened again (game-switch 100 open)", notice.Detail, StringComparison.Ordinal);
        // One line a run, at Warning — beside the run's own "clean" line, not instead of it.
        Assert.Single(again.Notices);
        Assert.Equal(2, log.Records.Count(r => r.Level == LogLevel.Warning && r.Message.Contains(notice.Detail[..40], StringComparison.Ordinal)));
        Assert.DoesNotContain(log.Records, r => r.Level >= LogLevel.Error);
        Assert.Equal(2, log.Records.Count(r => r.Level == LogLevel.Information && r.Message.StartsWith("Reconciliation clean: ", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The notice is for a pause somebody forgot — not for a game that has NEVER had a round (review P5.6 round 5; the
    /// lead's filter on M4-3). A new game gets its switch CLOSED from the migration that brings it (V012), and may wait
    /// days for an operator to open it the first time: P6's card tables will. Two such games here, closed a day ago —
    /// one with nothing but its switch, as its migration leaves it, and Tài Xỉu itself on a database where it has
    /// never opened a round — and no line for either, run after run. (A game that HAS played is told:
    /// <see cref="A_game_closed_by_its_switch_is_no_violation_and_closed_for_more_than_an_hour_every_run_says_so_in_a_warning"/>.)
    /// </summary>
    [Fact]
    public async Task A_game_that_has_never_had_a_round_is_not_told_as_a_pause_somebody_forgot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TaiXiuClassicGame.GameId, open: false, "the operator", "not launched yet", Ct));
        await CorruptAsync(db, SwitchChangedADayAgo);
        await CorruptAsync(
            db,
            "INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note) "
            + "VALUES (201, false, now() - interval '1 day', 'migration V0xx', 'a new game is opened by an operator')");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(report.Notices);
        Assert.DoesNotContain(log.Records, r => r.Level >= LogLevel.Warning);
    }

    /// <summary>
    /// A CARD game's forgotten pause is told like any game's (V013): its rounds are rows of game.card_round, not of
    /// game.round, and the notice looks there too. Game 1 is closed by its migration and has never played: no line,
    /// however long ago that was. Once it HAS had a round — whatever became of it — and is closed again for a day, every
    /// run says so.
    /// </summary>
    [Fact]
    public async Task A_card_game_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string GameOneClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 1 AND NOT open";
        await CorruptAsync(db, GameOneClosedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var neverPlayed = await reconciler.RunAsync(Ct);

        var world = await CardTableWorld.CreateAsync(db);
        var (_, round) = await world.HeldAsync(await world.PlayerAsync(), await world.PlayerAsync());
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(round, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        await world.SwitchAsync(open: false);
        await CorruptAsync(db, GameOneClosedADayAgo);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(neverPlayed.IsClean && played.IsClean, string.Join("; ", neverPlayed.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(neverPlayed.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(1L, notice.Subject);
        Assert.StartsWith("game 1 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.Contains("by the operator, at ", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 1 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

    /// <summary>
    /// Sicbo's forgotten pause is told like any game's (V014): its rounds are rows of game.sicbo_round. Game 407 is closed by
    /// its migration and has never played: no line. Once it has had a round and is closed for a day, every run says so.
    /// </summary>
    [Fact]
    public async Task Sicbo_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string SicboClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 407 AND NOT open";
        await CorruptAsync(db, SicboClosedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var neverPlayed = await reconciler.RunAsync(Ct);

        // A round voided long ago: its money is done, so nothing else of the reconciler has a word to say about it.
        await CorruptAsync(
            db,
            """
            INSERT INTO game.sicbo_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at,
                                          ends_at, closed_at, voided_at, die1, die2, die3, result_key, md5, key_r)
            SELECT 407, 1, 4, 1000, t, t + interval '5 s', t + interval '37 s', t + interval '40 s', t + interval '50 s',
                   t + interval '58 s', t + interval '10 s', t + interval '11 s', 1, 2, 3, k, md5('1-2-3|' || k), '1-2-3'
              FROM (SELECT now() - interval '2 days' AS t, repeat('a', 37) AS k) AS v
            """);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(neverPlayed.IsClean && played.IsClean, string.Join("; ", neverPlayed.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(neverPlayed.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(407L, notice.Subject);
        Assert.StartsWith("game 407 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 407 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

    /// <summary>
    /// Xóc Đĩa's forgotten pause is told like any game's (V023): its rounds are rows of game.xocdia_round, in any of its four
    /// rooms. Game 14 is closed by its migration and has never played: no line. Once it has had a round and is closed for a
    /// day, every run says so.
    /// </summary>
    [Fact]
    public async Task XocDia_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string XocDiaClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 14 AND NOT open";
        await CorruptAsync(db, XocDiaClosedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var neverPlayed = await reconciler.RunAsync(Ct);

        // A round voided long ago, in the second room: its money is done, so nothing else of the reconciler has a word to say.
        await CorruptAsync(
            db,
            """
            INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at,
                                           settles_at, ends_at, closed_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
            SELECT 14, 1, 1, 4, 1000, t, t + interval '3 s', t + interval '23 s', t + interval '25 s', t + interval '30 s',
                   t + interval '33 s', t + interval '10 s', t + interval '11 s', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
              FROM (SELECT now() - interval '2 days' AS t, repeat('a', 32) AS k) AS v
            """);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(neverPlayed.IsClean && played.IsClean, string.Join("; ", neverPlayed.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(neverPlayed.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(14L, notice.Subject);
        Assert.StartsWith("game 14 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 14 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

    /// <summary>
    /// Kỳ Lân's forgotten pause is told like any game's (V290): its rounds are rows of game.qilin_round. Game 508 is closed by its
    /// migration and has never played: no line. Once it has had a round — one refunded before it threw, the qilin still on tile 1 —
    /// and is closed for a day, every run says so.
    /// </summary>
    [Fact]
    public async Task Qilin_closed_by_its_switch_is_told_once_it_has_had_a_round_and_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string QilinClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 508 AND NOT open";
        await CorruptAsync(db, QilinClosedADayAgo);
        var (reconciler, log) = CreateReconciler(db);

        var neverPlayed = await reconciler.RunAsync(Ct);

        // A round refunded long ago, before it threw: its money is done, so nothing else of the reconciler has a word to say about it.
        await CorruptAsync(
            db,
            """
            INSERT INTO game.qilin_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, closed_at,
                                          voided_at, start_position)
            SELECT 508, 1, 4, 1000, 100000000, t, t + interval '28 s', t + interval '41.5 s', t + interval '47.5 s', t + interval '10 s',
                   t + interval '11 s', 1
              FROM (SELECT now() - interval '2 days' AS t) AS v
            """);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(neverPlayed.IsClean && played.IsClean, string.Join("; ", neverPlayed.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(neverPlayed.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(508L, notice.Subject);
        Assert.StartsWith("game 508 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 508 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

    /// <summary>
    /// A live game's forgotten pause is told like any game's (V356): its rounds are rows of game.live_bet_round — never of the
    /// Dealer mirror game.live_round, which the feed fills whatever the switch says. Game 305 is closed by its migration and the
    /// mirror holds a Dealer round: no line. Once it has had a round of ours — one refunded long ago — and is closed for a day,
    /// every run says so.
    /// </summary>
    [Fact]
    public async Task A_live_game_closed_by_its_switch_is_told_once_it_has_had_a_round_of_ours_and_not_for_the_dealers()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const string LiveClosedADayAgo = "UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = 305 AND NOT open";
        await CorruptAsync(db, LiveClosedADayAgo);
        await CorruptAsync(
            db,
            """
            INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, first_seen_at,
                                         result_raw, result_at, result_recorded_at)
            SELECT 305, 1, 2, t, t + interval '30 s', 30, t, '345', t + interval '50 s', t + interval '50 s'
              FROM (SELECT now() - interval '2 days' AS t) AS v
            """);
        var (reconciler, log) = CreateReconciler(db);

        var dealerOnly = await reconciler.RunAsync(Ct);

        // A round of ours refunded long ago (no Dealer result in time): its money is done, nothing else has a word to say about it.
        await CorruptAsync(
            db,
            """
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, voided_at, void_reason)
            SELECT 305, 1, 4, t, t + interval '27 s', t + interval '30 s', t + interval '27 s', t + interval '11 min', 1
              FROM (SELECT now() - interval '2 days' AS t) AS v
            """);
        var played = await reconciler.RunAsync(Ct);

        Assert.True(dealerOnly.IsClean && played.IsClean, string.Join("; ", dealerOnly.Violations.Concat(played.Violations).Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(dealerOnly.Notices);
        var notice = Assert.Single(played.Notices);
        Assert.Equal(305L, notice.Subject);
        Assert.StartsWith("game 305 has been closed by its switch for 1 day", notice.Detail, StringComparison.Ordinal);
        Assert.EndsWith("; it opens no round until it is opened again (game-switch 305 open)", notice.Detail, StringComparison.Ordinal);
        Assert.Single(log.Records, r => r.Level == LogLevel.Warning);
    }

    /// <summary>
    /// "Has had a round" is asked of the five tables of rounds there are: game.round, the card tables' game.card_round
    /// (V013), Sicbo's game.sicbo_round (V014), Bầu Cua's game.baucua_round (V021) and Xóc Đĩa's game.xocdia_round (V023).
    /// The day a migration brings a sixth, the notice must look there as well, or a game that HAS played
    /// is never told when its pause is forgotten: silently. This goes red that day: add the table to the notice's
    /// statement (GameSwitchesReconciliation.ClosedSwitchSql), a test of that game's notice beside the ones above, and its name
    /// here.
    /// </summary>
    [Fact]
    public async Task The_notice_of_a_closed_game_knows_every_table_that_holds_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var tables = new List<string>();
        await using (var command = db.Admin.CreateCommand(
            """
            SELECT c.table_name::text
              FROM information_schema.columns AS c
             WHERE c.table_schema = 'game' AND c.column_name = 'game_id' AND c.table_name LIKE '%round'
             ORDER BY c.table_name
            """))
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        // game.live_round (V352) is the live games' upstream Dealer MIRROR, not rounds of ours — it is a %round table, so
        // it is listed here, but it is deliberately NOT in GameSwitchesReconciliation.ClosedSwitchSql (a closed switch holds none of
        // OUR money in it). Pha C's money table game.live_bet_round (V356) is in BOTH this list and that statement.
        // game.taixiu_md5_round (V581) is Tài Xỉu MD5's commitment beside each of its rounds in game.round, which the statement
        // already reads: a game that has played has its rounds there, so the commitment table is listed here only.
        Assert.Equal(["aviator_round", "baccarat_round", "baucua_round", "blackjack_round", "card_round", "chan_round", "coup_round", "keno_round", "keno_twenty_of_eighty_round", "live_bet_round", "live_round", "qilin_round", "rongho_round", "roulette_round", "round", "sicbo_round", "sunrong_round", "taixiu_md5_round", "xeng_round", "xidach_round", "xocdia_round"], tables);
    }

    /// <summary>A pause that is still young is not told: an hour is what an operator was given before anyone is reminded.</summary>
    [Fact]
    public async Task A_game_closed_for_less_than_an_hour_is_told_by_no_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TaiXiuClassicGame.GameId, open: false, "the operator", "maintenance", Ct));
        await CorruptAsync(db, $"UPDATE game.game_switch SET changed_at = now() - interval '30 minutes' WHERE game_id = {TaiXiuClassicGame.GameId}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Empty(report.Notices);
        Assert.DoesNotContain(log.Records, r => r.Level >= LogLevel.Warning);
    }

    /// <summary>
    /// A game that has a lease row and NO switch row (M4-3): a migration that did not bring the row, a row deleted by
    /// hand. It opens no round, its driver says so once a start, and <c>game-switch</c> cannot give it one — nothing
    /// periodic said it. A violation, at once: only a migration ends it.
    /// </summary>
    [Fact]
    public async Task A_game_with_a_lease_and_no_switch_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayAsync(db);
        await CorruptAsync(db, $"DELETE FROM game.game_switch WHERE game_id = {TaiXiuClassicGame.GameId}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var violation = Assert.Single(report.Violations);
        Assert.Equal((ReconciliationCheck.GameHasItsSwitch, (long?)TaiXiuClassicGame.GameId), (violation.Check, violation.Subject));
        Assert.Equal(
            "game 100 has a lease (game.lease) and no switch (game.game_switch): it opens no round, and game-switch cannot give it one — "
            + "a game gets its switch from the migration that brings it",
            violation.Detail);
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
        Assert.Empty(report.Notices);
    }

    /// <summary>
    /// Opened again, the game is given the grace — its driver has its round within a second, and a reconciliation that
    /// falls in that second reports nothing — and once the grace is over a game that STILL has no round is reported
    /// again: the switch silences the check only while it is closed.
    /// </summary>
    [Fact]
    public async Task A_game_opened_again_is_given_the_grace_and_reported_again_if_it_still_has_no_round_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(TaiXiuClassicGame.GameId, open: false, "the operator", "maintenance", Ct));
        Assert.NotNull(await switches.SetAsync(TaiXiuClassicGame.GameId, open: true, "the operator", null, Ct));
        var (reconciler, log) = CreateReconciler(db);

        var justOpened = await reconciler.RunAsync(Ct);
        await CorruptAsync(db, SwitchChangedADayAgo);
        var later = await reconciler.RunAsync(Ct);

        Assert.True(justOpened.IsClean, string.Join("; ", justOpened.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        AssertOnly(later, log, ReconciliationCheck.GameKeepsItsSchedule, played.Refunded.Id);
    }

    /// <summary>
    /// A LIVE round past its schedule is reported whatever the switch says: closing a game stops no round in progress,
    /// so a round that does not end under a closed switch is as stuck as any.
    /// </summary>
    [Fact]
    public async Task A_round_stuck_live_is_reported_under_a_closed_switch_too()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var stuck = await played.World.OpenAsync(played.Lease, Ct);
        await played.World.MakeDueAsync(stuck.Id, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(TaiXiuClassicGame.GameId, open: false, "the operator", null, Ct));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.GameKeepsItsSchedule, stuck.Id);
    }

    /// <summary>Stopped on purpose — nobody holds the lease (it lapsed with the last host): not a game standing still.</summary>
    [Fact]
    public async Task A_game_that_no_host_drives_is_not_reported_for_having_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        await CorruptAsync(db, $"UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {TaiXiuClassicGame.GameId}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// A host that only just took the lease has not had its turn yet (review P5.6 round 2, M2-S3). After a stop longer than
    /// the paying time and the grace the newest round ended long ago and none is open; the first host back holds the lease
    /// from the instant it takes it, two round trips before it opens its first round. A reconciliation that fell in
    /// between reported a game standing still. The holder is given the grace from when it TOOK the lease.
    /// </summary>
    /// <remarks>
    /// The acquisition is stamped an hour ahead, not "now": the answer then cannot come to depend on how long this test
    /// takes to get from the stamp to the reconciler's snapshot.
    /// </remarks>
    [Fact]
    public async Task A_game_whose_host_has_only_just_taken_the_lease_is_not_reported_for_having_no_round_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        await CorruptAsync(db, $"UPDATE game.lease SET acquired_at = now() + interval '1 hour' WHERE game_id = {TaiXiuClassicGame.GameId}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>Only the NEWEST round says where the game is: old rounds ended long ago in every game that goes on.</summary>
    [Fact]
    public async Task A_game_that_went_on_is_not_reported_for_its_old_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, EndedAnHourAgo(played.Settled.Id));
        await CorruptAsync(db, EndedAnHourAgo(played.Refunded!.Id));
        await played.World.OpenAsync(played.Lease, Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// Between two rounds a game is given the last round's PAYING TIME before it is called standing still — the round's
    /// own, whatever it is: here an hour, and the round ended ten minutes ago. With the paying time left out, ten minutes
    /// are far past the grace, and the game would be reported.
    /// </summary>
    [Fact]
    public async Task A_game_between_two_rounds_is_given_the_last_rounds_paying_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.round SET pay_ms = 3600000 WHERE id = {played.Refunded!.Id}");
        await CorruptAsync(db, Ended(played.Refunded!.Id, TimeSpan.FromMinutes(10)));
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// ...and the GRACE on top of it: a second past its paying time a game is not yet reported. With the grace left out
    /// it would be.
    /// </summary>
    /// <remarks>
    /// The round's end is stamped from the database's own clock, a second past the paying time. The answer would change
    /// only if 59 s passed between that stamp and the reconciler's snapshot, two statements later: the widest window a
    /// grace of one minute leaves a test of it. (The form before left eight seconds, counted from the round's real end —
    /// review P5.6 round 2, M2-7.)
    /// </remarks>
    [Fact]
    public async Task A_game_a_moment_past_the_last_rounds_paying_time_is_given_the_grace()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(
            db,
            $"UPDATE game.round SET voided_at = clock_timestamp() - pay_ms * interval '1 millisecond' - interval '1 second' WHERE id = {played.Refunded!.Id}");
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static string EndedAnHourAgo(long roundId) => Ended(roundId, TimeSpan.FromHours(1));

    /// <summary>
    /// The game's switch as one that has been what it is for a long time: the check of a game with no round gives a
    /// switch that just changed a grace, as it gives a lease just taken.
    /// </summary>
    private static string SwitchChangedADayAgo =>
        $"UPDATE game.game_switch SET changed_at = now() - interval '1 day' WHERE game_id = {TaiXiuClassicGame.GameId}";

    /// <summary>Moves the end of a settled or refunded round back in time, whichever of the two stamps it has.</summary>
    private static string Ended(long roundId, TimeSpan ago) => string.Create(
        CultureInfo.InvariantCulture,
        $"""
        UPDATE game.round
           SET settled_at = settled_at - interval '{ago.TotalSeconds:0} seconds', voided_at = voided_at - interval '{ago.TotalSeconds:0} seconds'
         WHERE id = {roundId}
        """);

    private sealed record Played(TaiXiuWorld World, TaiXiuLease Lease, TestPlayer Tai, TestPlayer Xiu, RoundRecord Settled, RoundRecord? Refunded);

    /// <summary>
    /// A settled round with a winner, a loser and rake, then a refunded one: what every check reads. Its lease was taken
    /// an hour ago (<see cref="TaiXiuWorld.MakeDueAsync"/> moves the acquisition back with the round): a host that has
    /// been driving, given no newcomer's grace before it is said to stand still.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db, bool andRefundOne = true)
    {
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // The game has been open for a long time (its migration made the row moments ago): what these tests corrupt is
        // judged with no grace of the switch's in the way — MakeDueAsync does the same for the lease's.
        await CorruptAsync(db, SwitchChangedADayAgo);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(settled.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)), Ct);
        await world.MakeDueAsync(settled.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));
        if (!andRefundOne)
        {
            return new Played(world, lease, tai, xiu, settled, null);
        }

        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(refunded.Id, TaiXiuWorld.Bet(xiu, Side.Xiu, 1_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        return new Played(world, lease, tai, xiu, settled, refunded);
    }

    /// <summary>
    /// A round closed and not yet settled — Tài 5,000 against Xỉu 3,000, Tài wins — put back on its schedule, so that it
    /// is not also reported as a game standing still (<see cref="TaiXiuWorld.MakeDueAsync"/> moved it an hour back).
    /// </summary>
    /// <param name="taiBets">Tài's bets, in order: 5,000 in one unless given.</param>
    private static async Task<Closed> CloseAsync(TestDatabase db, params long[] taiBets)
    {
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        BetRequest[] bets = [.. (taiBets is [] ? [5_000] : taiBets).Select(amount => TaiXiuWorld.Bet(tai, Side.Tai, amount)), TaiXiuWorld.Bet(xiu, Side.Xiu, 3_000)];
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bets), Ct);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        await CorruptAsync(
            db,
            $"UPDATE game.round SET opens_at = opens_at + interval '1 hour', closes_at = closes_at + interval '1 hour' WHERE id = {round.Id}");
        return new Closed(world, lease, tai, xiu, round);
    }

    private sealed record Closed(TaiXiuWorld World, TaiXiuLease Lease, TestPlayer Tai, TestPlayer Xiu, RoundRecord Round);

    /// <summary>The refunds stored on a player's bets of a round, in the order the bets were placed.</summary>
    private static async Task<long[]> RefundsAsync(TestDatabase db, long roundId, long playerId)
    {
        await using var command = db.Admin.CreateCommand($"SELECT refund FROM game.bet WHERE round_id = {roundId} AND player_id = {playerId} ORDER BY id");
        var refunds = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            refunds.Add(reader.GetInt64(0));
        }

        return [.. refunds];
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql, int rows = 1)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(rows, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    /// <summary>Exactly these checks, each once and each about this round: all that one rewritten row breaks, and nothing else.</summary>
    private static void AssertExactly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long roundId, params ReconciliationCheck[] checks)
    {
        Assert.Equal(
            checks.Select(c => $"{c} {roundId}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        Assert.All(
            report.Violations,
            violation => Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal)));
    }
}
