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
/// The public tables' virtual guests (docs/THIET-KE-XI-HOANG-GIA.md §19, V264) on real PostgreSQL, through the runtime role: crowd names seated
/// at a round's opening, betting for show, dealt real cards from the round's deck, deciding by the guest brain, checked by the dealer, a cross
/// bet's target paid by their first two cards — and never a coin of their own: no account, no ledger entry, no position, no bet row.
/// </summary>
public sealed class XiDachGuestRoundTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    [Fact]
    public async Task A_round_with_guests_deals_them_real_cards_and_pays_only_its_player()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var g1 = await world.CrowdNameAsync("thanhtung", Ct);
        var g2 = await world.CrowdNameAsync("mylinh99", Ct);

        // The opening seats both guests: g1's bet shows from now, g2's only in 4 s.
        var round = await world.BettingAsync(lease, table, Guests([g1, g2], (g1, 3_000, 0.5), (g2, 2_000, 5)), Ct);
        Assert.Equal([g1, g2], (await world.Store.ReadGuestsAsync(table, Ct)).Select(guest => guest.PlayerId));
        Assert.Equal([(g1, 3_000L), (g2, 2_000L)], (await world.RoundAsync(round, Ct)).GuestBets.Select(bet => (bet.PlayerId, bet.Amount)));

        // A cross bet on a guest whose bet does not show yet is refused, whole; on one whose bet shows, taken.
        Assert.Equal(
            XiDachAnswer.RefusedBy(BetRefusal.TargetHasNoMainBet),
            await world.BetAsync(round, table, a, Command(), MainBet(5_000), new BetAsk(BetGate.Cross, 0, g2, 1_000)));
        Assert.True((await world.BetAsync(round, table, a, Command(), MainBet(5_000), new BetAsk(BetGate.Cross, 0, g1, 1_000))).IsDone);

        // The deal: A 9+7 = 16, g1 a pair of fives, g2 K+8 = 18, the dealer 9+6 = 15; then g1's two cards and the dealer's one.
        var deck = Deal([(a.Id, "9C", "7R"), (g1, "5H", "5B"), (g2, "KH", "8H")], ("9B", "6R"), "4C", "3R", "2H");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.DrawingAsync(round, Ct);

        // A stands; g1 draws under 15 (10, then 14) and stands at 17; g2 stands at 18. A player is no guest; a done guest decides nothing.
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, a.Id, Command(), Ct));
        Assert.Equal(XiDachGuestAct.None, await world.Store.GuestMoveAsync(lease, round, a.Id, deck, Ct));
        Assert.Equal(XiDachGuestAct.Drew, await world.Store.GuestMoveAsync(lease, round, g1, deck, Ct));
        Assert.Equal(XiDachGuestAct.Drew, await world.Store.GuestMoveAsync(lease, round, g1, deck, Ct));
        Assert.Equal(XiDachGuestAct.Stood, await world.Store.GuestMoveAsync(lease, round, g1, deck, Ct));
        Assert.Equal(XiDachGuestAct.Stood, await world.Store.GuestMoveAsync(lease, round, g2, deck, Ct));
        Assert.Equal(XiDachGuestAct.None, await world.Store.GuestMoveAsync(lease, round, g2, deck, Ct));
        Assert.Equal(
            $"{g1}:gd2,{g1}:gd3,{g1}:gs4,{g2}:gs2",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || command_id, ',' ORDER BY player_id, command_id) FROM game.xidach_move WHERE round_id = {round} AND player_id <> {a.Id}"));

        // The dealer at 15 checks g1's four cards alone, draws a 2 for the two-card hands left, then checks A (16 < 17) and g2 (18 > 17).
        await world.PlanAsync(lease, round, deck, Ct);
        Assert.Equal(0, deck.Left);
        await world.SettleAsync(lease, round, Ct);
        var settled = await world.RoundAsync(round, Ct);
        var results = XiDachRoundStore.SettlementOf(settled).Results;
        Assert.Equal((HandResult.Lose, HandResult.Win, HandResult.Win), (results[new HandKey(a.Id, 0)], results[new HandKey(g1, 0)], results[new HandKey(g2, 0)]));

        // Money: A's main lost, its cross bet on g1's pair of fives paid 16 times. Only A has a position; the guests hold no account at all.
        Assert.Equal([(a.Id, 6_000L, (long?)16_000L)], settled.Positions.Select(position => (position.PlayerId, position.Stake, position.Returned)));
        Assert.Equal(100_000 - 6_000 + 16_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(-10_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE owner_id IN ({g1}, {g2}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe})"));

        // Their seats show their wins: g1 and g2 won one each, on 3,000 and 2,000.
        Assert.Equal([10_003_000L, 10_002_000L], (await world.Store.ReadGuestsAsync(table, Ct)).Select(guest => guest.WalletShown));

        var (reconciler, _) = CreateReconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task A_round_only_guests_bet_on_is_dealt_and_settles_with_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var guest = await world.CrowdNameAsync("hongnhung", Ct);
        var round = await world.BettingAsync(lease, table, Guests([guest], (guest, 4_000, 0)), Ct);

        // Nobody stakes: the guest is dealt all the same (the owner's Q25), plays, and is checked.
        var deck = new ScriptedDeck("KH", "9B", "6H", "8R");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);

        // K+6 = 16 stood when the draw ended, against the dealer's 17: the guest lost its shown 4,000 — and no coin moved anywhere.
        var settled = await world.RoundAsync(round, Ct);
        Assert.Equal((XiDachRoundStatus.Settled, 0), (settled.Status, settled.Positions.Count));
        Assert.Equal(HandResult.Lose, XiDachRoundStore.SettlementOf(settled).Results[new HandKey(guest, 0)]);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XiDachRound} AND reference_id = {round}"));
        Assert.Null(await world.EscrowAsync(round, Ct));
        Assert.Equal(9_996_000L, (await world.Store.ReadGuestsAsync(table, Ct)).Single().WalletShown);
        Assert.Equal(100_000, await world.BalanceAsync(a.Main, Ct));

        var (reconciler, _) = CreateReconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task Guests_keep_a_seat_free_and_leave_when_no_player_sits_or_a_player_needs_the_seat()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var names = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            names.Add(await world.CrowdNameAsync($"khachso{i}", Ct));
        }

        // Four seats, one player: at most two guests come — the third and the fourth are passed over.
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var first = await world.BettingAsync(lease, table, Guests(names), Ct);
        Assert.Equal(names.Take(2), (await world.Store.ReadGuestsAsync(table, Ct)).Select(guest => guest.PlayerId));

        // A second player takes the seat left free; a third finds the table full of guests: the newest one without a bet gives its seat up.
        var b = await world.SeatedAsync(table, 100_000, Ct);
        Assert.Equal(2, (await world.Store.ReadGuestsAsync(table, Ct)).Count);
        var c = await world.SeatedAsync(table, 100_000, Ct);
        Assert.Equal(names.Take(1), (await world.Store.ReadGuestsAsync(table, Ct)).Select(guest => guest.PlayerId));
        Assert.True(await world.Store.VoidAsync(lease, first, Ct));
        await world.ShiftAsync(first, TimeSpan.FromMinutes(5), Ct);

        // Three players: the next opening keeps a seat free — no room for a guest, so the one seated stands up.
        var second = await world.BettingAsync(lease, table, Guests(names), Ct);
        Assert.Empty(await world.Store.ReadGuestsAsync(table, Ct));
        Assert.True(await world.Store.VoidAsync(lease, second, Ct));
        await world.ShiftAsync(second, TimeSpan.FromMinutes(5), Ct);

        // Two players: the opening after brings one guest, the first the plan names.
        Assert.Equal(XiDachAnswer.Done, await world.Store.LeaveAsync(table, c.Id, Ct));
        var third = await world.BettingAsync(lease, table, Guests(names), Ct);
        Assert.Equal([names[0]], (await world.Store.ReadGuestsAsync(table, Ct)).Select(guest => guest.PlayerId));
        Assert.Equal(0, await world.Store.EndIdleGuestsAsync(Ct));

        // Every player leaves: a table nobody sits at opens no round, so the driver's tidy step sends its guests away.
        foreach (var player in new[] { a, b })
        {
            Assert.Equal(XiDachAnswer.Done, await world.Store.LeaveAsync(table, player.Id, Ct));
        }

        Assert.Equal(1, await world.Store.EndIdleGuestsAsync(Ct));
        Assert.Empty(await world.Store.ReadGuestsAsync(table, Ct));
        Assert.True(await world.Store.VoidAsync(lease, third, Ct));
    }

    [Fact]
    public async Task The_database_keeps_money_a_player_s_alone_and_a_hand_its_round_s()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var guest = await world.CrowdNameAsync("quangdung", Ct);
        var stranger = await world.CrowdNameAsync("damvinhhung", Ct);
        var round = await world.BettingAsync(lease, table, Guests([guest], (guest, 2_000, 0)), Ct);

        // A crowd name sits as no player and holds no position; a human is never a guest.
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_seat (table_id, player_id, joined_at, last_seen_at) VALUES ({table}, {stranger}, now(), now())");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_round_player (round_id, player_id, stake) VALUES ({round}, {guest}, 1000)");
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_guest (table_id, player_id, joined_at, wallet_shown) VALUES ({table}, {a.Id}, now(), 1000)");

        // A shown bet is a seated guest's, within the betting, once; never changed, never deleted.
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_guest_bet (round_id, player_id, amount, shown_at) VALUES ({round}, {stranger}, 1000, now())");
        await AssertRefusedAsync(db, "23505", $"INSERT INTO game.xidach_guest_bet (round_id, player_id, amount, shown_at) SELECT {round}, {guest}, 1000, betting_at FROM game.xidach_round WHERE id = {round}");
        await AssertRefusedAsync(db, "42501", $"UPDATE game.xidach_guest_bet SET amount = 1 WHERE round_id = {round}");
        await AssertRefusedAsync(db, "42501", $"DELETE FROM game.xidach_guest_bet WHERE round_id = {round}");
        await AssertRefusedAsync(db, "42501", $"DELETE FROM game.xidach_guest WHERE table_id = {table}");
        await AssertRefusedAsync(db, "42501", $"UPDATE game.xidach_guest SET joined_at = joined_at - interval '1 minute' WHERE table_id = {table}");

        // A guest that left changes no more (it is dealt all the same: its bet stands in the round).
        await using (var leave = db.App.CreateCommand($"UPDATE game.xidach_guest SET left_at = clock_timestamp() WHERE player_id = {guest} AND left_at IS NULL"))
        {
            Assert.Equal(1, await leave.ExecuteNonQueryAsync(Ct));
        }

        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.xidach_guest SET wallet_shown = 1 WHERE player_id = {guest}");

        // Dealt: a hand goes to a position or a shown bet of the round, nobody else.
        Assert.True((await world.BetAsync(round, table, a, Command(), MainBet(5_000))).IsDone);
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, new ScriptedDeck("9C", "5H", "9B", "7R", "5B", "6R"), Ct));
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.xidach_hand (round_id, player_id, hand_no, cards) VALUES ({round}, {stranger}, 0, '{{40,41}}')");
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_hand WHERE round_id = {round}"));
    }

    /// <summary>The review of 2026-11-07, 1: a round only guests bet on has no money to steer — a pending set result waits for a player's round.</summary>
    [Fact]
    public async Task A_set_result_waits_for_a_round_with_a_players_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var guest = await world.CrowdNameAsync("thuchien", Ct);
        var order = await world.SetResultAsync(table, HandKind.Point, 20, pair: false, Ct);

        var guestsOnly = await world.BettingAsync(lease, table, Guests([guest], (guest, 3_000, 0)), Ct);
        var deck = new ScriptedDeck("KH", "9B", "6H", "8R");
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, guestsOnly, deck, Ct));
        Assert.Equal((short)1, (await world.SetResultRowAsync(order!.Value, Ct)).Status);
        Assert.False((await world.RoundAsync(guestsOnly, Ct)).Steered);
        await world.PlanAsync(lease, guestsOnly, deck, Ct);
        await world.SettleAsync(lease, guestsOnly, Ct);
        Assert.False((await world.RoundAsync(guestsOnly, Ct)).Steered);
        await world.ShiftAsync(guestsOnly, TimeSpan.FromMinutes(5), Ct);

        // A's round takes it.
        var played = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(played, table, a, Command(), MainBet(5_000))).IsDone);
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, played, new ScriptedDeck("9C", "2C", "7R", "3C"), Ct));
        var applied = await world.SetResultRowAsync(order.Value, Ct);
        Assert.Equal(((short)2, (long?)played), (applied.Status, applied.RoundId));
    }

    /// <summary>The review of 2026-11-07, 2: after the dealer's natural nobody had a turn (Q5) — no draw, no stand, a guest's nor a player's.</summary>
    [Fact]
    public async Task After_a_dealers_natural_nobody_draws_or_stands_a_guest_neither()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var guest = await world.CrowdNameAsync("tranghoa", Ct);
        var round = await world.BettingAsync(lease, table, Guests([guest], (guest, 3_000, 0)), Ct);
        Assert.True((await world.BetAsync(round, table, a, Command(), MainBet(5_000))).IsDone);

        // The dealer A♠ K♣, a Xì Dách: A's 9+3 and the guest's 9+4 are fixed at the deal; the draw phase (5 s) only shows it.
        var deck = Deal([(a.Id, "9C", "3R"), (guest, "9H", "4B")], ("AB", "KC"));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        // The deal of three hands gone and 1 s of the draw phase: inside its 5 s.
        await world.ShiftAsync(round, XiDachTimings.AutoDrawTo21.Deal(3, solo: false) + TimeSpan.FromSeconds(1), Ct);

        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.HandDone), await world.Store.DrawAsync(round, a.Id, 0, Command(), deck, Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.HandDone), await world.Store.StandAsync(round, a.Id, Command(), Ct));
        Assert.Equal(XiDachGuestAct.None, await world.Store.GuestMoveAsync(lease, round, guest, deck, Ct));
        Assert.Equal(4L, await db.ScalarAsync<long>($"SELECT sum(cardinality(cards)) FROM game.xidach_hand WHERE round_id = {round}"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_move WHERE round_id = {round}"));

        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);
        Assert.Equal(100_000 - 5_000, await world.BalanceAsync(a.Main, Ct));
    }

    [Fact]
    public async Task A_crowd_name_holding_money_behind_the_store_s_back_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        await world.SeatedAsync(table, 100_000, Ct);
        var guest = await world.CrowdNameAsync("lequyen1", Ct);
        var round = await world.BettingAsync(lease, table, Guests([guest], (guest, 2_000, 0)), Ct);
        await world.AsOwnerAsync($"INSERT INTO game.xidach_round_player (round_id, player_id, stake) VALUES ({round}, {guest}, 1000)", Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.XiDachGuestsStakeNothing && v.Subject == round);
    }
}
