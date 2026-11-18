using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// A live round's line in the profile's play history (HistoryRounds.LiveAsync, docs/THIET-KE-LIVE.md §5.11): the game's service and
/// two letters with the Dealer's round number, the gates bet summed per gate and the Dealer's result in the words of the game's rules,
/// and what the round netted on the main account. A refunded round and a round not ended are no line.
/// </summary>
public sealed class LiveHistoryTests(PostgresFixture fixture)
{
    private const long DealerRound = 4_426_407;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Settled on A with a 5 % rake: A 10,000 (in two requests) is paid 19,500, 475 of its win raked; Tie 1,000 is lost. 11,000 out,
    /// 19,025 back: the line nets +8,025.
    /// </summary>
    [Fact]
    public async Task A_settled_live_round_is_one_line_with_its_gates_and_the_dealers_result_in_its_rules_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct, rakeBp: 500);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.OpenAsync(lease, DealerRound, Ct);
        await world.BetAsync(settled.Id, Ct, Request(player, (A, 6_000)));
        await world.BetAsync(settled.Id, Ct, Request(player, (A, 4_000), (Tie, 1_000)));
        await world.CloseAndSettleOnAsync(lease, settled, "A", Ct);
        // Refunded whole, then a round still open: no line.
        var refunded = await world.OpenAsync(lease, DealerRound + 1, Ct);
        await world.BetAsync(refunded.Id, Ct, Request(player, (B, 2_000)));
        await world.CloseAsync(lease, refunded.Id, Ct);
        await world.ShiftAsync(refunded.Id, TimeSpan.FromMinutes(11), Ct);
        Assert.True(await world.Store.FreezeAsync(lease, refunded.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct));
        Assert.True(await world.Store.RefundAsync(lease, refunded.Id, Ct));
        var open = await world.OpenAsync(lease, DealerRound + 2, Ct);
        await world.BetAsync(open.Id, Ct, Request(player, (B, 3_000)));

        Assert.Equal(105_025, await world.BalanceAsync(player.Main, Ct));
        var history = new GameHistory(db.App, world.Catalog);
        Assert.Equal(
            [("Xóc Đĩa Techplay", $"#LD{DealerRound} - Đặt 1(10,000), 3(1,000), Kết quả : A, Thắng 8,025", 8_025L, 108_025L)],
            (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change, line.Balance)));

        // Without the game's rules the line still says what was bet and what came, in the stored words.
        var bare = new GameHistory(db.App, new NoRules());
        Assert.Equal(
            [$"#LD{DealerRound} - Đặt Cửa 1(10,000), Cửa 3(1,000), Kết quả : A, Thắng 8,025"],
            (await bare.ReadPageAsync(player.Id, 0, 50, Ct)).Select(line => line.Description));
    }

    private sealed class NoRules : ILiveRulesCatalog
    {
        public ILiveRules? RulesOf(short gameId) => null;
    }
}
