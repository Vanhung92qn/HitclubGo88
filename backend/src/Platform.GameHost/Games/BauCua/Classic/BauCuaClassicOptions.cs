using Games.BauCua;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// What Bau Cua Classic's rounds are played under (docs/THIET-KE-BAU-CUA.md §12; owner, 2026-10-16: Loc Thu's rules and
/// money): game 12, Loc Thu's schedule (32 s, measured on the live table), a least stake of 1.000 and the default limit on each
/// gate.
/// </summary>
internal static class BauCuaClassicOptions
{
    /// <summary>Game 12: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = (short)BauCuaClassicWire.GameId;

    /// <summary>Its virtual table's switches (<see cref="BauCuaBotOptions"/>): a section of its own, beside Loc Thu's.</summary>
    public const string BotsSection = "BauCua:Classic:Bots";

    public static BauCuaOptions Production { get; } = new(GameId, RoundSchedule.Default, 1_000, GateLimits.Default);

    /// <summary>
    /// What its guests say: lines its chat box takes (150, <see cref="BauCuaClassicChatCommand.MaxLength"/>), and the family's idle
    /// words but those that name Lộc Thú — a game it is not.
    /// </summary>
    public static BauCuaChatVoice ChatVoice { get; } = new(BauCuaClassicChatCommand.MaxLength, BauCuaChatVoice.Without("Lộc Thú"));
}
