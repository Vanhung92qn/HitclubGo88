namespace Platform.Protocol.TamHoa;

/// <summary>
/// Where Tam Hoa travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub; docs/cong/go88/HOP-DONG-TAM-HOA.md
/// §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads <c>[5, {cmd, …}]</c>; the numbers are
/// DMS:2-11 (T053/DWMessage.ts), the plugin DRH:20 (T053/DWRequestHandler.ts) — Hitclub's the same files. No other file of either client
/// uses 11000-11023 (contract §0), and the plugin is this game's alone: route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class TamHoaWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "dynastyWheelPlugin";

    /// <summary>The game as the client numbers it: <c>GAME.TAM_HOA = 89</c> (MCH:124); its REST keys say <c>vgmn_89</c> (MCH:197; contract §10).</summary>
    public const int ClientGameId = 89;

    // Client to server (DRH:19-71).
    public const long Subscribe = 11000;
    public const long Unsubscribe = 11001;
    public const long Bet = 11002;
    public const long Chat = 11008;
    public const long Rebet = 11010;
    public const long JackpotHistory = 11011;
    public const long Players = 11016;

    // Server to client (DWC:183-247).
    public const long Start = 11005;
    public const long End = 11006;
    public const long UpdateBetting = 11007;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>, never with a <c>c</c> (contract §6.9).</summary>
    public const long Error = 1;

    /// <summary><c>tFB</c>: the client counts its bets this long from 11005 (<c>timeForBet = 15</c>, DWC:114, 264; the lead, question 4).</summary>
    public const long BettingMilliseconds = 15_000;

    /// <summary><c>tFD</c>: the client stops taking bets this long before the end of <c>tFB</c> (<c>timeForDeny = 5</c>, DWC:115, 265; DCB:87-94).</summary>
    public const long DenyMilliseconds = 5_000;

    /// <summary><c>tFP</c>: the result shows this long after 11006 (<c>timePayOut = 28</c>, DWC:129, 448-450).</summary>
    public const long ShowMilliseconds = 28_000;

    /// <summary>
    /// The players a 11016 page holds at most: the rows the client draws on one and counts its pages by (<c>DW_PopupPlayerList.prefab:973</c>),
    /// though it asks 25 (DPL:49-68). Pages of 25 would leave every twenty-fifth player out and its last page empty now and then — an empty page
    /// it cannot leave (contract §6.6, TH3).
    /// </summary>
    public const int MostPerPage = 24;

    /// <summary>The paid rounds a table's <c>htr</c> carries: the client shows the last 98 (DPS:21-31; contract §6.8).</summary>
    public const int HistoryShown = 100;

    /// <summary>The jackpots a 11011 lists, newest first (contract §6.7).</summary>
    public const int JackpotsShown = 50;

    /// <summary>The gates of the wheel: <c>eid</c> 1 red, 2 green, 3 blue (FIRE comps 408, 411, 414; <c>lsBetMoneyInfo[eid − 1]</c>, DWC:389, 469).</summary>
    public const int Gates = 3;

    /// <summary>The gate of a client's <c>eid</c> — the same number, 1..3; false for any other.</summary>
    public static bool TryGateOf(long eid, out int gate)
    {
        if (eid is >= 1 and <= Gates)
        {
            gate = (int)eid;
            return true;
        }

        gate = 0;
        return false;
    }

    /// <summary>The client's <c>eid</c> of gate <paramref name="gate"/> (1..3).</summary>
    public static int EidOf(int gate) =>
        gate is >= 1 and <= Gates ? gate : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 1 to 3.");
}
