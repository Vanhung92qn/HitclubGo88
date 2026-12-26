namespace Platform.Protocol.RussianRoulette;

/// <summary>
/// Where Russian Roulette travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub;
/// docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads
/// <c>[5, {cmd, …}]</c>; the numbers are DEF (T666/RRDefine.ts), the plugin REQ:3 (T661/RRRequestHandle.ts) — Hitclub's the same files, one
/// folder up. No other file of either client uses the plugin <c>roulettePlugin</c> (contract §0): route by zone and plugin first
/// (CLAUDE.md §8).
/// </summary>
public static class RussianRouletteWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "roulettePlugin";

    /// <summary>
    /// The game as the client numbers it: <c>RUSSIAN_ROULETTE = 98</c> (T642/MessageCardGameHandler.ts:123); its REST keys say
    /// <c>vgmn_98</c> (:196; contract §10).
    /// </summary>
    public const int ClientGameId = 98;

    // Client to server (DEF; REQ:15-67).
    public const long Subscribe = 8000;
    public const long Unsubscribe = 8001;
    public const long Bet = 8002;
    public const long Chat = 8008;
    public const long Rebet = 8010;
    public const long JackpotHistory = 8011;
    public const long Players = 8016;

    // Server to client (DEF; RSP:8-42).
    public const long Start = 8005;
    public const long End = 8006;
    public const long UpdateBetting = 8007;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>, never with a <c>c</c> (contract §6.10).</summary>
    public const long Error = 1;

    /// <summary><c>tFB</c>: the client counts its bets this long from 8005 (UI:119; CDB:23-31; contract §4).</summary>
    public const long BettingMilliseconds = 20_000;

    /// <summary><c>tFD</c>: the client stops taking bets this long before the end of <c>tFB</c> (CDB:66-69; contract §4).</summary>
    public const long DenyMilliseconds = 3_000;

    /// <summary>The players an 8016 page holds at most, whatever the client asks: it asks 10, then 9 (MENU:35; PLS:16; contract §6.7).</summary>
    public const int MostPerPage = 25;

    /// <summary>The paid rounds a table's <c>htr</c> carries: the popup shows 100 (PST:134; contract §6.1).</summary>
    public const int HistoryShown = 100;

    /// <summary>The jackpots an 8011 lists, newest first (contract §6.8).</summary>
    public const int JackpotsShown = 50;

    /// <summary>
    /// The gates of the table, in the order every <c>bs</c> carries them: green 10, red 11, then the chambers 1..6
    /// (SCN: eight <c>RRBetItem</c>, <c>betId</c> 10, 11, 1..6; contract §1). The same numbers as <c>Games.RussianRoulette.Entries.All</c>,
    /// which this assembly may not reference.
    /// </summary>
    public static readonly IReadOnlyList<int> Eids = [10, 11, 1, 2, 3, 4, 5, 6];

    /// <summary>The green gunman's gate, the table's left (TYPE:13-22).</summary>
    public const int Green = 10;

    /// <summary>The red gunman's gate, the table's right (TYPE:13-22).</summary>
    public const int Red = 11;

    /// <summary>The chambers of the cylinder, 1..6 (END:314, 332).</summary>
    public const int Chambers = 6;

    /// <summary>The pictures a jackpot reel can stop on: <c>jp_green_1..6</c> then <c>jp_red_1..6</c> (SCN: <c>resultSprites</c> 12).</summary>
    public const int JackpotSymbols = 12;

    /// <summary>How long the jackpot's reels hold the show, in a round that popped (<c>tfjpA</c>; contract §4).</summary>
    public const long JackpotShowMilliseconds = 7_000;

    /// <summary>Whether <paramref name="eid"/> is one of the table's eight gates.</summary>
    public static bool IsEid(long eid) => eid is Green or Red || (eid >= 1 && eid <= Chambers);

    /// <summary>The index of <paramref name="eid"/> in <see cref="Eids"/>; −1 for anything else.</summary>
    public static int IndexOf(long eid) => eid switch
    {
        Green => 0,
        Red => 1,
        >= 1 and <= Chambers => (int)eid + 1,
        _ => -1,
    };
}
