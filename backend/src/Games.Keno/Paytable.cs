namespace Games.Keno;

/// <summary>
/// What a side gate pays: "1 ăn N" as the rules image writes it, the stake included — Sicbo's way of writing it
/// (backend/src/Games.Sicbo/Paytable.cs), not Roulette's. The client holds no table of its own: it reads <c>gr</c> and prints it on the
/// box and in the rules popup (BTGameWriter.ts:140-150; PopupHelp3995.ts:202-210). Gates the popup shows on one row (Tài/Xỉu, Chẵn/Lẻ,
/// Rồng/Hổ, Trên/Dưới, Kim/Thổ, Mộc/Hỏa, Lẻ Tài/Lẻ Xỉu, Chẵn Tài/Chẵn Xỉu) pay alike, or the popup would tell half the truth. Kept in
/// hundredths, so a stake that is a whole number of chips (<see cref="RoundRules.StakeUnit"/>) always comes back a whole number of
/// coins. <see cref="ReturnHundredths"/> is the owner's table (2026-11-05, docs/THIET-KE-KENO.md §4.1): about 96 % back on every gate.
/// </summary>
public static class Paytable
{
    /// <summary>What a winning stake comes back as, in hundredths of the stake: 195 is "1:1.95".</summary>
    public static int ReturnHundredths(GateKind gate) => gate switch
    {
        GateKind.Tai or GateKind.Xiu or GateKind.Even or GateKind.Odd => 195,
        GateKind.Exact205 => 7_800,
        GateKind.Dragon or GateKind.Tiger => 210,
        GateKind.DragonTigerTie => 940,
        GateKind.Up or GateKind.Down => 270,
        GateKind.Middle => 340,
        GateKind.Metal or GateKind.Earth => 970,
        GateKind.Wood or GateKind.Fire => 490,
        GateKind.Water => 235,
        GateKind.TaiOdd or GateKind.XiuOdd => 395,
        GateKind.TaiEven or GateKind.XiuEven => 385,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}

/// <summary>A ticket of six or of eight numbers that matches them all: it wins a jackpot, not a multiple (the rules image, docs/HOP-DONG-KENO.md §9).</summary>
public enum JackpotTier
{
    /// <summary>"JACKPOT 6": a six-number ticket, six matched.</summary>
    Six = 6,

    /// <summary>"JACKPOT 8": an eight-number ticket, eight matched.</summary>
    Eight = 8,
}

/// <summary>One line of the ticket table: a ticket of <see cref="Numbers"/> numbers with <see cref="Hits"/> of them drawn comes back as <see cref="ReturnHundredths"/> hundredths of its stake.</summary>
public readonly record struct TicketTier(int Numbers, int Hits, int ReturnHundredths);

/// <summary>
/// What a ticket pays, by how many of its numbers the ten balls hit. The client's table has exactly eighteen lines (the rules image's "Mua
/// 8 bi … Mua 2 bi"; PopupHelp3995.prefab ListNumberRate 8win7 … 2win2) and fills them from <c>er</c> one by one from its LAST line upward
/// (PopupHelp3995.ts:154-161): <see cref="Tiers"/> is exactly those lines, in the order <c>er</c> lists them — numbers rising, hits rising. Six
/// of six and eight of eight are not lines: the client shows its JACKPOT icon where <c>er</c> has nothing (BallSelectedPanel3995.ts:550-570).
/// A multiple is the stake included ("x400"). The owner's table (2026-11-05, docs/THIET-KE-KENO.md §4.1): 94–96 % back on every kind of
/// ticket before jackpots, five of five ×400 as the rules image shows it.
/// </summary>
public static class TicketPaytable
{
    /// <summary>The fewest numbers a ticket picks (Config3995.ts BALL.MIN_BALL_TICKET).</summary>
    public const int FewestNumbers = 2;

    /// <summary>The most (Config3995.ts BALL.NUMBERS_SLOT; BallSelectedPanel3995.ts:508-510).</summary>
    public const int MostNumbers = 8;

    private static readonly TicketTier[] Lines =
    [
        new(2, 2, 1_650),
        new(3, 2, 300), new(3, 3, 4_500),
        new(4, 2, 150), new(4, 3, 900), new(4, 4, 12_000),
        new(5, 3, 600), new(5, 4, 3_500), new(5, 5, 40_000),
        new(6, 4, 2_300), new(6, 5, 20_000),
        new(7, 4, 1_500), new(7, 5, 3_000), new(7, 6, 20_000), new(7, 7, 200_000),
        new(8, 5, 3_800), new(8, 6, 30_000), new(8, 7, 200_000),
    ];

    /// <summary>The eighteen lines, in <c>er</c>'s order.</summary>
    public static IReadOnlyList<TicketTier> Tiers => Lines;

    public static bool IsTicketSize(int numbers) => numbers is >= FewestNumbers and <= MostNumbers;

    /// <summary>What a ticket of <paramref name="numbers"/> numbers with <paramref name="hits"/> hit comes back as, in hundredths of its stake: 0 when it has no line.</summary>
    public static int ReturnHundredths(int numbers, int hits)
    {
        if (!IsTicketSize(numbers) || hits < 0 || hits > numbers)
        {
            throw new ArgumentOutOfRangeException(nameof(numbers), $"A ticket of {numbers} numbers with {hits} hit is not a ticket.");
        }

        foreach (var line in Lines)
        {
            if (line.Numbers == numbers && line.Hits == hits)
            {
                return line.ReturnHundredths;
            }
        }

        return 0;
    }

    /// <summary>
    /// The fewest hits that pay a ticket of <paramref name="numbers"/> numbers: the third field of the client's <c>bnw</c>, which lights a
    /// ticket once that many of its numbers have fallen and shows "near win" one before (GateTicketItem3995.ts:449-540).
    /// </summary>
    public static int Threshold(int numbers)
    {
        if (!IsTicketSize(numbers))
        {
            throw new ArgumentOutOfRangeException(nameof(numbers), numbers, "A ticket picks 2 to 8 numbers.");
        }

        return Lines.Where(line => line.Numbers == numbers).Min(line => line.Hits);
    }

    /// <summary>The jackpot a ticket of <paramref name="numbers"/> numbers wins with <paramref name="hits"/> hit, if any.</summary>
    public static JackpotTier? JackpotOf(int numbers, int hits) => (numbers, hits) switch
    {
        (6, 6) => JackpotTier.Six,
        (8, 8) => JackpotTier.Eight,
        _ => null,
    };
}
