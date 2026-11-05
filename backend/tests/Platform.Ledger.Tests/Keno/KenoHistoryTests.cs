using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Keno;

/// <summary>Keno's line in the profile's play history (HistoryRounds.KenoAsync): the gates backed, how many tickets, the balls with their total.</summary>
public sealed class KenoHistoryTests(PostgresFixture fixture)
{
    private static readonly int[] Total205 = [38, 3, 26, 7, 11, 34, 15, 19, 22, 30];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Total 205: Lẻ 5,000 comes back × 1.95 = 9,750, Tài 2,000 loses; [3, 7] two of two × 16.50 = 165,000, [1, 2] nothing. 27,000 out,
    /// 174,750 back: the line nets +147,750, and shows the balls rising, as the table shows a past result.
    /// </summary>
    [Fact]
    public async Task A_keno_round_is_one_line_with_its_gates_its_tickets_and_its_balls()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await KenoWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.BetAsync(round.Id, Ct, KenoWorld.Request(player, 1, (KenoWorld.Odd, 5_000), (KenoWorld.Tai, 2_000)));
        await world.BuyAsync(round.Id, player, Ct, KenoWorld.Line(1, 10_000, 7, 3), KenoWorld.Line(2, 10_000, 1, 2));
        await world.CloseAndSettleOnAsync(lease, round.Id, Total205, Ct);

        Assert.Equal(247_750, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Keno", $"#KN{round.Gn} - Đặt Tài(2,000), Lẻ(5,000), 2 vé(20,000), Kết quả : Tổng 205 (3 7 11 15 19 22 26 30 34 38), Thắng 147,750", 147_750L, 247_750L)],
            (await history.ReadPageAsync(player.Id, 0, 50, Ct)).Select(line => (line.Service, line.Description, line.Change, line.Balance)));
    }
}
