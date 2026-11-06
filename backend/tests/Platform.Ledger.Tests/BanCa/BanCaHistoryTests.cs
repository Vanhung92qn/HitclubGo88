using System.Globalization;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BanCa;

/// <summary>
/// Bắn Cá's lines in the profile's play history (HistoryRounds.BanCaAsync; docs/THIET-KE-BAN-CA.md §13, Q12): one a closed session,
/// its code CA (BC is Bầu Cua's) and its number, the bullets that counted and what they staked — refunded bullets left out — and what
/// the whole session moved, read off the ledger; a session still open has no line yet.
/// </summary>
public sealed class BanCaHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    /// <summary>A fish of ×10 (FishKinds: kind 8).</summary>
    private const int Ten = 8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_closed_session_is_one_line_of_its_bullets_and_its_net_and_an_open_one_none_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await BanCaWorld.CreateAsync(db, Ct);
        var desk = await game.DeskAsync(Ct);
        var history = new GameHistory(db.App);
        var (player, won) = await game.OpenAsync(Funds, desk.Id, 0, Ct);

        // Three bullets of 100: one catches a ×10 fish, one misses, one is refunded.
        await game.WriteAsync(BanCaWorld.Batch(won, desk, 1, shots: [new(1, 100), new(2, 100), new(3, 100)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(won, desk, 2, hits: [new(1, 11, Ten, 10), new(2, 12, Ten, 0)], refunds: [3]), Ct);
        await game.Store.CloseAsync(won.SessionId, Ct);

        // The same player again: one bullet of 1,000 that misses.
        var lost = (await game.Store.OpenAsync(BanCaWorld.Request(player, desk.Id, 1), Ct)).Session!;
        await game.WriteAsync(BanCaWorld.Batch(lost, desk, 1, shots: [new(1, 1_000)]), Ct);
        await game.WriteAsync(BanCaWorld.Batch(lost, desk, 2, hits: [new(1, 21, Ten, 0)]), Ct);
        await game.Store.CloseAsync(lost.SessionId, Ct);

        // And a third, still open.
        var open = (await game.Store.OpenAsync(BanCaWorld.Request(player, desk.Id, 2), Ct)).Session!;
        await game.WriteAsync(BanCaWorld.Batch(open, desk, 1, shots: [new(1, 100)]), Ct);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).ToList();
        Assert.All(lines, line => Assert.Equal("Bắn Cá", line.Service));
        Assert.Equal((Code(won.SessionId) + " - Bắn 2 phát, Đặt 200, Thắng 800", 800L), Single(lines, won.SessionId));
        Assert.Equal((Code(lost.SessionId) + " - Bắn 1 phát, Đặt 1,000, Thua 1,000", -1_000L), Single(lines, lost.SessionId));
        Assert.DoesNotContain(lines, line => line.Description.StartsWith(Code(open.SessionId), StringComparison.Ordinal));
    }

    private static string Code(long sessionId) => "#CA" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static (string Description, long Change) Single(List<HistoryLine> lines, long sessionId)
    {
        var line = Assert.Single(lines, line => line.Description.StartsWith(Code(sessionId) + " ", StringComparison.Ordinal));
        return (line.Description, line.Change);
    }
}
