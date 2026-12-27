namespace Platform.Protocol.HacHong;

/// <summary>
/// Where Hắc Hồng travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub;
/// docs/cong/go88/HOP-DONG-HAC-HONG.md §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads
/// <c>[5, {cmd, …}]</c>; the numbers are HHM:72-86 (T120/HHMessage.ts), the plugin HRH:20 (T120/HHRequestHandler.ts) — Hitclub's and
/// Go88's files are byte for byte the same here. No other file of either client uses 5000-5022 with this plugin (contract §0), and the
/// plugin is this game's alone: route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class HacHongWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "redBlackPlugin";

    /// <summary>The game as the client numbers it: <c>GAME.HAC_HONG = 88</c> (MCH:117); its REST keys say <c>vgmn_88</c> (MCH:178; contract §10).</summary>
    public const int ClientGameId = 88;

    // Client to server (HRH:19-70).
    public const long Subscribe = 5000;
    public const long Unsubscribe = 5001;
    public const long Bet = 5002;
    public const long Chat = 5008;
    public const long Rebet = 5010;
    public const long JackpotHistory = 5011;
    public const long Players = 5016;

    // Server to client (HHC:142-197).
    public const long Start = 5005;
    public const long End = 5006;
    public const long UpdateBetting = 5007;
    public const long TopPlayers = 5020;
    public const long Kick = 5021;
    public const long WaitingForStart = 5022;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>, never with a <c>c</c> (contract §6.9).</summary>
    public const long Error = 1;

    /// <summary><c>tFB</c>: the client counts its bets this long from 5005 (<c>timeForBet = 15</c>, HHC:88, 218, 284).</summary>
    public const long BettingMilliseconds = 15_000;

    /// <summary><c>tFD</c>: the client stops taking bets this long before the end of <c>tFB</c> (<c>timeForDeny = 3</c>, HHC:89, 219).</summary>
    public const long DenyMilliseconds = 3_000;

    /// <summary>The players a 5016 page holds at most, whatever the client asks: it asks 25 (HPL:55, 65; contract §6.6).</summary>
    public const int MostPerPage = 25;

    /// <summary>The paid rounds a table's <c>htr</c> carries: the client's road shows the last 96 (HST:19; contract §6.8).</summary>
    public const int HistoryShown = 96;

    /// <summary>The jackpots a 5011 lists, newest first (contract §6.7).</summary>
    public const int JackpotsShown = 50;

    /// <summary>The names a pop's detail panel shows: the first ten (HLD:65; contract §6.7).</summary>
    public const int JackpotNamesShown = 10;

    /// <summary>The entries the felt takes, <c>eid</c> 0..8 — the family's own numbers, nothing to convert (Games.HacHong.BetEntry).</summary>
    public const int Entries = 9;

    /// <summary>The entry of a client's <c>eid</c> — the same number, 0..8; false for any other.</summary>
    public static bool TryEntryOf(long eid, out int entry)
    {
        if (eid is >= 0 and < Entries)
        {
            entry = (int)eid;
            return true;
        }

        entry = 0;
        return false;
    }

    /// <summary>The client's <c>eid</c> of entry <paramref name="entry"/> (0..8).</summary>
    public static int EidOf(int entry) =>
        entry is >= 0 and < Entries ? entry : throw new ArgumentOutOfRangeException(nameof(entry), entry, "An entry is 0 to 8.");
}
