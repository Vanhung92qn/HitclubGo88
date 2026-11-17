using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// After the C5 jackpot's step B1 (the owner, 2026-11-17), Baccarat 324 and Tài Xỉu JP 327 PAY their pops like Sunwin 305/306 — their rules
/// are <see cref="ILiveJackpotRules"/> and the money tables' game checks are widened to them (V434). The two-tier Xóc Đĩa JP 329 is still in
/// <see cref="LiveJackpotStore.Games"/> from step A (its pops are recorded and its meter shown) but is NOT yet a jackpot rule: it pays nothing
/// until step B2, once a live 329 pop settles which tier its 104 names. This guard keeps 329 display-only until then.
/// <para>
/// 🔴 When step B2 lands it MUST flip three things in the SAME change — this guard (let 329 be a jackpot rule), the
/// <c>ck_live_jackpot_pop_game</c> / <c>ck_live_guest_close_game</c> checks (widen past {305, 306, 324, 327}), and 329's rules (declare the
/// interface with its tier handling). A red here is the tripwire a half-done B2 trips (interface on while the checks are not widened ⇒ a real
/// pop's INSERT rolls back and the round sticks); it is the signal to finish all three, never a test to delete. Run-enforced on the live
/// catalog, so no way the interface is written — a comma, a newline, an alias, a base class — can fool it the way a grep of the source can.
/// </para>
/// </summary>
public sealed class LiveJackpotRulesGuardTests
{
    private static readonly LiveRulesCatalog Catalog = new();

    /// <summary>
    /// The paying jackpot games — Sunwin 305/306 and the single-tier C5 tables 324/327 (step B1) — DO carry the interface. This is the guard's
    /// positive control: a pass of the guard below means the check can tell a jackpot-rules game from a not-yet one, not that it sees nothing.
    /// </summary>
    [Theory]
    [InlineData((short)305)]
    [InlineData((short)306)]
    [InlineData((short)324)]
    [InlineData((short)327)]
    public void The_paying_jackpot_games_rules_are_jackpot_rules(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game));
    }

    /// <summary>The two-tier Xóc Đĩa JP 329 is shown (in <see cref="LiveJackpotStore.Games"/>) but not paid (not a jackpot rule) until step B2.</summary>
    [Theory]
    [InlineData((short)329)]
    public void The_two_tier_C5_jackpot_game_is_shown_but_not_paid_until_step_B2(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        var rules = Catalog.RulesOf(game);
        Assert.NotNull(rules);
        Assert.False(rules is ILiveJackpotRules, $"game {game}'s rules must not be ILiveJackpotRules until the C5 jackpot's step B2 (see this test's summary)");
    }

    /// <summary>
    /// Each paying game's rules read their pool from the right place: Sunwin 305/306 the amount the round OPENED with (fixed, open must equal
    /// result), the single-tier C5 tables 324/327 the amount at its RESULT (the progressive meter frozen at the lock). A game paying the open
    /// meter of a C5 table would pay a ticking mid-bet number and brake every pop as a disagreement.
    /// </summary>
    [Theory]
    [InlineData((short)305, LiveJackpotPoolSource.OpenAmount)]
    [InlineData((short)306, LiveJackpotPoolSource.OpenAmount)]
    [InlineData((short)324, LiveJackpotPoolSource.ResultAmount)]
    [InlineData((short)327, LiveJackpotPoolSource.ResultAmount)]
    public void The_jackpot_games_rules_read_their_pool_from_the_right_place(short game, LiveJackpotPoolSource source)
    {
        Assert.Equal(source, Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game)).PoolSource);
    }
}
