namespace Platform.Protocol.BauCua.Bonus;

/// <summary>
/// Where Bầu Cua Bonus travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub; docs/cong/go88/
/// HOP-DONG-BAU-CUA-BONUS.md §3, §5, §6). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads
/// <c>[5, {cmd, …}]</c>; the numbers are BCM:1-16 (T010/BauCuaBonusMessage.ts), the plugin BRH:14-19 (T010/BauCuaBonusRequestHandler.ts).
/// No other game of the client uses 23000-23026, and its plugin is this game's alone: route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class BauCuaBonusWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "bauCuaBonusPlugin";

    /// <summary>The game as the client numbers it: its REST keys say <c>vgmn_97</c> (contract §10).</summary>
    public const int ClientGameId = 97;

    // Client to server (BRH:23-68).
    public const long Subscribe = 23000;
    public const long Unsubscribe = 23001;
    public const long Bet = 23002;
    public const long Chat = 23008;
    public const long Rebet = 23010;
    public const long Players = 23016;

    // Server to client (BCC:164-221).
    public const long Start = 23005;
    public const long End = 23006;
    public const long UpdateBetting = 23007;
    public const long Seats = 23020;
    public const long Waiting = 23022;
    public const long BonusInfo = 23026;

    /// <summary>The minigame socket's error frame, <c>[5,{cmd:1, mgs}]</c>, never with a <c>c</c> (contract §6.8).</summary>
    public const long Error = 1;

    /// <summary><c>tFB</c>: the client's bar runs this long from 23005 (BCC:74-75, 234-236); the round closes its bets at its end.</summary>
    public const long BettingMilliseconds = 15_000;

    /// <summary><c>tFD</c>: with this little left the client stops sending bets (CDB:61-78).</summary>
    public const long DenyMilliseconds = 3_000;

    /// <summary>The players a 23016 lists at most, whatever <c>pS</c> asks (the client asks 200, BMM:26-31).</summary>
    public const int MostListed = 200;

    // The animal of each generation-B eid (contract §3.1), by the family's gate id (Games.BauCua.Animal: Deer 0, Gourd 1, Rooster 2,
    // Fish 3, Crab 4, Shrimp 5): eid 0 Bầu, 1 Cua, 2 Tôm, 3 Cá, 4 Gà, 5 Nai. The one place the two numberings meet.
    private static readonly int[] GateOfEid = [1, 4, 5, 3, 2, 0];

    private static readonly int[] EidOfGate = Inverse(GateOfEid);

    /// <summary>The family's gate of a client's <c>eid</c>; false for any number not 0..5.</summary>
    public static bool TryGateOf(long eid, out int gate)
    {
        if (eid is >= 0 and <= 5)
        {
            gate = GateOfEid[eid];
            return true;
        }

        gate = -1;
        return false;
    }

    /// <summary>The client's <c>eid</c> of the family's gate (0..5).</summary>
    public static int EidOf(int gate) =>
        gate is >= 0 and <= 5 ? EidOfGate[gate] : throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 0 to 5.");

    private static int[] Inverse(int[] map)
    {
        var inverse = new int[map.Length];
        for (var eid = 0; eid < map.Length; eid++)
        {
            inverse[map[eid]] = eid;
        }

        return inverse;
    }
}
