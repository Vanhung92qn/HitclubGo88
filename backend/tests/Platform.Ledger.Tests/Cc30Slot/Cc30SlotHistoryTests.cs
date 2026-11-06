using System.Globalization;
using System.Text.RegularExpressions;
using Games.Slots.Cc30;
using Games.Slots.NaTra;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's lines in the profile's play history (HistoryRounds.Cc30SlotsAsync; docs/THIET-KE-SLOT-CC30.md Q13): one a finished
/// session, its code NT and its number, its bet, what it opened in Na Tra's words — Thiên Kiếp, Đại Chiến, Luyện Công, a fire popped —
/// and what the whole session moved; a session still open has no line yet.
/// </summary>
public sealed class Cc30SlotHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_finished_session_is_one_line_in_na_tras_words_and_an_open_one_none_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(Funds, Ct);

        await game.OrderAsync(player, NaTraOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "55", Ct);
        await game.OrderAsync(player, NaTraOrders.JackpotPick, JackpotTier.Mini);
        var picked = await game.SpinAsync(player, "35", Ct);
        await game.PlayOutAsync(player, 0, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var fought = await game.SpinAsync(player, "55", Ct);
        await game.PlayOutAsync(player, 1, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var trained = await game.SpinAsync(player, "55", Ct);
        await game.PlayOutAsync(player, 2, Ct);
        await game.OrderAsync(player, NaTraOrders.FreeOption, null);
        var open = await game.SpinAsync(player, "55", Ct);
        Assert.False(open.Finished);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).ToList();
        Assert.All(lines, line => Assert.Equal("Na Tra", line.Service));
        Assert.DoesNotContain(lines, line => line.Description.StartsWith(Code(open.SessionId), StringComparison.Ordinal));
        Assert.Equal((Code(lost.SessionId) + " - Cược 220,000, Thua 220,000", -220_000L), Single(lines, lost.SessionId));

        var (pick, pickNet) = Single(lines, picked.SessionId);
        Assert.Equal(Code(picked.SessionId) + " - Cược 22,000, Kết quả : Thiên Kiếp, nổ hũ Xích Hỏa, Thắng " + Money(pickNet), pick);

        // A free game pops a fire seldom, but may: the line then says which.
        var (fight, fightNet) = Single(lines, fought.SessionId);
        Assert.Matches(new Regex("^" + Regex.Escape(Code(fought.SessionId) + " - Cược 220,000, Kết quả : Đại Chiến") + "(, nổ hũ [^,]+(, [^,]+)*)?, (Thắng|Thua) " + Regex.Escape(Money(Math.Abs(fightNet))) + "$"), fight);
        var (train, trainNet) = Single(lines, trained.SessionId);
        Assert.Matches(new Regex("^" + Regex.Escape(Code(trained.SessionId) + " - Cược 220,000, Kết quả : Luyện Công") + "(, nổ hũ [^,]+(, [^,]+)*)?, (Thắng|Thua) " + Regex.Escape(Money(Math.Abs(trainNet))) + "$"), train);
    }

    private static string Code(long sessionId) => "#NT" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string Money(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);

    private static (string Description, long Change) Single(List<HistoryLine> lines, long sessionId)
    {
        var line = Assert.Single(lines, line => line.Description.StartsWith(Code(sessionId) + " ", StringComparison.Ordinal));
        return (line.Description, line.Change);
    }
}
