namespace Platform.Protocol.BatMon;

/// <summary>
/// Where Bát Môn travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub; docs/cong/go88/HOP-DONG-BAT-MON.md
/// §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads <c>[5, {cmd, …}]</c>; the numbers are
/// DEG:30-41 (T058/DefineEightGate.ts), the plugin EGR:23 (T058/EightGateRequestHandler.ts) — Hitclub's the same files. No other game of the
/// client uses 6000-6026 under this plugin, and the plugin is this game's alone: route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class BatMonWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "eightGatesPlugin";

    /// <summary>The game as the client numbers it: its REST keys say <c>vgmn_99</c> (contract §10).</summary>
    public const int ClientGameId = 99;

    // Client to server (EGR:28-85).
    public const long Subscribe = 6000;
    public const long Unsubscribe = 6001;
    public const long Bet = 6002;
    public const long Chat = 6008;
    public const long Rebet = 6010;
    public const long JackpotHistory = 6011;
    public const long Players = 6016;

    // Server to client (EGC:311-378).
    public const long Start = 6005;
    public const long End = 6006;
    public const long UpdateBetting = 6007;
    public const long BonusEntries = 6026;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>, never with a <c>c</c> (contract §6.10).</summary>
    public const long Error = 1;

    /// <summary><c>tFB</c>: the client counts its bets this long from 6005 (EGC:120, 426-427); the server closes 3 s before its end.</summary>
    public const long BettingMilliseconds = 25_000;

    /// <summary><c>tFD</c>: read by the client and used nowhere (EGC:428); sent as its own default.</summary>
    public const long DenyMilliseconds = 3_000;

    /// <summary><c>tFP</c>: the wheels spin 10 s of it, the result shows the rest (EGC:122, 334-337).</summary>
    public const long ShowMilliseconds = 18_000;

    /// <summary><c>tfjpA</c>: the dragon of a round that popped the jackpot, added to <see cref="ShowMilliseconds"/> (EGC:338, 564-578).</summary>
    public const long JackpotShowMilliseconds = 5_000;

    /// <summary>The players a 6016 page holds: the client asks 25 and shows 25 (PLU:31, 61).</summary>
    public const int PageSize = 25;

    /// <summary>The paid rounds a table's <c>htr</c> carries: the client keeps the last 68 (ESH:49-60).</summary>
    public const int HistoryShown = 68;

    /// <summary>The jackpots a 6011 lists, newest first (contract §6.8).</summary>
    public const int JackpotsShown = 50;

    /// <summary>The client's <c>eid</c> of gate 0: gates 0..7 are eid 100..107 (contract §1).</summary>
    public const int FirstEid = 100;

    /// <summary>The gates of a wheel.</summary>
    public const int Gates = 8;

    /// <summary>The gate (0..7) of a client's <c>eid</c>; false for any number not 100..107.</summary>
    public static bool TryGateOf(long eid, out int gate)
    {
        if (eid is >= FirstEid and < FirstEid + Gates)
        {
            gate = (int)(eid - FirstEid);
            return true;
        }

        gate = -1;
        return false;
    }

    /// <summary>The client's <c>eid</c> of gate <paramref name="gate"/> (0..7).</summary>
    public static int EidOf(int gate) =>
        gate is >= 0 and < Gates ? FirstEid + gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 7.");
}
