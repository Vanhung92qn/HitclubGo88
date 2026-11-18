using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// After the C5 jackpot's steps B1 and B2 (the owner, 2026-11-17 and 2026-11-18: shared as 305/306), Baccarat 324, Tài Xỉu JP 327 and the
/// two-tier Xóc Đĩa JP 329 PAY their pops like Sunwin 305/306 — their rules are <see cref="ILiveJackpotRules"/> and the money tables' game
/// checks are widened to them (V434, V435). Every jackpot game of <see cref="LiveJackpotStore.Games"/> now pays; a game that joins it later
/// (shown first, paid later, as 329 was) starts on the shown-only side of this guard.
/// <para>
/// 🔴 A game moves to the paying side by flipping three things in the SAME change: this guard, the <c>ck_live_jackpot_pop_game</c> /
/// <c>ck_live_guest_close_game</c> checks (LiveGameListTests reads them against this list), and the game's rules (declare the interface with
/// its pool source). A red here is the tripwire a half-done flip trips (interface on while the checks are not widened ⇒ a real pop's INSERT
/// rolls back and the round sticks); it is the signal to finish all three, never a test to delete. Run-enforced on the live catalog, so no
/// way the interface is written — a comma, a newline, an alias, a base class — can fool it the way a grep of the source can.
/// </para>
/// </summary>
public sealed class LiveJackpotRulesGuardTests
{
    private static readonly LiveRulesCatalog Catalog = new();

    /// <summary>
    /// The paying jackpot games — Sunwin 305/306 and the C5 tables 324/327 (step B1) and 329 (step B2) — DO carry the interface, and they are
    /// every jackpot game there is: none is left shown but not paid.
    /// </summary>
    [Theory]
    [InlineData((short)305)]
    [InlineData((short)306)]
    [InlineData((short)324)]
    [InlineData((short)327)]
    [InlineData((short)329)]
    public void The_paying_jackpot_games_rules_are_jackpot_rules(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game));
    }

    /// <summary>
    /// No live game outside the jackpot games carries the interface: the driver gives a jackpot store only to the games
    /// <see cref="LiveJackpotStore.Games"/> names, so such rules would be a pop rule nobody decides on — a rule written ahead of its step. The
    /// control: the five jackpot games are seen to carry it above, and the others asked here are not none.
    /// </summary>
    [Fact]
    public void No_other_live_game_has_jackpot_rules()
    {
        var others = Platform.Infrastructure.Games.Live.LiveFakeFeed.Games
            .Select(game => (short)game)
            .Where(game => !LiveJackpotStore.Games.Contains(game))
            .ToArray();
        Assert.NotEmpty(others);
        Assert.All(others, game => Assert.False(Catalog.RulesOf(game) is ILiveJackpotRules, $"game {game}'s rules are jackpot rules, but it is no jackpot game"));
    }

    /// <summary>
    /// Each paying game's rules read their pool from the right place: Sunwin 305/306 the amount the round OPENED with (fixed, open must equal
    /// result), the C5 tables 324/327/329 the amount at its RESULT (the progressive meter frozen at the lock; for 329 the popped tier's). A game
    /// paying the open meter of a C5 table would pay a ticking mid-bet number — 329's the GRAND's on a MINOR pop — and brake every pop.
    /// </summary>
    [Theory]
    [InlineData((short)305, LiveJackpotPoolSource.OpenAmount)]
    [InlineData((short)306, LiveJackpotPoolSource.OpenAmount)]
    [InlineData((short)324, LiveJackpotPoolSource.ResultAmount)]
    [InlineData((short)327, LiveJackpotPoolSource.ResultAmount)]
    [InlineData((short)329, LiveJackpotPoolSource.ResultAmount)]
    public void The_jackpot_games_rules_read_their_pool_from_the_right_place(short game, LiveJackpotPoolSource source)
    {
        Assert.Equal(source, Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game)).PoolSource);
    }
}
