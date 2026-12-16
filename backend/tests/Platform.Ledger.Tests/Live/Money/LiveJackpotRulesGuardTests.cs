using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// After the C5 jackpot's step B1 (the owner, 2026-11-17: shared as Sunwin's own Live tables were), Baccarat 324 and Tài Xỉu JP 327 PAY their
/// pops — their rules are <see cref="ILiveJackpotRules"/> and the money tables' game checks are widened to them (V434). Every jackpot game of
/// <see cref="LiveJackpotStore.Games"/> pays; a game that joins it later (shown first, paid later) starts on the shown-only side of this guard.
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

    private static readonly short[] PayingGames = [324, 327];

    /// <summary>
    /// The paying jackpot games — the C5 tables 324 and 327 (step B1) — DO carry the interface, and they are every jackpot game there is: none
    /// is left shown but not paid.
    /// </summary>
    [Theory]
    [InlineData((short)324)]
    [InlineData((short)327)]
    public void The_paying_jackpot_games_rules_are_jackpot_rules(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game));
    }

    [Fact]
    public void The_paying_jackpot_games_are_those_two()
    {
        Assert.Equal(PayingGames, LiveJackpotStore.Games.Order());
    }

    /// <summary>
    /// No live game outside the jackpot games carries the interface: the driver gives a jackpot store only to the games
    /// <see cref="LiveJackpotStore.Games"/> names, so such rules would be a pop rule nobody decides on — a rule written ahead of its step. The
    /// control: the two jackpot games are seen to carry it above, and the others asked here are not none.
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
    /// Each paying game's rules read their pool from the right place: the C5 tables 324/327 the amount at its RESULT (the progressive meter
    /// frozen at the lock). A game paying the open meter of a C5 table would pay a ticking mid-bet number and brake every pop.
    /// </summary>
    [Theory]
    [InlineData((short)324, LiveJackpotPoolSource.ResultAmount)]
    [InlineData((short)327, LiveJackpotPoolSource.ResultAmount)]
    public void The_jackpot_games_rules_read_their_pool_from_the_right_place(short game, LiveJackpotPoolSource source)
    {
        Assert.Equal(source, Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game)).PoolSource);
    }
}
