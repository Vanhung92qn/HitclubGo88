using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.XiDach.XiDachWorld;

namespace Platform.Ledger.Tests.XiDach;

/// <summary>
/// Xì Dách's line in the profile's play history (HistoryRounds.XiDachAsync): the gates bet, summed over the hands, the dealer's hand in the
/// game's words, and what the round moved on the main account — the settlement's one net leg included, a debit when a double loss asked
/// more than came back. A refunded round nets to nothing and has no line.
/// </summary>
public sealed class XiDachHistoryTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_xi_dach_round_is_one_line_with_its_gates_and_the_dealers_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var shortOne = await world.SeatedAsync(table, 25_000, Ct);
        var rich = await world.SeatedAsync(table, 100_000, Ct);
        var elsewhere = await world.Players.PlayerAsync(1, Ct);

        // The dealer's Xì Bàng takes both hands twice: the short wallet held 3,000 of the 10,000 asked on top; the rich one's pair of the
        // dealer pays 16 × 1,000, 6,000 more than its double loss asks.
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, shortOne, Command(), MainBet(10_000));
        await world.BetAsync(round, table, rich, Command(), MainBet(10_000), DealerPair(1_000));
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("test:xidach:history:spent"), TransactionKind.Transfer, [new Posting(shortOne.Main, -12_000), new Posting(elsewhere.Main, 12_000)]),
            Ct);
        var deck = new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR");
        await world.DealAsync(lease, round, deck, Ct);
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);
        await world.ShiftAsync(round, TimeSpan.FromMinutes(5), Ct);
        var gn = (await world.RoundAsync(round, Ct)).Gn;

        var refunded = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(refunded, table, rich, Command(), MainBet(5_000));
        Assert.True(await world.Store.VoidAsync(lease, refunded, Ct));

        Assert.Equal(
            [(HistoryWords.ServiceOf(GameId), $"#XH{gn} - Đặt Tụ Chính(10,000), Kết quả : Nhà cái Xì Bàng, Thua 13,000", -13_000L, 0L)],
            (await history.ReadPageAsync(shortOne.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change, line.Balance)));
        Assert.Equal(
            [(HistoryWords.ServiceOf(GameId), $"#XH{gn} - Đặt Tụ Chính(10,000), Cái Đôi(1,000), Kết quả : Nhà cái Xì Bàng, Thua 5,000", -5_000L, 95_000L)],
            (await history.ReadPageAsync(rich.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change, line.Balance)));
    }

    /// <summary>
    /// 🔴 The popup's history reads settled rounds only: a round still being played — its cards dealt, its hands not all turned over — is not in it,
    /// and neither is a refunded one. Newest first, the total counting what the popup can page through.
    /// </summary>
    [Fact]
    public async Task The_popup_history_holds_settled_rounds_only_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, Ct);
        var other = await world.SeatedAsync(table, 100_000, Ct);

        var settled = await PlayAsync(world, lease, table, player, other, new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR"));
        var refunded = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(refunded, table, player, Command(), MainBet(5_000));
        Assert.True(await world.Store.VoidAsync(lease, refunded, Ct));
        await world.ShiftAsync(refunded, TimeSpan.FromMinutes(5), Ct);
        var later = await PlayAsync(world, lease, table, player, other, new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR"));
        var live = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(live, table, player, Command(), MainBet(5_000));
        await world.DealAsync(lease, live, new ScriptedDeck("9C", "9B", "7R", "6R"), Ct);
        await world.DrawingAsync(live, Ct);

        var first = await world.Store.ReadPlayerHistoryAsync(player.Id, 0, 1, Ct);
        var second = await world.Store.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);
        var past = await world.Store.ReadPlayerHistoryAsync(player.Id, 2, 1, Ct);

        Assert.Equal((2, later), (first.Total, first.Rounds.Single().Id));
        Assert.Equal((2, settled), (second.Total, second.Rounds.Single().Id));
        Assert.Empty(past.Rounds);
        Assert.Equal([player.Id, other.Id], first.Names.Keys.Order());
    }

    /// <summary>The day's top: the wallets that netted above 0 over the window's settled rounds, best first — what came back less a double loss and the stake.</summary>
    [Fact]
    public async Task The_top_winners_are_the_wallets_that_netted_above_zero()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var table = await world.PublicTableAsync(cancellationToken: Ct);
        var lucky = await world.SeatedAsync(table, 100_000, Ct);
        var unlucky = await world.SeatedAsync(table, 100_000, Ct);

        // A♠ A♥ against the dealer's 20: lucky's Xì Bàng wins twice (+20,000); unlucky's 18 loses (−10,000). Then the dealer's Xì Bàng takes both twice.
        await PlayAsync(world, lease, table, lucky, unlucky, new ScriptedDeck("AB", "MH", "9B", "AC", "8R", "6R", "5H"));
        var second = await PlayAsync(world, lease, table, lucky, unlucky, new ScriptedDeck("9C", "MH", "AB", "7R", "8R", "AR"));
        var now = new DateTimeOffset(await db.ScalarAsync<DateTime>("SELECT clock_timestamp()"));
        var secondSettled = new DateTimeOffset(await db.ScalarAsync<DateTime>($"SELECT settled_at FROM game.xidach_round WHERE id = {second}"));

        // Over both: lucky +20,000 − 20,000 nets 0, not above it; unlucky lost both. Before the second: lucky's +20,000 alone. Tomorrow: nobody.
        Assert.Empty(await world.Store.ReadTopWinnersAsync(now.AddDays(-1), now.AddDays(1), 10, Ct));
        Assert.Equal(
            [(lucky.Id, 20_000L)],
            (await world.Store.ReadTopWinnersAsync(now.AddDays(-1), secondSettled, 10, Ct)).Select(winner => (winner.PlayerId, winner.Net)));
        Assert.Empty(await world.Store.ReadTopWinnersAsync(now.AddDays(1), now.AddDays(2), 10, Ct));

        // A third, as the first: lucky +20,000 over the day, unlucky −40,000.
        await PlayAsync(world, lease, table, lucky, unlucky, new ScriptedDeck("AB", "MH", "9B", "AC", "8R", "6R", "5H"));
        Assert.Equal(
            [(lucky.Id, 20_000L)],
            (await world.Store.ReadTopWinnersAsync(now.AddDays(-1), now.AddDays(1), 10, Ct)).Select(winner => (winner.PlayerId, winner.Net)));
    }

    /// <summary>One round at the table: both stake 10,000 on their main hands; dealt, planned and settled from <paramref name="deck"/>.</summary>
    private static async Task<long> PlayAsync(XiDachWorld world, Platform.Infrastructure.Games.XiDach.XiDachLease lease, long table, TestPlayer a, TestPlayer b, ScriptedDeck deck)
    {
        var round = await world.BettingAsync(lease, table, Ct);
        await world.BetAsync(round, table, a, Command(), MainBet(10_000));
        await world.BetAsync(round, table, b, Command(), MainBet(10_000));
        await world.DealAsync(lease, round, deck, Ct);
        await world.PlanAsync(lease, round, deck, Ct);
        await world.SettleAsync(lease, round, Ct);
        await world.ShiftAsync(round, TimeSpan.FromMinutes(5), Ct);
        return round;
    }

    [Theory]
    [InlineData(new short[] { 0, 13 }, "Xì Bàng")]              // A♥ A♦
    [InlineData(new short[] { 0, 12 }, "Xì Dách")]              // A♥ K♥
    [InlineData(new short[] { 1, 2, 3, 14, 15 }, "Ngũ Linh")]   // 2♥ 3♥ 4♥ 2♦ 3♦: 14 in five cards
    [InlineData(new short[] { 12, 11, 1 }, "Quắc")]             // K♥ Q♥ 2♥: 22
    [InlineData(new short[] { 32, 20 }, "15 điểm")]             // 7♣ 8♦
    public void The_dealers_hand_is_named_as_the_game_names_it(short[] cards, string words) =>
        Assert.Equal(words, HistoryWords.XiDachHand(cards));
}
