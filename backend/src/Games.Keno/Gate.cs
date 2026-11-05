namespace Games.Keno;

/// <summary>
/// The twenty side gates, numbered as the client numbers them (Config3995.ts MAP_BET_BOX 1..20; the box of each sits where the rules
/// image draws it — scene R3995L, node BetBox/&lt;name&gt;, docs/HOP-DONG-KENO.md §8.2). Every one is decided by the ten balls' total and
/// how many of them are low (1..20) alone.
/// </summary>
public enum GateKind
{
    /// <summary>"TÀI": total above 205.</summary>
    Tai = 1,

    /// <summary>"XỈU": total below 205.</summary>
    Xiu = 2,

    /// <summary>"ĐIỂM 205": total exactly 205.</summary>
    Exact205 = 3,

    /// <summary>"RỒNG": the total's tens digit above its units digit (164: 6 &gt; 4).</summary>
    Dragon = 4,

    /// <summary>"HỔ": the tens digit below the units digit (246: 4 &lt; 6).</summary>
    Tiger = 5,

    /// <summary>"HÒA": the two digits equal (355).</summary>
    DragonTigerTie = 6,

    /// <summary>"TRÊN": more than five balls of 21..40.</summary>
    Up = 7,

    /// <summary>"DƯỚI": more than five balls of 1..20.</summary>
    Down = 8,

    /// <summary>"GIỮA": five of each half.</summary>
    Middle = 9,

    /// <summary>"CHẴN": an even total.</summary>
    Even = 10,

    /// <summary>"LẺ": an odd total.</summary>
    Odd = 11,

    /// <summary>"KIM": total 55..163.</summary>
    Metal = 12,

    /// <summary>"MỘC": total 164..187.</summary>
    Wood = 13,

    /// <summary>"THỦY": total 188..222.</summary>
    Water = 14,

    /// <summary>"HỎA": total 223..246.</summary>
    Fire = 15,

    /// <summary>"THỔ": total 247..355.</summary>
    Earth = 16,

    /// <summary>"LẺ TÀI": above 205 and odd.</summary>
    TaiOdd = 17,

    /// <summary>"CHẴN TÀI": above 205 and even.</summary>
    TaiEven = 18,

    /// <summary>"LẺ XỈU": below 205 and odd.</summary>
    XiuOdd = 19,

    /// <summary>"CHẴN XỈU": below 205 and even.</summary>
    XiuEven = 20,
}

/// <summary>
/// The gates' rules, as the client's rules image words them (resources/popups/Help_Info/content_huongdan.jpg, docs/HOP-DONG-KENO.md
/// §8.2): "Khi kết quả là ĐIỂM 205 tụ Tài/Xỉu, và cược xiên trong Chẵn Xỉu, Chẵn Tài, Lẻ Xỉu, Lẻ Tài sẽ được tính là thua" — a total of
/// 205 is neither above nor below, so those six lose by their own words; even/odd, the elements and the dragon's digits read the
/// total as it is. Pure.
/// </summary>
public static class Gates
{
    /// <summary>The middle total: the rules' "205", the dividing line of Tài and Xỉu.</summary>
    public const int Middle = 205;

    /// <summary>
    /// The client's 21st key, <c>numbers</c>: no box on the table — the key of the tickets' limit in <c>mxa</c> (PopupHelp3995.ts:179-186) and
    /// the gate a ticket's payout names in <c>prd</c>, which the client skips (FinishState3995.ts:114).
    /// </summary>
    public const int TicketGate = 21;

    private static readonly GateKind[] AllGates = [.. Enum.GetValues<GateKind>().Order()];

    /// <summary>The twenty gates, ascending.</summary>
    public static IReadOnlyList<GateKind> All => AllGates;

    public static bool IsValid(int gateId) => gateId is >= 1 and <= 20;

    public static GateKind Of(int gateId) =>
        IsValid(gateId) ? (GateKind)gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate is 1 to 20.");

    /// <summary>Whether <paramref name="gate"/> wins on ten balls of this total with this many low ones.</summary>
    public static bool Wins(GateKind gate, int total, int lowCount)
    {
        var tens = total / 10 % 10;
        var units = total % 10;
        return gate switch
        {
            GateKind.Tai => total > Middle,
            GateKind.Xiu => total < Middle,
            GateKind.Exact205 => total == Middle,
            GateKind.Dragon => tens > units,
            GateKind.Tiger => tens < units,
            GateKind.DragonTigerTie => tens == units,
            GateKind.Up => Balls.Drawn - lowCount > 5,
            GateKind.Down => lowCount > 5,
            GateKind.Middle => lowCount == 5,
            GateKind.Even => total % 2 == 0,
            GateKind.Odd => total % 2 == 1,
            GateKind.Metal => total is >= 55 and <= 163,
            GateKind.Wood => total is >= 164 and <= 187,
            GateKind.Water => total is >= 188 and <= 222,
            GateKind.Fire => total is >= 223 and <= 246,
            GateKind.Earth => total is >= 247 and <= 355,
            GateKind.TaiOdd => total > Middle && total % 2 == 1,
            GateKind.TaiEven => total > Middle && total % 2 == 0,
            GateKind.XiuOdd => total < Middle && total % 2 == 1,
            GateKind.XiuEven => total < Middle && total % 2 == 0,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
        };
    }

    public static bool Wins(GateKind gate, Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return Wins(gate, draw.Total, draw.LowCount);
    }

    /// <summary>Every gate the draw wins, ascending — whether anyone bet on it or not: the client's <c>gwr</c>.</summary>
    public static IReadOnlyList<int> Winning(Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return [.. AllGates.Where(gate => Wins(gate, draw)).Select(gate => (int)gate)];
    }

    /// <summary>The box's name in the client (Config3995.ts MAP_BET_BOX): its node in the scene and in the rules popup.</summary>
    public static string BoxName(GateKind gate) => gate switch
    {
        GateKind.Up => "most_up",
        GateKind.Down => "most_down",
        _ => ResultName(gate),
    };

    /// <summary>
    /// The gate's name in a result (Config3995.ts TYPE_RESULT): what the bet history popup reads a bet's <c>code</c> as
    /// (PopupHistory3995.ts:358-365) — the box's name, but "up" and "down" for Trên and Dưới.
    /// </summary>
    public static string ResultName(GateKind gate) => gate switch
    {
        GateKind.Tai => "big",
        GateKind.Xiu => "small",
        GateKind.Exact205 => "tie",
        GateKind.Dragon => "dragon",
        GateKind.Tiger => "tiger",
        GateKind.DragonTigerTie => "dragon_equal_tiger",
        GateKind.Up => "up",
        GateKind.Down => "down",
        GateKind.Middle => "up_equal_down",
        GateKind.Even => "even",
        GateKind.Odd => "odd",
        GateKind.Metal => "metal",
        GateKind.Wood => "wood",
        GateKind.Water => "water",
        GateKind.Fire => "fire",
        GateKind.Earth => "earth",
        GateKind.TaiOdd => "big_odd",
        GateKind.TaiEven => "big_even",
        GateKind.XiuOdd => "small_odd",
        GateKind.XiuEven => "small_even",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>
    /// The five kinds of result a round has, one code each, in the order the bet history shows them [the server's choice: the
    /// client lays down none]: Tài/Xỉu/205, Chẵn/Lẻ, Rồng/Hổ/Hòa, Trên/Dưới/Giữa, the element.
    /// </summary>
    public static IReadOnlyList<int> ResultTypes(Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        GateKind[][] kinds =
        [
            [GateKind.Tai, GateKind.Xiu, GateKind.Exact205],
            [GateKind.Even, GateKind.Odd],
            [GateKind.Dragon, GateKind.Tiger, GateKind.DragonTigerTie],
            [GateKind.Up, GateKind.Down, GateKind.Middle],
            [GateKind.Metal, GateKind.Wood, GateKind.Water, GateKind.Fire, GateKind.Earth],
        ];
        return [.. kinds.Select(kind => (int)kind.Single(gate => Wins(gate, draw)))];
    }

    /// <summary>Tài 1, Xỉu 2, 205 3: the table's road (<c>rh</c>) and the statistics' (<c>latestRsList</c>).</summary>
    public static int TaiXiuCode(Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return draw.Total > Middle ? (int)GateKind.Tai : draw.Total < Middle ? (int)GateKind.Xiu : (int)GateKind.Exact205;
    }
}
