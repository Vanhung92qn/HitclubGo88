using Games.BauCua;
using Platform.Protocol.BauCua.FourReels;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// What the generation-B Bầu Cua's rounds are played under (docs/cong/go88/HOP-DONG-BAU-CUA.md §0.1, §15; the lead, L-B6): game
/// 2012, the classic version's schedule (32 s), its least stake of 1.000 and its limit on each gate — and four reels, the mini
/// slot whose four alike pop the jackpot (<see cref="ReelLayout.Four"/>).
/// </summary>
internal static class BauCuaFourReelsOptions
{
    /// <summary>Game 2012: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = (short)BauCuaFourReelsWire.GameId;

    /// <summary>
    /// Its virtual table's switches (<see cref="BauCuaBotOptions"/>), a section of its own — unset: the room shows no virtual
    /// table (the lead, 2026-12-16, as 2009), and its narrator tells none.
    /// </summary>
    public const string BotsSection = "BauCua:FourReels:Bots";

    public static BauCuaOptions Production { get; } = new(GameId, RoundSchedule.Default, 1_000, GateLimits.Default, ReelLayout.Four);

    /// <summary>What its guests would say: lines its chat takes, and the family's idle words but those that name Lộc Thú.</summary>
    public static BauCuaChatVoice ChatVoice { get; } = new(BauCuaFourReelsChatCommand.MaxLength, BauCuaChatVoice.Without("Lộc Thú"));
}
