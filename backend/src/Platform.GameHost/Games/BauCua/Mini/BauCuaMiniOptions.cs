using Games.BauCua;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// What Bầu Cua Mini's rounds are played under (4012, the Ktek bundle <c>ktmn_5998</c>;
/// docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §5): the family's classic paytable and the family's schedule, the client's own least
/// stake and its own cap, no mini slot, and a six-digit lucky number with every round — the only version that draws one.
/// </summary>
internal static class BauCuaMiniOptions
{
    /// <summary>Game 4012: its rounds' game_id, and the key its own parts are registered under (<see cref="BauCuaHosting"/>).</summary>
    public const short GameId = BauCuaMiniWire.GameId;

    /// <summary>
    /// Its virtual table's switches (<see cref="BauCuaBotOptions"/>), a section of its own: the compose file keeps <c>Enabled</c>
    /// alone (the owner, 2026-12-26); the rest is 4012's row of the bot settings.
    /// </summary>
    public const string BotsSection = "BauCua:Mini:Bots";

    /// <summary>
    /// 🔴 The cap is the client's own, on EVERY gate (CFG:12 <c>BETTING_VALUE.max</c> = 1,000,000,000). The client counts it over
    /// the whole round while the family counts it per gate, so the server's cap is the looser of the two: a player who covered
    /// all six gates to the client's cap is inside every gate's. What binds first is the client, and after it the wallet — no
    /// round of this game can be worth more than six caps, which stays JavaScript-safe at the highest return (4 ×).
    /// </summary>
    public static GateLimits Limits { get; } = new([.. Enumerable.Repeat(BauCuaMiniWire.MostPerRound, Gates.Count)]);

    public static BauCuaOptions Production { get; } = new(
        GameId,
        RoundSchedule.Default,
        BauCuaMiniWire.LeastStake,
        Limits,
        DrawsLuckyNumber: true);

    /// <summary>
    /// What its guests say: the family's idle words but those that name Lộc Thú, cut to the 40 characters this chat box takes
    /// (ChatPopupController5998 <c>_validateContent</c>). No client line to leave out and no emotion: this bundle's popup is a
    /// text box alone — it has no quick-line buttons, and <c>_parseChatData</c> reads only <c>senderName</c> and
    /// <c>content</c> (CHAT:87-91), so a <c>:N</c> emotion would be drawn as those two characters.
    /// </summary>
    public static BauCuaChatVoice ChatVoice { get; } =
        new(BauCuaMiniWire.ChatLineLength, BauCuaChatVoice.Without("Lộc Thú"));
}
