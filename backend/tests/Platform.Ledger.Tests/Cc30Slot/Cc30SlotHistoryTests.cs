using System.Globalization;
using System.Text.RegularExpressions;
using Games.Slots.Cc30;
using Games.Slots.Witcher;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Cc30Slot;

/// <summary>
/// The family's lines in the profile's play history (HistoryRounds.Cc30SlotsAsync; docs/cong/go88/THIET-KE-SLOT-WITCHER.md §9): one a
/// finished session, its code WT and its number, its bet, what it opened in the version's words — the free game, "Săn Tiền Thưởng" —
/// and what the whole session moved; a session still open has no line yet.
/// </summary>
public sealed class Cc30SlotHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_finished_session_is_one_line_in_the_witchers_words_and_an_open_one_none_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Cc30SlotWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var player = await game.Players.PlayerAsync(Funds, Ct);

        // A paid spin that pays nothing, at the fifth level (100,000) and at the first (1,000).
        await game.OrderAsync(player, WitcherOrders.Nothing, null);
        var lost = await game.SpinAsync(player, "50", Ct);
        await game.OrderAsync(player, WitcherOrders.Nothing, null);
        var small = await game.SpinAsync(player, "10", Ct);

        // The twin swords on all five reels: the jackpot pops on the paid spin itself, which ends the session there.
        await game.OrderAsync(player, WitcherOrders.Jackpot, JackpotTier.Grand);
        var popped = await game.SpinAsync(player, "50", Ct);
        Assert.True(popped.Finished);

        // Three Scatters: eight free spins, played out.
        await game.OrderAsync(player, WitcherOrders.FreeGame, null);
        var freed = await game.SpinAsync(player, "50", Ct);
        Assert.False(freed.Finished);
        await game.PlayOutAsync(player, 0, Ct);

        // One left open, its free spins unplayed: no line yet.
        await game.OrderAsync(player, WitcherOrders.FreeGame, null);
        var open = await game.SpinAsync(player, "50", Ct);
        Assert.False(open.Finished);

        var lines = (await history.ReadPageAsync(player.Id, 0, 50, Ct)).ToList();
        Assert.All(lines, line => Assert.Equal("The Witcher", line.Service));
        Assert.DoesNotContain(lines, line => line.Description.StartsWith(Code(open.SessionId), StringComparison.Ordinal));

        Assert.Equal((Code(lost.SessionId) + " - Cược 100,000, Thua 100,000", -100_000L), Single(lines, lost.SessionId));
        Assert.Equal((Code(small.SessionId) + " - Cược 1,000, Thua 1,000", -1_000L), Single(lines, small.SessionId));

        var (pop, popNet) = Single(lines, popped.SessionId);
        Assert.Equal(Code(popped.SessionId) + " - Cược 100,000, Kết quả : Săn Tiền Thưởng - nổ hũ GRAND, Thắng " + Money(popNet), pop);
        Assert.True(popNet > 0, "The jackpot pays more than its spin cost.");

        // A free game may itself land the swords on all five reels, seldom: the line then says both.
        var (free, freeNet) = Single(lines, freed.SessionId);
        Assert.Matches(
            new Regex(
                "^" + Regex.Escape(Code(freed.SessionId) + " - Cược 100,000, Kết quả : Vòng miễn phí")
                + "(, Săn Tiền Thưởng - nổ hũ GRAND)?, (Thắng|Thua) " + Regex.Escape(Money(Math.Abs(freeNet))) + "$"),
            free);
    }

    private static string Code(long sessionId) => "#WT" + sessionId.ToString(CultureInfo.InvariantCulture);

    private static string Money(long amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);

    private static (string Description, long Change) Single(List<HistoryLine> lines, long sessionId)
    {
        var line = Assert.Single(lines, line => line.Description.StartsWith(Code(sessionId) + " ", StringComparison.Ordinal));
        return (line.Description, line.Change);
    }
}
