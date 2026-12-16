using Games.BauCua;
using Games.BauCua.Bonus;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.GameHost.Games.BauCua.Bonus;

/// <summary>
/// What Bầu Cua Bonus's rounds are played under (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §4, §8; the lead's answers of 2026-12-16):
/// game 3012, a round of 34 s, a least stake of 1.000, the family's limit on each gate judged at the most a coin can get back here, and
/// the approved bonus table — none until the owner approves one (A16): until then no round opens (<see cref="BonusSetting.Plays"/>).
/// </summary>
internal static class BauCuaBonusOptions
{
    /// <summary>Game 3012: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = BauCuaBonusGame.GameId;

    /// <summary>Its virtual table's switches (<see cref="BauCuaBotOptions"/>): a section of its own. Nothing of it is shown (the lead: off).</summary>
    public const string BotsSection = "BauCua:Bonus:Bots";

    public const long MinimumStake = 1_000;

    /// <summary>The most one player may hold on one gate (contract §6.8, "Mức cược tối đa mỗi cửa là 100.000.000.").</summary>
    public const long GateLimit = 100_000_000;

    /// <summary>
    /// The round's phases (contract §4), T being its 23005: 2 s from its open to its bets (the 23022 before), 15 s of bets (<c>tFB</c>),
    /// 3.5 s from the close — the cells drawn and told — to the reveal, 0.5 s to the settlement (T + 19 s: 23006 after its COMMIT), and
    /// 13 s for the client's bowl, chips and "+wm" (≥ 13 s, §4) before the round ends (T + 32 s: 23022) and the next opens.
    /// </summary>
    public static RoundSchedule Schedule { get; } = new(
        start: TimeSpan.FromSeconds(2),
        betting: TimeSpan.FromMilliseconds(BauCuaBonusWire.BettingMilliseconds),
        locked: TimeSpan.FromMilliseconds(3_500),
        reveal: TimeSpan.FromMilliseconds(500),
        finish: TimeSpan.FromSeconds(13));

    /// <summary>The approved bonus table: none yet (contract §2 waits for the owner, A16).</summary>
    public static BonusSetting Setting { get; } = new(null);

    public static BauCuaOptions Production { get; } = new(
        GameId,
        Schedule,
        MinimumStake,
        new GateLimits([.. Enumerable.Repeat(GateLimit, Gates.Count)], Setting.HighestReturn),
        Reels: ReelLayout.None,
        Bonus: Setting);

    /// <summary>What its guests would say, were its chat on: lines its chat box takes, the family's idle words but Lộc Thú's.</summary>
    public static BauCuaChatVoice ChatVoice { get; } = new(BauCuaBonusChatCommand.MaxLength, BauCuaChatVoice.Without("Lộc Thú"));
}
