using Games.XiDach;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// The admin's levers on the dealer's cards, in the store and the database (docs/THIET-KE-XI-HOANG-GIA.md §18, the owner's Q22): a table's
/// set result taken by its next deal — the dealer's two first cards — and played by that round's plan — its draws —, auto-lose at the plan,
/// and every way a lever must fail closed. The players' cards come from a <see cref="ScriptedDeck"/> at the deal, as without a lever; the
/// dealer's turn is drawn by a fair seeded source, since a steered deal's cards are no script's.
/// </summary>
public sealed class XiDachSteeringTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_ngu_linh_deals_the_dealer_low_draws_it_five_cards_and_the_round_pays_and_reconciles_by_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var b = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000), DealerPair(1_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, Command(), MainBet(20_000)));
        var order = await world.SetResultAsync(table, HandKind.FiveCards, null, pair: false, Ct);

        // A K♥ 7♦ (17) · B 9♥ 9♦ (18); the dealer's fair two would be Q♦ K♦ — the set result deals it two others.
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "9C", "QR", "7R", "9R", "KR"), Ct));
        var dealt = await world.RoundAsync(round, Ct);
        Assert.True(dealt.Steered);
        Assert.NotEqual(["QR", "KR"], dealt.DealerCards.Select(c => c.Code));
        Assert.False(Showdown.IsPair(dealt.DealerCards) || Hand.Of(dealt.DealerCards).IsNatural);
        Assert.Equal(["KC", "7R"], dealt.Hands.Single(h => h.Key.PlayerId == a.Id).Cards.Select(c => c.Code));
        Assert.Equal(((short)2, (long?)round, (bool?)null, (string?)null), await world.SetResultRowAsync(order!.Value, Ct));

        await PlanFairlyAsync(world, lease, round);
        var laid = await world.RoundAsync(round, Ct);
        Assert.Equal(HandKind.FiveCards, Hand.Of(laid.DealerCards).Kind);
        Assert.True(laid.Steered);
        Assert.NotNull(laid.Plan());
        Assert.Equal(((short)2, (long?)round, (bool?)true, (string?)null), await world.SetResultRowAsync(order.Value, Ct));

        await world.SettleAsync(lease, round, Ct);

        // A Ngũ Linh takes every other open hand twice; the dealer's pair bet loses.
        Assert.Equal(1_000_000 - 21_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1_000_000 - 40_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task A_set_xi_bang_is_dealt_at_once_reached_at_the_deal_and_every_hand_of_a_solo_table_loses_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var (player, table) = await world.SoloAsync(1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, Command(), MainBet(10_000, hand: 0), MainBet(10_000, hand: 1)));
        var order = await world.SetResultAsync(table, HandKind.DoubleAces, null, pair: true, Ct);

        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("2C", "MB", "9H", "3R", "9R", "7C"), Ct));
        var dealt = await world.RoundAsync(round, Ct);
        Assert.Equal(HandKind.DoubleAces, Hand.Of(dealt.DealerCards).Kind);
        Assert.True(dealt.Steered);
        Assert.Null(dealt.TurnHand);
        Assert.All(dealt.Hands, hand => Assert.Equal(2, hand.DealerCount));
        Assert.Equal(((short)2, (long?)round, (bool?)true, (string?)null), await world.SetResultRowAsync(order!.Value, Ct));

        await PlanFairlyAsync(world, lease, round);
        await world.SettleAsync(lease, round, Ct);
        Assert.Equal(1_000_000 - 40_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task A_set_twenty_one_at_a_solo_table_is_drawn_to_by_the_dealer_s_own_plan()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var (player, table) = await world.SoloAsync(1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, player, Command(), MainBet(10_000)));
        var order = await world.SetResultAsync(table, HandKind.Point, 21, pair: false, Ct);

        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("2C", "9H", "3R", "7C"), Ct));
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, player.Id, Command(), Ct));

        await PlanFairlyAsync(world, lease, round);
        var laid = await world.RoundAsync(round, Ct);
        Assert.Equal((HandKind.Point, 21), (Hand.Of(laid.DealerCards).Kind, Hand.Of(laid.DealerCards).Total));
        Assert.True(laid.DealerCards.Count >= 3);
        Assert.NotNull(laid.Plan());
        Assert.Equal(((short)2, (long?)round, (bool?)true, (string?)null), await world.SetResultRowAsync(order!.Value, Ct));

        // The middle stood at 5: under age, it loses once whatever the dealer does.
        await world.SettleAsync(lease, round, Ct);
        Assert.Equal(990_000, await world.BalanceAsync(player.Main, Ct));
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task Fifteen_with_a_two_card_hand_left_is_not_reached_and_the_dealer_draws_on_fairly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        var order = await world.SetResultAsync(table, HandKind.Point, 15, pair: false, Ct);

        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
        var dealt = await world.RoundAsync(round, Ct);
        Assert.Equal(15, Hand.Of(dealt.DealerCards).Total);

        // A stands on two cards: a dealer of 15 must draw on (§4.4), so 15 cannot hold — the plan says why, and the dealer's draws are fair.
        await PlanFairlyAsync(world, lease, round);
        var laid = await world.RoundAsync(round, Ct);
        Assert.True(laid.DealerCards.Count > 2);
        Assert.True(laid.Steered);
        var (status, applied, reached, reason) = await world.SetResultRowAsync(order!.Value, Ct);
        Assert.Equal(((short)2, (long?)round, (bool?)false), (status, applied, reached));
        Assert.StartsWith("Còn tụ 2 lá", reason, StringComparison.Ordinal);

        await world.SettleAsync(lease, round, Ct);
        await AssertReconciledAsync(db);
    }

    [Fact]
    public async Task Auto_lose_at_full_strength_draws_what_leaves_the_house_the_most_and_none_draws_at_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        await ExecuteAsync(db, "INSERT INTO game.result_control (game_id, updated_by, auto_lose_percent) VALUES (422, 'admin:tester', 100)");
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var b = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, b, Command(), MainBet(20_000)));

        // A K♥ 7♦ (17, stands on two) · B 5♣ 6♠ then 9♥ (20, three) · the dealer 9♠ 5♥ (14): no lever at the deal.
        var deck = new ScriptedDeck("KC", "5H", "9B", "7R", "6B", "5C", "9C");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        Assert.False((await world.RoundAsync(round, Ct)).Steered);
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.DrawAsync(round, b.Id, 0, Command(), deck, Ct));

        await PlanFairlyAsync(world, lease, round);
        await world.SettleAsync(lease, round, Ct);
        var settled = await world.RoundAsync(round, Ct);
        Assert.True(settled.Steered);

        // The most any turn could leave the house, by the rules, over every way the dealer's turn could go — and the round left exactly it.
        IReadOnlyList<Card> firstTwo = [settled.DealerCards[0], settled.DealerCards[1]];
        var open = XiDachRoundRow.PlannedHands(settled.Hands);
        var bets = settled.Hands.Select(h => new HandBets(h.Key, h.Cards, 2, settled.MainOn(h.Key), 0)).ToList();
        var most = DealerTurns.All(firstTwo, open, [.. settled.Hands.SelectMany(h => h.Cards)])
            .Max(turn => AutoLose.HouseNetOf(turn.Plan, bets, [], []));
        Assert.Equal(most, settled.Positions.Sum(p => p.Stake + p.ExtraDue!.Value - p.Returned!.Value));
        Assert.Equal(30_000, most);
        await AssertReconciledAsync(db);

        // At 0 % the dial never strikes: the next round's dealer is the fair one.
        await ExecuteAsync(db, "UPDATE game.result_control SET auto_lose_percent = 0 WHERE game_id = 422");
        await world.ShiftAsync(round, TimeSpan.FromMinutes(5), Ct);
        var next = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(next, table, a, Command(), MainBet(10_000)));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, next, new ScriptedDeck("KC", "9B", "7R", "5C"), Ct));
        await PlanFairlyAsync(world, lease, next);
        Assert.False((await world.RoundAsync(next, Ct)).Steered);
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_deal_fairly_and_the_set_result_waits_for_the_next_deal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        var order = await world.SetResultAsync(table, HandKind.Point, 20, pair: true, Ct);

        await ExecuteAsync(db, "REVOKE SELECT ON game.xidach_result_override FROM platform_app");
        try
        {
            Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
        }
        finally
        {
            await ExecuteAsync(db, "GRANT SELECT ON game.xidach_result_override TO platform_app");
        }

        var fair = await world.RoundAsync(round, Ct);
        Assert.Equal(["2C", "3C"], fair.DealerCards.Select(c => c.Code));
        Assert.False(fair.Steered);
        Assert.Equal(((short)1, (long?)null, (bool?)null, (string?)null), await world.SetResultRowAsync(order!.Value, Ct));

        // The next deal of the table takes it: a pair of tens, twenty.
        await PlanFairlyAsync(world, lease, round);
        await world.SettleAsync(lease, round, Ct);
        await world.ShiftAsync(round, TimeSpan.FromMinutes(5), Ct);
        var next = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(next, table, a, Command(), MainBet(10_000)));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, next, new ScriptedDeck("5C", "2C", "7R", "3C"), Ct));
        var steered = await world.RoundAsync(next, Ct);
        Assert.True(Showdown.IsPair(steered.DealerCards) && Hand.Of(steered.DealerCards).Total == 20);
        Assert.Equal((short)2, (await world.SetResultRowAsync(order.Value, Ct)).Status);
        await PlanFairlyAsync(world, lease, next);
        Assert.Equal(((short)2, (long?)next, (bool?)true, (string?)null), await world.SetResultRowAsync(order.Value, Ct));
    }

    [Fact]
    public async Task A_lever_s_write_the_database_refuses_rolls_back_and_the_deal_is_the_fair_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        var order = await world.SetResultAsync(table, HandKind.Busted, null, pair: false, Ct);

        // The lever reads its set result (FOR UPDATE needs one column it may update) but cannot stamp it applied.
        await ExecuteAsync(db, "REVOKE UPDATE (applied_at) ON game.xidach_result_override FROM platform_app");
        try
        {
            Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
        }
        finally
        {
            await ExecuteAsync(db, "GRANT UPDATE (applied_at) ON game.xidach_result_override TO platform_app");
        }

        var fair = await world.RoundAsync(round, Ct);
        Assert.Equal(["2C", "3C"], fair.DealerCards.Select(c => c.Code));
        Assert.False(fair.Steered);
        Assert.Equal((short)1, (await world.SetResultRowAsync(order!.Value, Ct)).Status);
    }

    [Fact]
    public async Task While_sign_up_is_open_or_at_another_table_a_set_result_waits_and_the_deal_is_the_fair_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        foreach (var (configuration, other) in new[] { (SignUpOpen, false), (SignUpClosed, true) })
        {
            var world = await CreateAsync(db, Ct, configuration);
            var lease = await world.LeaseAsync(other ? "host-b" : "host-a", Ct);
            var table = await world.PublicTableAsync(other ? 3 : 2, Ct);
            var a = await world.SeatedAsync(table, 1_000_000, Ct);
            var round = await world.BettingAsync(lease, table, Ct);

            // Tables 2 and 3 are the 100K ones.
            Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(100_000)));
            var order = await world.SetResultAsync(other ? await world.PublicTableAsync(4, Ct) : table, HandKind.DoubleAces, null, pair: true, Ct);

            Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
            var fair = await world.RoundAsync(round, Ct);
            Assert.Equal(["2C", "3C"], fair.DealerCards.Select(c => c.Code));
            Assert.False(fair.Steered);
            Assert.Equal((short)1, (await world.SetResultRowAsync(order!.Value, Ct)).Status);
            await ExecuteAsync(db, "UPDATE game.lease SET expires_at = clock_timestamp() WHERE game_id = 422");
        }
    }

    [Fact]
    public async Task The_set_function_replaces_a_table_s_pending_result_and_refuses_a_table_of_another_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var table = await world.PublicTableAsync(1, Ct);

        var first = await world.SetResultAsync(table, HandKind.Point, 18, pair: true, Ct);
        var second = await world.SetResultAsync(table, HandKind.FiveCards, null, pair: false, Ct);
        Assert.Equal(((short)3, (long?)null, (bool?)null, (string?)"Thay bằng lệnh mới."), await world.SetResultRowAsync(first!.Value, Ct));
        Assert.Equal((short)1, (await world.SetResultRowAsync(second!.Value, Ct)).Status);

        Assert.Null(await world.SetResultAsync(407, table, HandKind.Point, 18, pair: false, Ct));
        Assert.Null(await world.SetResultAsync(-1, HandKind.Point, 18, pair: false, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_result_override WHERE status = 1"));

        // The rules' targets only (Games.XiDach.DealerTarget): a Xì Dách is never a pair, a Xì Bàng always one, a plain hand 15 to 21.
        foreach (var (kind, points, pair) in new[] { (HandKind.Blackjack, (int?)null, true), (HandKind.DoubleAces, null, false), (HandKind.Point, 14, false), (HandKind.OverPoint, null, false) })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.SetResultAsync(table, kind, points, pair, Ct));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_database_keeps_a_steered_round_steered_and_a_set_result_final()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var a = await world.SeatedAsync(table, 1_000_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, a, Command(), MainBet(10_000)));
        var order = (await world.SetResultAsync(table, HandKind.Blackjack, null, pair: false, Ct))!.Value;
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("KC", "2C", "7R", "3C"), Ct));
        Assert.True((await world.RoundAsync(round, Ct)).Steered);

        async Task<string> RefusedAsync(NpgsqlDataSource role, string statement)
        {
            await using var command = role.CreateCommand(statement);
            return (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState;
        }

        // A steered round stays steered — even in the very transition that may steer one (2 → 3, the plan) —; nothing but a deal or a
        // plan steers one.
        Assert.Equal("GAM02", await RefusedAsync(db.App, $"UPDATE game.xidach_round SET steered = false WHERE id = {round}"));
        Assert.Equal("GAM02", await RefusedAsync(
            db.App,
            $"""
            UPDATE game.xidach_round
               SET status = 3, steered = false, host_at = host_at + interval '1 millisecond', result_at = host_at + interval '1 second',
                   finish_at = host_at + interval '2 seconds', end_at = host_at + interval '3 seconds', ends_at = host_at + interval '4 seconds'
             WHERE id = {round}
            """));
        var other = await world.PublicTableAsync(2, Ct);
        var b = await world.SeatedAsync(other, 1_000_000, Ct);
        var fair = await world.BettingAsync(lease, other, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(fair, other, b, Command(), MainBet(100_000)));
        Assert.Equal("GAM02", await RefusedAsync(db.App, $"UPDATE game.xidach_round SET steered = true WHERE id = {fair}"));

        // An applied set result: never pending again, applied once, its outcome written once, what was set never rewritten.
        Assert.Equal(((short)2, (long?)round, (bool?)true, (string?)null), await world.SetResultRowAsync(order, Ct));
        Assert.Equal("GAM01", await RefusedAsync(db.App, $"UPDATE game.xidach_result_override SET status = 1 WHERE id = {order}"));
        Assert.Equal("GAM02", await RefusedAsync(db.App, $"UPDATE game.xidach_result_override SET round_id = round_id + 1 WHERE id = {order}"));
        Assert.Equal("GAM02", await RefusedAsync(db.App, $"UPDATE game.xidach_result_override SET reached = false, reason = 'x' WHERE id = {order}"));
        Assert.Equal("GAM02", await RefusedAsync(db.Admin, $"UPDATE game.xidach_result_override SET kind = 5, pair = true WHERE id = {order}"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await RefusedAsync(db.App, $"UPDATE game.xidach_result_override SET kind = 3 WHERE id = {order}"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, await RefusedAsync(db.App, "INSERT INTO game.xidach_result_override (table_id, kind, pair, created_by) VALUES (1, 3, false, 'admin:tester')"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The draw phase over and the dealer's turn laid, its fair draws from a seeded source: a steered deal's cards are no script's.</summary>
    private static async Task PlanFairlyAsync(XiDachWorld world, XiDachLease lease, long roundId)
    {
        await world.ShiftAsync(roundId, TimeSpan.FromMinutes(2), Ct);
        Assert.True(await world.Store.PlanAsync(lease, roundId, new FairSource(roundId.GetHashCode()), Ct));
    }

    /// <summary>A statement run as the OWNER: what a test changes of the grants or the dials.</summary>
    private static async Task ExecuteAsync(TestDatabase db, string statement)
    {
        await using var command = db.Admin.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertReconciledAsync(TestDatabase db)
    {
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        var report = await new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), new RecordingLogger<LedgerReconciler>()).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>A seeded fair source for the dealer's turn (tests only — money draws with the cryptographic one, rule 15).</summary>
    private sealed class FairSource(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}
