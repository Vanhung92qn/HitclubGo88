namespace Platform.Protocol.LongTu;

/// <summary>
/// Where Long Tu travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub;
/// docs/cong/go88/HOP-DONG-LONG-TU.md §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads
/// <c>[5, {cmd, …}]</c>; the numbers are LTD (T595/LongTuData.ts), the plugin LTR:9 (T595/LongTuRequestHandler.ts) — Hitclub's the same
/// files, line for line (contract §0). 🔴 15000-15008 are Tài Xỉu Live's numbers too, on the LIVE socket: route by zone and plugin, never
/// by <c>cmd</c> (CLAUDE.md §8).
/// <para>
/// This assembly takes no project reference (Platform.Architecture.Tests holds it to that), so a turn and a side are plain numbers here;
/// the host turns them into the game's own (Games.LongTu.Cells, whose numbering this follows).
/// </para>
/// </summary>
public static class LongTuWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "longTuPlugin";

    /// <summary>
    /// The game as the client keys it: <c>GAMEID.LONG_TU = "vgmn_203"</c> (MCH:195). There is NO numeric <c>GAME.LONG_TU</c> — the lobby
    /// tile, the REST calls and the rules image all go by this string (contract §0, §10).
    /// </summary>
    public const string ClientGameKey = "vgmn_203";

    // Client to server (LTR:19-60).
    public const long Subscribe = 15000;
    public const long Unsubscribe = 15001;
    public const long Bet = 15002;
    public const long Chat = 15008;
    public const long Players = 15016;

    // Server to client (LTC:249-283).
    public const long Start = 15005;
    public const long End = 15006;
    public const long UpdateBetting = 15007;
    public const long Seats = 15020;
    public const long Kick = 15021;
    public const long Waiting = 15022;
    public const long NextTurn = 15024;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>. Long Tu has no numeric game id, so never with a <c>c</c>/<c>gId</c> (contract §12).</summary>
    public const long Error = 1;

    /// <summary>
    /// <c>tFB</c>: ALL THREE betting turns together, which the client divides itself — its bar is <c>tFB/1000/3 − 3</c> seconds
    /// (LTC:305-312). 45 s, so 15 s a turn and a bar of 12 s (the first 3 s deal the cards, LTC:480-499).
    /// </summary>
    public const long BettingMilliseconds = 45_000;

    /// <summary><c>tFD</c>: the client stops taking bets this long before the end of ITS bar (LTC:805-807).</summary>
    public const long DenyMilliseconds = 2_000;

    /// <summary>How long the result is shown before the table waits for the next round (contract §4): the client's own animation is ~8 s.</summary>
    public const long ShowMilliseconds = 10_000;

    /// <summary><c>tfS</c> of 15022: how long the table waits for the next round (contract §6.4).</summary>
    public const long WaitMilliseconds = 5_000;

    /// <summary>The paid rounds a table's <c>htr</c> carries, oldest first (contract §6.1).</summary>
    public const int HistoryShown = 100;

    /// <summary>The chat lines a table carries: the client shows the last 30 (<c>countShowChat</c>, LTC:203).</summary>
    public const int ChatShown = 30;

    /// <summary>The betting turns of a round, each with a cell for each side.</summary>
    public const int Turns = 3;

    /// <summary>A cell's side: 1 blue, 2 red (<c>WiningSide</c>, LTD:25-29).</summary>
    public const int Blue = 1;

    public const int Red = 2;

    /// <summary>What a closed cell's <c>bSBId</c>/<c>rSBId</c> is: the client hides its odds and drops the tap (LTC:828; contract §2).</summary>
    public const int ClosedEid = -1;

    private const int TurnFactor = 1000;

    /// <summary>
    /// The cell a client's <c>eid</c> names — <c>(turn + 1) × 1000 + side</c>, the turn encoded because the client only sends a tap whose
    /// <c>⌊eid / 1000⌋</c> is the turn it is on (LTC:827-840) — or false for any other number.
    /// </summary>
    public static bool TryCellOf(long eid, out int turn, out int side)
    {
        turn = (int)((eid / TurnFactor) - 1);
        side = (int)(eid % TurnFactor);
        if (turn is >= 0 && turn < Turns && side is Blue or Red)
        {
            return true;
        }

        (turn, side) = (0, 0);
        return false;
    }

    /// <summary>The client's <c>eid</c> of a cell: turn 0..2, side 1 or 2.</summary>
    public static int EidOf(int turn, int side)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(turn);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(turn, Turns);
        return side is Blue or Red
            ? ((turn + 1) * TurnFactor) + side
            : throw new ArgumentOutOfRangeException(nameof(side), side, "A side is 1 blue or 2 red.");
    }
}
