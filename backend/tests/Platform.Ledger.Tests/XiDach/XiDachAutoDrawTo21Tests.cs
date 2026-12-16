using Games.XiDach;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// Xì Dách AutoDrawTo21 (2422, the gen-B portals' Xì Dách; step X2 of docs/cong/THIET-KE-XI-DACH-DOI-B.md) on the family's money path, on
/// PostgreSQL through the runtime role: its own tables, lease and switch (V721), a round played, settled and reconciled clean, compacted
/// beside 422's; the points that differ from Hoàng Gia (§4): a bet resent into the next round is refused (T1), the double-loss reserve at
/// its edge (T3), "chống non" up to 21 beside 422's own setting (T5), no solo table.
/// Cards: rank A 2…9 M(10) J Q K, suit C ♥ · R ♦ · H ♣ · B ♠.
/// </summary>
public sealed class XiDachAutoDrawTo21Tests(PostgresFixture fixture)
{
    private const short AutoDrawTo21 = XiDachVariants.AutoDrawTo21GameId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_at_a_2422_table_is_played_and_settled_on_the_familys_money_path_and_the_books_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tables = await world.Store.ReadPublicTablesAsync(Ct);

        // V721's tables, 2422's alone: six, four seats each, the tiers of 422.
        Assert.Equal(6, tables.Count);
        Assert.All(tables, row => Assert.Equal(4, row.Table.Capacity));
        Assert.Equal(6L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_table WHERE game_id = {AutoDrawTo21} AND id IN ({string.Join(',', tables.Select(row => row.Table.Id))})"));

        var table = tables[1].Table.Id;
        var a = await world.SeatedAsync(table, 100_000, Ct);
        var b = await world.SeatedAsync(table, 100_000, Ct);
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, a, Command(), MainBet(10_000), PlayerPair(1_000))).IsDone);
        Assert.True((await world.BetAsync(round, table, b, Command(), MainBet(20_000), Cross(a, 2_000))).IsDone);
        Assert.Equal(33_000, await world.EscrowAsync(round, Ct));

        // A: 9♥ 9♦ (a pair, 18) · B: K♥ 7♦ (17) · the dealer: K♣ 9♣ (19), who stands: both lose; A's pair pays.
        var deck = Deal([(a.Id, "9C", "9R"), (b.Id, "KC", "7R")], ("KH", "9H"));
        Assert.Equal(XiDachDealOutcome.Dealt, await world.DealAsync(lease, round, deck, Ct));
        await world.DrawingAsync(round, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, a.Id, Command(), Ct));
        Assert.Equal(XiDachAnswer.Done, await world.Store.StandAsync(round, b.Id, Command(), Ct));
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);

        Assert.Equal(XiDachRoundStatus.Settled, (await world.RoundAsync(round, Ct)).Status);
        Assert.Equal(0, await world.EscrowAsync(round, Ct));
        Assert.Equal(1L, await world.TransactionsAsync(round, TransactionKind.Settle));
        Assert.Equal(AutoDrawTo21, await db.ScalarAsync<short>($"SELECT t.game_id FROM game.xidach_round AS r JOIN game.xidach_table AS t ON t.id = r.table_id WHERE r.id = {round}"));

        var report = await Reconciler(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    [Fact]
    public async Task A_bet_resent_into_the_next_round_under_its_command_is_refused_and_writes_nothing()
    {
        // T1 (§4, §8.8): the gen-B client resends a bet under its command id up to 99 times, a reconnect included, and the bet names no
        // round. Sent again in the round it was for, it is the same command; arriving in the next round's betting it must not stake again.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var command = Command();

        var first = await world.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(first, table, player, command, MainBet(10_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(first, table, player, command, MainBet(10_000)));
        Assert.True(await world.Store.VoidAsync(lease, first, Ct));
        await world.ShiftAsync(first, TimeSpan.FromMinutes(5), Ct);

        var next = await world.BettingAsync(lease, table, Ct);
        var balance = await world.BalanceAsync(player.Main, Ct);
        var bets = await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_bet");

        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await world.BetAsync(next, table, player, command, MainBet(10_000)));
        Assert.Equal(balance, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(bets, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_bet"));
        Assert.Equal(0, await world.EscrowAsync(next, Ct) ?? 0);

        // A new command of the same player in that round is taken.
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(next, table, player, Command(), MainBet(10_000)));
        Assert.Equal(10_000, await world.EscrowAsync(next, Ct));
    }

    [Fact]
    public async Task The_double_loss_reserve_takes_a_bet_at_its_edge_and_refuses_one_coin_short_of_it()
    {
        // T3 (§4): the client's own check, 2·main + sides ≤ wallet + confirmed (g7994CommandManager.js:290-311), is the store's "the wallet
        // after the bet still holds the mains once more". 10,000 on the main needs 20,000.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var edge = await world.SeatedAsync(table, 20_000, Ct);
        var shortOne = await world.SeatedAsync(table, 19_999, Ct);
        var round = await world.BettingAsync(lease, table, Ct);

        Assert.Equal(XiDachAnswer.RefusedBy(BetRefusal.KeepForDoubleLoss), await world.BetAsync(round, table, shortOne, Command(), MainBet(10_000)));
        Assert.Equal(XiDachAnswer.Done, await world.BetAsync(round, table, edge, Command(), MainBet(10_000)));

        Assert.Equal(19_999, await world.BalanceAsync(shortOne.Main, Ct));
        Assert.Equal(10_000, await world.BalanceAsync(edge.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round, Ct));
    }

    [Fact]
    public async Task Chong_non_up_to_21_is_kept_for_2422_beside_the_players_422_setting_and_a_2422_hand_draws_to_it()
    {
        // T5 (§4): the client offers 16 to 21 (PopupSetting7994.js:44); 422 keeps 16 to 18. A player holds one setting a version (V720), and
        // V721 dropped the window's key on the player alone, so both rows stand.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var hoangGia = new XiDachRoundStore(db.App, db.Ledger, XiDachVariants.HoangGiaGameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(1, Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);

        Assert.Equal(XiDachAnswer.Done, await world.Store.SetAutoDrawAsync(player.Id, enabled: true, 21, Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await world.Store.SetAutoDrawAsync(player.Id, enabled: true, 22, Ct));
        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.BadRequest), await hoangGia.SetAutoDrawAsync(player.Id, enabled: true, 19, Ct));
        Assert.Equal(XiDachAnswer.Done, await hoangGia.SetAutoDrawAsync(player.Id, enabled: true, 17, Ct));
        Assert.Equal((true, 21), await world.Store.ReadAutoDrawAsync(player.Id, Ct));
        Assert.Equal((true, 17), await hoangGia.ReadAutoDrawAsync(player.Id, Ct));
        Assert.Equal(
            "2422 21,422 17",
            await db.ScalarAsync<string>($"SELECT string_agg(game_id || ' ' || auto_draw_score, ',' ORDER BY game_id DESC) FROM game.xidach_setting WHERE player_id = {player.Id}"));

        // Its hand, 2♥ 4♣ (6), is drawn to 21 at "chống non": 5♦ (11), K♥ (21).
        var round = await world.BettingAsync(lease, table, Ct);
        Assert.True((await world.BetAsync(round, table, player, Command(), MainBet(5_000))).IsDone);
        var deck = new ScriptedDeck("2C", "9B", "4H", "6R", "5R", "KC");
        await world.DealAsync(lease, round, deck, Ct);
        await world.DrawingAsync(round, Ct);
        // Past its "chống non" (20 s of drawing, 6 s before its end), before the dealer's turn.
        await world.ShiftAsync(round, TimeSpan.FromSeconds(10), Ct);
        Assert.Equal(1, await world.Store.AutoDrawAsync(lease, round, deck, Ct));
        var hand = (await world.RoundAsync(round, Ct)).Hands.Single(h => h.Key.PlayerId == player.Id);
        Assert.Equal(["2C", "4H", "5R", "KC"], hand.Cards.Select(c => c.Code));
        Assert.True(hand.AutoDrawn);
    }

    [Fact]
    public async Task A_2422_store_makes_no_solo_table_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var tables = await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_table");

        await Assert.ThrowsAsync<InvalidOperationException>(() => world.Store.EnsureSoloTableAsync(player.Id, Ct));

        Assert.Equal(tables, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_table"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_table WHERE game_id = {AutoDrawTo21} AND kind = 2"));
    }

    [Fact]
    public async Task Compaction_takes_2422s_old_rounds_and_keeps_its_newest_beside_422s()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var genB = await CreateAsync(db, Ct, version: AutoDrawTo21);
        var hoangGia = await CreateAsync(db, Ct);
        var genBLease = await genB.LeaseAsync(cancellationToken: Ct);
        var hoangGiaLease = await hoangGia.LeaseAsync(cancellationToken: Ct);

        async Task<long> PlayAsync(XiDachWorld world, XiDachLease lease, long table)
        {
            var player = await world.SeatedAsync(table, 100_000, Ct);
            var round = await world.BettingAsync(lease, table, Ct);
            Assert.True((await world.BetAsync(round, table, player, Command(), MainBet(10_000))).IsDone);
            var deck = Deal([(player.Id, "9C", "9R")], ("KH", "9H"));
            await world.DealAsync(lease, round, deck, Ct);
            await world.PlanAsync(lease, round, deck, Ct);
            await world.SettleAsync(lease, round, Ct);
            await world.ShiftAsync(round, TimeSpan.FromMinutes(5), Ct);
            Assert.True(await world.Store.LeaveAsync(table, player.Id, Ct) is { IsDone: true });
            return round;
        }

        var older = await PlayAsync(genB, genBLease, await genB.PublicTableAsync(1, Ct));
        var newest = await PlayAsync(genB, genBLease, await genB.PublicTableAsync(1, Ct));
        var hoangGiaNewest = await PlayAsync(hoangGia, hoangGiaLease, await hoangGia.PublicTableAsync(1, Ct));
        await compaction.AgeAsync(TimeSpan.FromDays(40));

        var summary = await compaction.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.XiDachRound);
        Assert.Equal(1L, compacted.Rounds);
        Assert.Equal(
            $"{newest},{hoangGiaNewest}",
            await db.ScalarAsync<string>("SELECT string_agg(id::text, ',' ORDER BY id) FROM game.xidach_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xidach_bet WHERE round_id = {older}"));
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());
}
