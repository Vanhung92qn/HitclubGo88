using Games.RongHo;
using Platform.Protocol.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// What Rồng Hổ's rounds are played under (docs/THIET-KE-RONG-HO.md §3; owner Q1/Q2, 2026-10-28): game 507, the schedule tuned
/// to the client's own countdown, a least stake of 1.000 and 100,000,000 on each gate.
/// </summary>
internal static class RongHoGame
{
    /// <summary>Game 507: its rounds' game_id, and the key its own parts are registered under (<see cref="RongHoHosting"/>).</summary>
    public const short GameId = (short)RongHoWire.GameId;

    public static RongHoOptions Production { get; } = new(GameId, RoundSchedule.Default, 1_000, GateLimits.Default);

    /// <summary>What its guests say: lines its chat box takes (65, <see cref="RongHoChatCommand.MaxLength"/>), the game's idle words.</summary>
    public static RongHoChatVoice ChatVoice { get; } = new(RongHoChatCommand.MaxLength, RongHoChatComposer.IdleWords);
}
