using Platform.Core.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The three C5 jackpot tables — Baccarat 324, Tài Xỉu JP 327, Xóc Đĩa JP 329 — are in <see cref="LiveJackpotStore.Games"/> from step A,
/// so the pop recorder logs their Sunwin pops and the lobby shows their meter, but their rules are NOT yet <see cref="ILiveJackpotRules"/>:
/// <c>LiveHosting.HasJackpot</c> is false for them, the money decision never runs, and a pop is display-only — no coins, and no
/// reconciliation violation (the reconciliation takes only the games whose rules are jackpot rules). This guard keeps that true until the
/// C5 jackpot's money (step B) is deliberately turned on.
/// <para>
/// 🔴 When step B lands it MUST flip three things in the SAME change — this guard (let the three be jackpot rules), the
/// <c>ck_live_jackpot_pop_game</c> CHECK of V389 (widen past {305, 306}), and each game's rules (declare the interface). A red here is the
/// tripwire a half-done B trips (interface on while the CHECK is not widened ⇒ a real pop's INSERT rolls back and the round sticks); it is
/// the signal to finish all three, never a test to delete. Run-enforced on the live catalog, so no way the interface is written — a comma,
/// a newline, an alias, a base class — can fool it the way a grep of the source can.
/// </para>
/// </summary>
public sealed class LiveJackpotRulesGuardTests
{
    private static readonly LiveRulesCatalog Catalog = new();

    /// <summary>
    /// Positive control: the money jackpot games 305 and 306 DO carry the interface, so a pass of the guard below means the check can tell a
    /// jackpot-rules game from a not-yet one — not that it sees nothing (a check that cannot see its known case proves nothing of the rest).
    /// </summary>
    [Theory]
    [InlineData((short)305)]
    [InlineData((short)306)]
    public void The_money_jackpot_games_rules_are_jackpot_rules(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        Assert.IsAssignableFrom<ILiveJackpotRules>(Catalog.RulesOf(game));
    }

    /// <summary>The C5 jackpot tables are shown (in <see cref="LiveJackpotStore.Games"/>) but not paid (not jackpot rules) until step B.</summary>
    [Theory]
    [InlineData((short)324)]
    [InlineData((short)327)]
    [InlineData((short)329)]
    public void The_C5_jackpot_games_are_shown_but_not_paid_until_step_B(short game)
    {
        Assert.Contains(game, LiveJackpotStore.Games);
        var rules = Catalog.RulesOf(game);
        Assert.NotNull(rules);
        Assert.False(rules is ILiveJackpotRules, $"game {game}'s rules must not be ILiveJackpotRules until the C5 jackpot's step B (see this test's summary)");
    }
}
