using Games.BauCua;
using Platform.Protocol.BauCua.LocThu;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>
/// What Bau Cua Loc Thu's rounds are played under (docs/THIET-KE-BAU-CUA.md §4.1–4.2, owner approved 2026-10-15): game 16,
/// the live table's schedule, a least stake of 1.000 and the default limit on each gate.
/// </summary>
internal static class BauCuaLocThuOptions
{
    /// <summary>Game 16: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = (short)BauCuaLocThuWire.GameId;

    public static BauCuaOptions Production { get; } = new(GameId, RoundSchedule.Default, 1_000, GateLimits.Default, Reels: ReelLayout.Two);

    /// <summary>What its guests say: lines its chat box takes (200, <see cref="BauCuaLocThuChatCommand.MaxLength"/>), every idle word of the family.</summary>
    public static BauCuaChatVoice ChatVoice { get; } = new(BauCuaLocThuChatCommand.MaxLength, BauCuaChatComposer.IdleWords);
}
