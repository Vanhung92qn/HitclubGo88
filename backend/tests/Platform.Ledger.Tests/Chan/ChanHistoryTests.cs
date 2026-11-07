using System.Globalization;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Chắn in the lobby's game history (docs/HOP-DONG-TAI-KHOAN-SANH.md §2): a settled round the player was dealt in is one line — "#CN" and its
/// game number, the table's stake, how it ended for the player, its net; a round that moved nothing (a draw: every hold back) shows none.
/// </summary>
public sealed class ChanHistoryTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_settled_round_is_one_line_with_its_stake_its_end_and_its_net()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await ChanWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var (owner, other, won) = await ChanRounds.HeavenWinAsync(world, 2, 1_000);
        var gn = await db.ScalarAsync<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT gn FROM game.chan_round WHERE id = {won}"));

        Assert.Equal(
            [("Chắn", $"#CN{gn} - Cược bàn 1,000, Kết quả : Ù, Thắng 3,920", 3_920L, ChanRounds.Funds + 3_920)],
            Lines(await history.ReadPageAsync(owner.Id, 0, 50, Ct)));
        Assert.Equal(
            [("Chắn", $"#CN{gn} - Cược bàn 1,000, Kết quả : Nhà khác ù, Thua 4,000", -4_000L, ChanRounds.Funds - 4_000)],
            Lines(await history.ReadPageAsync(other.Id, 0, 50, Ct)));

        // A draw by the clock: every hold back, nothing moved — no line.
        await ChanRounds.DrawnAsync(world, 2, 2_000);
        var drawers = await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"SELECT string_agg(player_id::text, ',') FROM game.chan_round_seat WHERE round_id <> {won}"));
        foreach (var player in drawers.Split(',').Select(long.Parse))
        {
            Assert.Empty(await history.ReadPageAsync(player, 0, 50, Ct));
        }
    }

    private static (string Service, string Description, long Change, long Balance)[] Lines(IEnumerable<HistoryLine> lines) =>
        [.. lines.Select(line => (line.Service, line.Description, line.Change, line.Balance))];
}
