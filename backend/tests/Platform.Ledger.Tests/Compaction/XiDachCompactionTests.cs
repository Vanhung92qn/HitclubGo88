using System.Globalization;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XiDach;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.Compaction;

/// <summary>
/// Xì Dách's rounds in the ledger compaction and the statistics (V261, V265, docs/THIET-KE-XI-HOANG-GIA.md §9, §19): over 30 days they go whole —
/// their bets, the guests' shown bets, moves, hands, positions, every ledger transaction that names them and their escrow — and the game's newest is kept. A
/// double loss nets with what came back into one leg on the main account, a debit when it asks more: the statistics count that debit as
/// staked, so not one balance moves and not one player's lifetime changes by a coin when the detail goes. A request sent again after its round was
/// compacted is refused and moves no money.
/// </summary>
public sealed class XiDachCompactionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Forty = TimeSpan.FromDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Xi_Dach_rounds_over_thirty_days_go_whole_and_no_balance_or_lifetime_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CompactionWorld.PlayAsync(db);
        var xiDach = await CreateAsync(db, Ct);
        var lease = await xiDach.LeaseAsync(cancellationToken: Ct);
        var table = await xiDach.PublicTableAsync(cancellationToken: Ct);

        // The compacted rounds' bets are kept as the client sent them, under their command ids, to be sent again once compacted.
        var bets = new List<XiDachBetOrder>();
        async Task BetKeptAsync(long round, long at, TestPlayer player, params BetAsk[] asks)
        {
            var order = new XiDachBetOrder(round, at, player.Id, player.LoginId, Command(), asks);
            Assert.Equal(XiDachAnswer.Done, await xiDach.Store.PlaceBetsAsync(order, Ct));
            bets.Add(order);
        }

        // Three players, a draw and three stands (moves), a pair, the dealer's pair and a cross bet: settled.
        var a = await xiDach.SeatedAsync(table, 100_000, Ct);
        var b = await xiDach.SeatedAsync(table, 100_000, Ct);
        var c = await xiDach.SeatedAsync(table, 100_000, Ct);
        var played = await xiDach.BettingAsync(lease, table, Ct);
        await BetKeptAsync(played, table, a, MainBet(10_000), PlayerPair(1_000), DealerPair(1_000));
        await BetKeptAsync(played, table, b, MainBet(20_000));
        await BetKeptAsync(played, table, c, MainBet(5_000), Cross(a, 2_000));
        var deck = new ScriptedDeck("8B", "MH", "9C", "9B", "8C", "7R", "5H", "6R", "2C", "4H");
        await xiDach.DealAsync(lease, played, deck, Ct);
        await xiDach.DrawingAsync(played, Ct);
        var draw = Command();
        Assert.Equal(XiDachAnswer.Done, await xiDach.Store.DrawAsync(played, c.Id, 0, draw, deck, Ct));
        var stands = new[] { a, b, c }.Select(player => (Player: player, Command: Command())).ToArray();
        foreach (var (player, command) in stands)
        {
            Assert.Equal(XiDachAnswer.Done, await xiDach.Store.StandAsync(played, player.Id, command, Ct));
        }

        await xiDach.PlanAsync(lease, played, deck, Ct);
        await xiDach.SettleAsync(lease, played, Ct);
        await xiDach.ShiftAsync(played, TimeSpan.FromMinutes(5), Ct);

        // A table seats four (V721): the third player leaves for the next two.
        Assert.Equal(XiDachAnswer.Done, await xiDach.Store.LeaveAsync(table, c.Id, Ct));

        // The dealer's Xì Bàng takes two hands twice: the short wallet holds 3,000 of the 10,000 asked on top — its leg a debit; the rich
        // one's pair of the dealer pays 16 × 1,000, more than its double loss asks — its leg a credit.
        var shortOne = await xiDach.SeatedAsync(table, 25_000, Ct);
        var rich = await xiDach.SeatedAsync(table, 100_000, Ct);
        var doubled = await xiDach.BettingAsync(lease, table, Ct);
        await BetKeptAsync(doubled, table, shortOne, MainBet(10_000));
        await BetKeptAsync(doubled, table, rich, MainBet(10_000), DealerPair(1_000));
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:xidach:compaction:spent"), TransactionKind.Transfer, [new Posting(shortOne.Main, -12_000), new Posting(a.Main, 12_000)]),
            Ct);
        deck = new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR");
        await xiDach.DealAsync(lease, doubled, deck, Ct);
        await xiDach.PlanAsync(lease, doubled, deck, Ct);
        await xiDach.SettleAsync(lease, doubled, Ct);
        await xiDach.ShiftAsync(doubled, TimeSpan.FromMinutes(5), Ct);
        Assert.Equal(0, await xiDach.BalanceAsync(shortOne.Main, Ct));

        // A refunded round, then one nobody staked.
        var voided = await xiDach.BettingAsync(lease, table, Ct);
        await BetKeptAsync(voided, table, rich, MainBet(5_000));
        Assert.True(await xiDach.Store.VoidAsync(lease, voided, Ct));
        await xiDach.ShiftAsync(voided, TimeSpan.FromMinutes(5), Ct);
        var empty = await xiDach.BettingAsync(lease, table, Ct);
        Assert.Equal(XiDachDealOutcome.Empty, await xiDach.DealAsync(lease, empty, new ScriptedDeck(), Ct));
        await xiDach.ShiftAsync(empty, TimeSpan.FromMinutes(5), Ct);

        // A round only a guest bet on (docs/THIET-KE-XI-HOANG-GIA.md §19, Q25): its shown bet, its hand (K+4, a 3 drawn: 17) and its two moves
        // go with it; no money, no transaction, no position.
        // At the table that always plays (its first seats free): a guest comes only while a player sits.
        var guestTable = await xiDach.PublicTableAsync(0, Ct);
        await xiDach.SeatedAsync(guestTable, 100_000, Ct);
        var guest = await xiDach.CrowdNameAsync("khanhly1", Ct);
        var guested = await xiDach.BettingAsync(lease, guestTable, Guests([guest], (guest, 3_000, 0)), Ct);
        deck = new ScriptedDeck("KH", "9B", "4H", "8R", "3C");
        await xiDach.DealAsync(lease, guested, deck, Ct);
        await xiDach.DrawingAsync(guested, Ct);
        Assert.Equal(XiDachGuestAct.Drew, await xiDach.Store.GuestMoveAsync(lease, guested, guest, deck, Ct));
        Assert.Equal(XiDachGuestAct.Stood, await xiDach.Store.GuestMoveAsync(lease, guested, guest, deck, Ct));
        await xiDach.PlanAsync(lease, guested, deck, Ct);
        await xiDach.SettleAsync(lease, guested, Ct);
        await xiDach.ShiftAsync(guested, TimeSpan.FromMinutes(5), Ct);

        // The newest, at another table (100,000 a hand, 200,000 to sit): settled, and kept.
        var other = await xiDach.PublicTableAsync(2, Ct);
        var lucky = await xiDach.SeatedAsync(other, 1_000_000, Ct);
        var unlucky = await xiDach.SeatedAsync(other, 1_000_000, Ct);
        var newest = await xiDach.BettingAsync(lease, other, Ct);
        await xiDach.BetAsync(newest, other, lucky, Command(), MainBet(100_000));
        await xiDach.BetAsync(newest, other, unlucky, Command(), MainBet(100_000));
        deck = new ScriptedDeck("AB", "MH", "9B", "AC", "8R", "6R", "5H");
        await xiDach.DealAsync(lease, newest, deck, Ct);
        await xiDach.PlanAsync(lease, newest, deck, Ct);
        await xiDach.SettleAsync(lease, newest, Ct);
        Assert.Equal("4,4,6,5,4,4", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.xidach_round"));

        var balances = await world.BalancesAsync();
        var lifetimes = await world.LifetimesAsync();
        // The statistics count the short wallet's debit leg as staked: 10,000 on its hand, 3,000 more its double loss took.
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{shortOne.Id} {GameId} 1 0 13000 0 0 0 13000 0 0"), lifetimes);
        // The rich one: 11,000 staked, 6,000 back (16,000 - the 10,000 asked on top); 5,000 staked on the refunded round, 5,000 back.
        Assert.Contains(string.Create(CultureInfo.InvariantCulture, $"{rich.Id} {GameId} 1 1 16000 5000 0 0 5000 0 0"), lifetimes);
        await world.AgeAsync(Forty);

        var summary = await world.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        var compacted = summary.Compacted.Single(kind => kind.ReferenceKind == LedgerReferenceKind.XiDachRound);
        Assert.Equal("xidach", compacted.Game);
        Assert.Equal(5L, compacted.Rounds);
        Assert.Equal(5L, compacted.RowsDeleted["game.xidach_round"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.xidach_round_player"]);
        Assert.Equal(10L, compacted.RowsDeleted["game.xidach_bet"]);
        Assert.Equal(1L, compacted.RowsDeleted["game.xidach_guest_bet"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.xidach_hand"]);
        Assert.Equal(6L, compacted.RowsDeleted["game.xidach_move"]);
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(lifetimes, await world.LifetimesAsync());

        // Only the newest round is left, with its own transactions and escrow; nothing of the five compacted — the guest's shown bet gone too.
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xidach_guest_bet"));
        Assert.Equal(newest, await db.ScalarAsync<long>("SELECT string_agg(id::text, ',')::bigint FROM game.xidach_round"));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.XiDachRound} AND reference_id <> {newest}
            """)));
        Assert.Equal(0L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XiDachRoundEscrow} AND owner_id IN ({played}, {doubled}, {voided}, {empty})
            """)));
        Assert.Equal(1L, await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"""
            SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.XiDachRoundEscrow} AND owner_id = {newest}
            """)));
        Assert.Empty(CompactionWorld.BooksViolations(await world.Reconciler().RunAsync(Ct)));

        // Every request the store took for the compacted rounds, sent again exactly: the bets under the client's command ids
        // (xd:bet:{round}:{player}:{command}), the draw and the stands under theirs, the guest's move, the settlements (xd:settle:{round})
        // and the void (xd:void:{round}). The keys and the moves' record went with their rounds: each is refused on its round being gone.
        var transactions = await world.TransactionsAsync();
        var written = await world.WrittenAccountsAsync();
        Assert.Equal(6, bets.Count);
        foreach (var bet in bets)
        {
            Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await xiDach.Store.PlaceBetsAsync(bet, Ct));
        }

        Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await xiDach.Store.DrawAsync(played, c.Id, 0, draw, new ScriptedDeck(), Ct));
        foreach (var (player, command) in stands)
        {
            Assert.Equal(XiDachAnswer.Refused(XiDachRefusal.WrongPhase), await xiDach.Store.StandAsync(played, player.Id, command, Ct));
        }

        Assert.Equal(XiDachGuestAct.None, await xiDach.Store.GuestMoveAsync(lease, guested, guest, new ScriptedDeck(), Ct));
        foreach (var round in new[] { played, doubled, guested })
        {
            Assert.False(await xiDach.Store.SettleAsync(lease, round, Ct));
        }

        Assert.False(await xiDach.Store.VoidAsync(lease, voided, Ct));

        Assert.Equal(transactions, await world.TransactionsAsync());
        Assert.Equal(balances, await world.BalancesAsync());
        Assert.Equal(written, await world.WrittenAccountsAsync());
        // The only trace: the empty escrow each round's bets open before their transaction is refused — told, not a fault of the books
        // (the next run sweeps it).
        var report = await world.Reconciler().RunAsync(Ct);
        Assert.Empty(CompactionWorld.BooksViolations(report));
        Assert.Equal(
            new[] { played, doubled, voided }.Order(),
            report.Notices.Where(n => n.Detail.Contains("was opened again by a request sent after it", StringComparison.Ordinal)).Select(n => n.Subject!.Value).Order());
    }
}
