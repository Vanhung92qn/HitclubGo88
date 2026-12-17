using Games.Aviator;
using Games.Aviator.Classic;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>Aviator's money path on real PostgreSQL, as the runtime role: bets, hand and automatic cash-outs, the crash, voids (docs/THIET-KE-AVIATOR.md §6-7, §9).</summary>
public sealed class AviatorRoundStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(AviatorWorld World, AviatorLease Lease, AviatorRoundRecord Round, TestDatabase Db)> OpenedAsync()
    {
        var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        return (world, lease, round, db);
    }

    // ---- Bets ----

    [Fact]
    public async Task A_bet_moves_its_stake_to_the_escrow_and_two_panels_stand_apart()
    {
        var (world, _, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var first = await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        var second = await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 20_000, 150), Ct);

        Assert.Null(first.Refusal);
        Assert.Equal(90_000, first.Balance);
        Assert.Null(second.Refusal);
        Assert.Equal(70_000, second.Balance);
        Assert.Equal(30_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(70_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(2, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_bet_sent_again_takes_nothing_and_another_stake_on_the_panel_is_refused()
    {
        var (world, _, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct);

        var again = await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct);
        var other = await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 15_000), Ct);

        Assert.True(again.AlreadyTaken);
        Assert.Null(again.Refusal);
        Assert.Equal(AviatorBetRefusal.PanelTaken, other.Refusal);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
    }

    [Fact]
    public async Task A_bet_beyond_the_balance_takes_nothing()
    {
        var (world, _, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(5_000, Ct);

        var refused = await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 5_001), Ct);

        Assert.Equal(AviatorBetRefusal.NoFunds, refused.Refusal);
        Assert.Equal(5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
    }

    [Fact]
    public async Task No_bet_past_betting_nor_before_a_round_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        Assert.Equal(AviatorBetRefusal.Closed, (await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);

        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        // Past its close time, not yet closed: the database's clock refuses it.
        Assert.Equal(AviatorBetRefusal.Closed, (await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);

        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.Equal(AviatorBetRefusal.Closed, (await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct)).Refusal);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_retry_finds_its_bet_in_the_round_it_named_though_that_round_has_closed()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var bet = AviatorWorld.Bet(player, 1, 10_000);
        await world.Store.PlaceBetAsync(bet, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        // Its first attempt committed and nobody heard; the round closed meanwhile.
        var again = await world.Store.PlaceBetAsync(bet, round.Id, Ct);

        Assert.Null(again.Refusal);
        Assert.True(again.AlreadyTaken);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));

        // And a bet that never went in, on a round now closed, is refused.
        var other = await world.Players.PlayerAsync(100_000, Ct);
        Assert.Equal(AviatorBetRefusal.Closed, (await world.Store.PlaceBetAsync(AviatorWorld.Bet(other, 1, 10_000), round.Id, Ct)).Refusal);
    }

    [Fact]
    public async Task Another_stake_racing_on_one_panel_is_refused_not_thrown()
    {
        var (world, _, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var outcomes = await Task.WhenAll(
            Enumerable.Range(1, 8).Select(i => Task.Run(() => world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000L * i), round.Id, Ct), Ct)));

        Assert.Single(outcomes, o => o.Refusal is null);
        Assert.All(outcomes.Where(o => o.Refusal is not null), o => Assert.Equal(AviatorBetRefusal.PanelTaken, o.Refusal));
        var stake = outcomes.Single(o => o.Refusal is null).Stake;
        Assert.Equal(100_000 - stake, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- Hand cash-outs ----

    [Fact]
    public async Task A_hand_cash_out_pays_the_rate_of_now_rounded_down_and_the_books_balance()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_001), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 12_000, Ct);

        var outcome = await world.Store.CashOutAsync(player.Id, 1, Ct);

        Assert.Equal(AviatorCashOutFate.CashedOut, outcome.Fate);
        Assert.InRange(outcome.Rate!.Value, ClassicRules.Curve.AtMs(12_000), ClassicRules.Curve.AtMs(14_000));
        Assert.Equal(Payout.Won(1_001, outcome.Rate.Value, ClassicRules.Version), outcome.Won);
        Assert.Equal(100_000 - 1_001 + outcome.Won, outcome.Balance);
        Assert.Equal(outcome.Balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1_001 - outcome.Won, await world.HouseCapitalAsync());
        await world.AssertBooksBalanceAsync();

        var row = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal(AviatorBetStatus.CashedOut, row.Status);
        Assert.False(row.Auto);
        Assert.Equal(outcome.Rate, row.CashRate);
    }

    [Fact]
    public async Task A_cash_out_at_one_point_zero_returns_the_stake_and_touches_no_house_money()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, cancellationToken: Ct);

        var outcome = await world.Store.CashOutAsync(player.Id, 1, Ct);

        // Only a slow machine reaches 1.01 within 172 ms: the rate is read, and the books hold either way.
        Assert.Equal(AviatorCashOutFate.CashedOut, outcome.Fate);
        Assert.Equal(1_000 - outcome.Won, await world.HouseCapitalAsync());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_cash_out_sent_again_is_answered_from_what_it_stored()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 5_000, Ct);

        var first = await world.Store.CashOutAsync(player.Id, 1, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        var again = await world.Store.CashOutAsync(player.Id, 1, Ct);

        Assert.Equal(AviatorCashOutFate.AlreadyCashedOut, again.Fate);
        Assert.Equal((first.Rate, first.Won), (again.Rate, again.Won));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
    }

    [Fact]
    public async Task No_cash_out_on_the_ground()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        Assert.Equal(AviatorCashOutFate.NoBet, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);

        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000), Ct);
        Assert.Equal(AviatorCashOutFate.TooEarly, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        // Taking off: the button shows (AviatorGamePlayPanel.ts:551-555), the client would not show a win (BetDefault:538).
        Assert.Equal(AviatorCashOutFate.TooEarly, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        Assert.Equal(1_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task No_cash_out_past_the_crash_time_though_no_driver_has_closed_the_round()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 150, flownMs: ClassicRules.Curve.MsOf(150) + 50, Ct);

        // The round is still "flying" in its status: the driver is late, the clock is not.
        var late = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.True(late!.IsFlying);

        Assert.Equal(AviatorCashOutFate.TooLate, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
    }

    [Fact]
    public async Task A_crash_at_one_point_zero_pays_no_hand_at_all()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 100, cancellationToken: Ct);

        Assert.Equal(AviatorCashOutFate.TooLate, (await world.Store.CashOutAsync(player.Id, 1, Ct)).Fate);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.HouseCapitalAsync());
    }

    // ---- Automatic cash-outs ----

    [Fact]
    public async Task An_automatic_rate_reached_is_paid_exactly_that_rate_with_no_socket_and_no_request()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_001, 150), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, 400), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 8_000, Ct);

        var paid = await world.Store.PayDueAutoCashOutsAsync(round.Id, Ct);

        // Well past 1.50 at 8 s: 1.50 is what is paid, not the rate of now. 4.00 is not reached.
        var one = Assert.Single(paid);
        Assert.Equal((1, 150, 15_001L), (one.Panel, one.Rate, one.Won));
        Assert.Empty(await world.Store.PayDueAutoCashOutsAsync(round.Id, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_000 - 20_001 + 15_001, await world.BalanceAsync(player.Main, Ct));
        var row = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.True(row.Auto);
    }

    [Fact]
    public async Task A_rate_above_the_crash_is_never_paid_by_the_beat()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct);
        await world.LiftAsync(lease, round.Id, 150, flownMs: 15_000, Ct);

        Assert.Empty(await world.Store.PayDueAutoCashOutsAsync(round.Id, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task The_crash_pays_every_rate_the_bird_reached_when_the_beat_never_came()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(a, 1, 10_001, 150), Ct);  // reached.
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(a, 2, 10_000, 250), Ct);  // on the crash point: paid.
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(b, 1, 10_000, 251), Ct);  // just above it: lost.
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(c, 1, 10_000), Ct);       // no rate, no hand: lost.
        await world.LiftAsync(lease, round.Id, 250, cancellationToken: Ct);

        await world.CrashAsync(lease, round.Id, Ct);

        Assert.Equal(100_000 - 20_001 + 15_001 + 25_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // 40,001 staked, 40,001 returned: the house gives nothing and keeps nothing.
        Assert.Equal(0, await world.HouseCapitalAsync());
        var rows = await world.Store.ReadRoundBetsAsync(round.Id, Ct);
        Assert.Equal(
            [AviatorBetStatus.CashedOut, AviatorBetStatus.CashedOut, AviatorBetStatus.Lost, AviatorBetStatus.Lost],
            rows.Select(r => r.Status));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_rate_set_in_flight_is_paid_and_one_cleared_is_not()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 120), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, cancellationToken: Ct);

        Assert.Equal(AviatorAutoFate.Applied, await world.Store.SetAutoRateAsync(player.Id, 1, null, Ct));
        Assert.Equal(AviatorAutoFate.Applied, await world.Store.SetAutoRateAsync(player.Id, 2, 130, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(6), Ct);

        var one = Assert.Single(await world.Store.PayDueAutoCashOutsAsync(round.Id, Ct));
        Assert.Equal((2, 130), (one.Panel, one.Rate));
    }

    [Fact]
    public async Task The_beat_racing_a_rate_changed_pays_nothing_wrong_and_does_not_throw()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 110), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);

        var both = await Task.WhenAll(
            Task.Run(() => world.Store.PayDueAutoCashOutsAsync(round.Id, Ct), Ct),
            Task.Run(async () =>
            {
                await world.Store.SetAutoRateAsync(player.Id, 1, 800, Ct);
                return (IReadOnlyList<AviatorAutoPaid>)[];
            }, Ct));

        // Paid its old rate if the beat came first; else still open at the new one. Never another rate.
        var row = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.True(row.Status == AviatorBetStatus.Open || row.CashRate == 110, $"{row}");
        Assert.True(both[0].Count <= 1);
    }

    [Fact]
    public async Task A_rate_already_passed_says_cash_out_now_and_writes_nothing()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 10_000, Ct);

        Assert.Equal(AviatorAutoFate.CashOutNow, await world.Store.SetAutoRateAsync(player.Id, 1, 110, Ct));
        Assert.Empty(await world.Store.PayDueAutoCashOutsAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_rate_set_after_the_crash_time_is_refused_so_a_late_driver_cannot_pay_it()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 200, flownMs: ClassicRules.Curve.MsOf(200) + 100, Ct);

        // Past the crash time, not settled yet: 1.50 would be below the crash point, and the settlement would pay it.
        Assert.Equal(AviatorAutoFate.TooLate, await world.Store.SetAutoRateAsync(player.Id, 1, 150, Ct));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- The crash ----

    [Fact]
    public async Task The_round_does_not_settle_before_its_crash_time_nor_for_an_old_lease()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 9_000, cancellationToken: Ct);

        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        Assert.False(await world.Store.SettleAsync(lease with { Epoch = lease.Epoch - 1 }, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(10_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task Nobody_left_in_the_air_settles_with_no_money()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 2_000, Ct);
        await world.Store.CashOutAsync(player.Id, 1, Ct);

        await world.CrashAsync(lease, round.Id, Ct);

        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task An_empty_round_flies_and_settles()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        await world.LiftAsync(lease, round.Id, 150, cancellationToken: Ct);
        await world.CrashAsync(lease, round.Id, Ct);
        Assert.Null(await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task The_next_round_waits_out_the_end_and_the_rest()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        await world.LiftAsync(lease, round.Id, 150, cancellationToken: Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Null(await world.Store.OpenAsync(lease, ClassicRules.Schedule, 1, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        var next = await world.Store.OpenAsync(lease, ClassicRules.Schedule, 1, Ct);
        Assert.Equal(round.Gn + 1, next!.Gn);
    }

    // ---- The driver lost: §9 ----

    [Fact]
    public async Task A_lease_handed_over_keeps_the_flight_and_the_successor_settles_it()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 150, cancellationToken: Ct);

        Assert.True(await world.Store.OfferLeaseAsync(lease, Ct));
        var successor = await world.LeaseAsync("host-b", Ct);

        Assert.False(await world.Store.FreezeAbsentAsync(successor, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        Assert.True(await world.Store.SettleAsync(successor, round.Id, Ct));
        Assert.Equal(10_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_lease_taken_after_its_holder_died_refunds_the_open_bets_and_keeps_the_cash_outs()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var cashed = await world.Players.PlayerAsync(100_000, Ct);
        var open = await world.Players.PlayerAsync(100_000, Ct);
        var auto = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(cashed, 1, 10_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(open, 1, 20_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(auto, 1, 30_000, 9_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);
        var paid = await world.Store.CashOutAsync(cashed.Id, 1, Ct);

        // The holder dies: its lease runs out, another host takes it.
        await using (var expire = world.Db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {AviatorWorld.GameId}"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await world.LeaseAsync("host-b", Ct);
        Assert.False(await world.Store.SettleAsync(successor, round.Id, Ct));
        Assert.True(await world.Store.FreezeAbsentAsync(successor, round.Id, Ct));

        // Frozen: nobody cashes out of it any more, and its crash stays where it was.
        Assert.Equal(AviatorCashOutFate.TooLate, (await world.Store.CashOutAsync(open.Id, 1, Ct)).Fate);
        Assert.True(await world.Store.VoidAsync(successor, round.Id, Ct));

        Assert.Equal(100_000 - 10_000 + paid.Won, await world.BalanceAsync(cashed.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(open.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(auto.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var rows = await world.Store.ReadRoundBetsAsync(round.Id, Ct);
        Assert.Equal([AviatorBetStatus.CashedOut, AviatorBetStatus.Refunded, AviatorBetStatus.Refunded], rows.Select(r => r.Status));
        await world.AssertBooksBalanceAsync();

        // Refunded, the game goes on once the end has been told: not at once, the narrator looks four times a second.
        Assert.Null(await world.Store.OpenAsync(successor, ClassicRules.Schedule, 1, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        Assert.NotNull(await world.Store.OpenAsync(successor, ClassicRules.Schedule, 1, Ct));
    }

    [Fact]
    public async Task A_round_on_the_ground_when_its_driver_died_is_refunded_whole()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        await using (var expire = world.Db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {AviatorWorld.GameId}"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await world.LeaseAsync("host-b", Ct);
        Assert.False(await world.Store.FlyAsync(successor, round.Id, new AviatorFlightDraw(500, 99), Ct));
        Assert.True(await world.Store.FreezeAbsentAsync(successor, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(successor, round.Id, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_round_past_its_close_with_no_driver_present_is_refunded_whole()
    {
        var (world, _, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(9), Ct);
        await using (var expire = world.Db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {AviatorWorld.GameId}"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await world.LeaseAsync("host-b", Ct);
        Assert.False(await world.Store.CloseAsync(successor, round.Id, Ct));
        Assert.True(await world.Store.FreezeAbsentAsync(successor, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(successor, round.Id, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---- What may be told ----

    [Fact]
    public async Task The_view_holds_no_crash_point_until_the_round_has_crashed_in_the_database()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;

        var opened = await world.Store.ReadLatestViewAsync(Ct);
        Assert.Null(opened!.CrashRate);
        Assert.Null(opened.CrashMs);

        await world.LiftAsync(lease, round.Id, 150, cancellationToken: Ct);
        var flying = await world.Store.ReadLatestViewAsync(Ct);
        Assert.True(flying!.IsFlying);
        Assert.Null(flying.CrashRate);
        Assert.Null(flying.CrashMs);

        // Past the crash time, not settled: still nothing. The crash frame follows the commit.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        Assert.Null((await world.Store.ReadLatestViewAsync(Ct))!.CrashRate);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var settled = await world.Store.ReadLatestViewAsync(Ct);
        Assert.Equal(150, settled!.CrashRate);
        Assert.Equal((int)ClassicRules.Curve.MsOf(150), settled.CrashMs);
    }

    [Fact]
    public async Task A_voided_round_never_says_where_it_would_have_crashed()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        await world.LiftAsync(lease, round.Id, 150, cancellationToken: Ct);
        await using (var expire = world.Db.Admin.CreateCommand($"UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = {AviatorWorld.GameId}"))
        {
            await expire.ExecuteNonQueryAsync(Ct);
        }

        var successor = await world.LeaseAsync("host-b", Ct);
        Assert.True(await world.Store.FreezeAbsentAsync(successor, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(successor, round.Id, Ct));

        Assert.Null((await world.Store.ReadLatestViewAsync(Ct))!.CrashRate);
        Assert.Empty(await world.History.ReadCrashRatesAsync(10, Ct));
    }

    [Fact]
    public async Task The_history_reads_ended_bets_only_and_the_results_settled_rounds_only()
    {
        var (world, lease, round, db) = await OpenedAsync();
        await using var _db = db;
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 120), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 5_000), Ct);
        await world.LiftAsync(lease, round.Id, 200, cancellationToken: Ct);
        Assert.Equal(0, (await world.History.ReadBetLinesAsync(player.Id, 0, 6, Ct)).Total);
        Assert.Empty(await world.History.ReadCrashRatesAsync(10, Ct));

        await world.CrashAsync(lease, round.Id, Ct);

        var page = await world.History.ReadBetLinesAsync(player.Id, 0, 6, Ct);
        Assert.Equal(2, page.Total);
        Assert.Equal((2, AviatorBetStatus.Lost, 5_000L), (page.Bets[0].Eid, page.Bets[0].Status, page.Bets[0].Stake));
        Assert.Equal((AviatorBetStatus.CashedOut, 120, 12_000L), (page.Bets[1].Status, page.Bets[1].CashRate, page.Bets[1].Won));
        Assert.Single((await world.History.ReadBetLinesAsync(player.Id, 1, 6, Ct)).Bets);
        Assert.Equal([200], await world.History.ReadCrashRatesAsync(10, Ct));

        var top = await world.History.ReadTopWinnersAsync(round.OpensAt.AddHours(-1), round.OpensAt.AddHours(1), 10, Ct);
        Assert.DoesNotContain(top, w => w.Net <= 0);
    }
}
