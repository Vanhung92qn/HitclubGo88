namespace Games.LoDe;

/// <summary>
/// What a ticket bets on: the meaning of each of the client's sub-modes, approved by the owner on 2026-10-28
/// (docs/THIET-KE-LO-DE.md §4.2). "The last two digits of a number" is that number's lô. Several sub-modes share a kind —
/// Xiên 2 and Đá 2 are both <see cref="AllOf2"/>; 3 Càng, 3 Càng Đuôi and Xỉu Chủ Đuôi are all <see cref="Special3"/> —
/// and the catalog gives each sub-mode of each region its price. Stored in game.lode_ticket.bet_kind: never renumber.
/// </summary>
public enum BetKind
{
    /// <summary>Lô 2 số: the last two digits of every number of the sheet; paid per match ("nháy").</summary>
    AnyPrize2 = 1,

    /// <summary>Lô 3 số: the last three digits of every number of three digits or more; paid per match.</summary>
    AnyPrize3 = 2,

    /// <summary>Xiên 2 / Đá 2: both numbers among the sheet's lô; paid once.</summary>
    AllOf2 = 3,

    /// <summary>Xiên 3 / Đá 3: all three numbers among the sheet's lô; paid once.</summary>
    AllOf3 = 4,

    /// <summary>Xiên 4 / Đá 4: all four numbers among the sheet's lô; paid once.</summary>
    AllOf4 = 5,

    /// <summary>Lô trượt 4 ("trượt xiên 4"): none of the four numbers among the sheet's lô; paid once.</summary>
    NoneOf4 = 6,

    /// <summary>Lô trượt 8: none of the eight numbers among the sheet's lô; paid once.</summary>
    NoneOf8 = 7,

    /// <summary>Lô trượt 10: none of the ten numbers among the sheet's lô; paid once.</summary>
    NoneOf10 = 8,

    /// <summary>Đầu: the tens digit of the special prize's last two digits.</summary>
    SpecialTens = 9,

    /// <summary>Đuôi: the units digit of the special prize.</summary>
    SpecialUnits = 10,

    /// <summary>Đề đặc biệt: the special prize's last two digits.</summary>
    Special2 = 11,

    /// <summary>Đề đầu: the last two digits of the head prize — the first prize in the North, the eighth elsewhere.</summary>
    Head2 = 12,

    /// <summary>Đánh đầu đuôi: the head prize's and the special prize's last two digits; paid per match (0, 1 or 2).</summary>
    HeadAndSpecial2 = 13,

    /// <summary>3 Càng, 3 Càng Đuôi, Xỉu Chủ Đuôi: the special prize's last three digits.</summary>
    Special3 = 14,

    /// <summary>3 Càng Đầu, Xỉu Chủ Đầu: the seventh prize, three digits — Central and South only.</summary>
    Head3 = 15,

    /// <summary>3 Càng / Xỉu Chủ Đầu - Đuôi: the seventh prize and the special prize's last three; paid per match (0 to 2).</summary>
    HeadAndSpecial3 = 16,
}

/// <summary>How a ticket's numbers win.</summary>
public enum TicketMatch
{
    /// <summary>Every number on its own, once for each number of the sheet it matches.</summary>
    PerMatch = 1,

    /// <summary>The whole ticket, once, when every one of its numbers is among the sheet's.</summary>
    AllAppear = 2,

    /// <summary>The whole ticket, once, when none of its numbers is among the sheet's.</summary>
    NoneAppear = 3,
}

/// <summary>The rules of each <see cref="BetKind"/>: what it compares, how many numbers a ticket of it takes, how it pays.</summary>
public static class BetKinds
{
    /// <summary>Every kind, in value order.</summary>
    public static IReadOnlyList<BetKind> All { get; } = Enum.GetValues<BetKind>();

    /// <summary>How many digits each number of a ticket has: 1, 2 or 3 (the client's pickers, lode NumberPicker.ts:53-71).</summary>
    public static int DigitsOf(BetKind kind) => kind switch
    {
        BetKind.SpecialTens or BetKind.SpecialUnits => 1,
        BetKind.AnyPrize3 or BetKind.Special3 or BetKind.Head3 or BetKind.HeadAndSpecial3 => 3,
        _ => Known(kind) ? 2 : throw Unknown(kind),
    };

    /// <summary>
    /// How many numbers a ticket of <paramref name="kind"/> takes: the Xiên, Đá and trượt tickets exactly their count, the
    /// others one to ten (lode Utils3.ts:118-211, lodesieutoc LDSTUtils.ts:85-184 — the same rules in both clients).
    /// </summary>
    public static (int Least, int Most) NumbersOf(BetKind kind) => kind switch
    {
        BetKind.AllOf2 => (2, 2),
        BetKind.AllOf3 => (3, 3),
        BetKind.AllOf4 => (4, 4),
        BetKind.NoneOf4 => (4, 4),
        BetKind.NoneOf8 => (8, 8),
        BetKind.NoneOf10 => (10, 10),
        _ => Known(kind) ? (1, 10) : throw Unknown(kind),
    };

    public static TicketMatch MatchOf(BetKind kind) => kind switch
    {
        BetKind.AllOf2 or BetKind.AllOf3 or BetKind.AllOf4 => TicketMatch.AllAppear,
        BetKind.NoneOf4 or BetKind.NoneOf8 or BetKind.NoneOf10 => TicketMatch.NoneAppear,
        _ => Known(kind) ? TicketMatch.PerMatch : throw Unknown(kind),
    };

    /// <summary>
    /// Whether a ticket costs its price once per number (every <see cref="TicketMatch.PerMatch"/> kind) or once for the
    /// whole ticket: the client counts one for Xiên, Đá and trượt tickets (lode LoDeController.ts:1296, lodesieutoc
    /// LDSTController.ts:803).
    /// </summary>
    public static bool CostsPerNumber(BetKind kind) => MatchOf(kind) == TicketMatch.PerMatch;

    /// <summary>
    /// Whether <paramref name="kind"/> can be bet on a sheet of <paramref name="layout"/>: the three-digit head prize is the
    /// Central and South seventh prize — the North's seventh has two digits.
    /// </summary>
    public static bool IsOffered(BetKind kind, SheetLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return kind switch
        {
            BetKind.Head3 or BetKind.HeadAndSpecial3 => ReferenceEquals(layout, SheetLayout.CentralAndSouth),
            _ => Known(kind) ? true : throw Unknown(kind),
        };
    }

    /// <summary>
    /// What <paramref name="kind"/> compares a ticket's numbers with at <paramref name="tier"/>'s numbers: how many of their
    /// last digits, or nothing when it does not look at that prize. <see cref="BetKind.SpecialTens"/> and
    /// <see cref="BetKind.SpecialUnits"/> compare a single digit and are handled by <see cref="FaceOf"/>.
    /// </summary>
    public static bool Covers(BetKind kind, SheetLayout layout, PrizeTier tier)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (!IsOffered(kind, layout))
        {
            return false;
        }

        return kind switch
        {
            BetKind.AnyPrize2 or BetKind.AllOf2 or BetKind.AllOf3 or BetKind.AllOf4
                or BetKind.NoneOf4 or BetKind.NoneOf8 or BetKind.NoneOf10 => true,
            BetKind.AnyPrize3 => tier.Digits >= 3,
            BetKind.SpecialTens or BetKind.SpecialUnits or BetKind.Special2 or BetKind.Special3 => tier.Prize == Prize.Special,
            BetKind.Head2 => tier.Prize == layout.HeadPrize,
            BetKind.HeadAndSpecial2 => tier.Prize == layout.HeadPrize || tier.Prize == Prize.Special,
            BetKind.Head3 => tier.Prize == Prize.Seventh,
            BetKind.HeadAndSpecial3 => tier.Prize == Prize.Seventh || tier.Prize == Prize.Special,
            _ => throw Unknown(kind),
        };
    }

    /// <summary>
    /// The face of a sheet's number that <paramref name="kind"/> compares a ticket's numbers with — its last two or three
    /// digits, or for the đầu / đuôi tickets one digit of its last two — or null when the kind does not look at it.
    /// </summary>
    public static string? FaceOf(BetKind kind, SheetLayout layout, SheetPosition position)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var tier = layout.TierOf(position.Prize)
            ?? throw new ArgumentException($"A {layout} sheet has no {position.Prize} prize.", nameof(position));
        if (!Covers(kind, layout, tier))
        {
            return null;
        }

        var number = position.Number;
        return kind switch
        {
            BetKind.SpecialTens => number.Substring(number.Length - 2, 1),
            BetKind.SpecialUnits => number[^1..],
            _ => number[^DigitsOf(kind)..],
        };
    }

    /// <summary>
    /// How many numbers of a sheet <paramref name="kind"/> looks at: 27 or 18 for the lô kinds, 23 or 17 for Lô 3 số, one or
    /// two for the đề, đầu / đuôi and 3 càng kinds, 0 when the kind is not offered on the layout. A ticket can never match
    /// more often than this — its numbers are distinct and each number of the sheet shows one face.
    /// </summary>
    public static int Coverage(BetKind kind, SheetLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Tiers.Where(tier => Covers(kind, layout, tier)).Sum(tier => tier.Count);
    }

    private static bool Known(BetKind kind) => Enum.IsDefined(kind);

    private static ArgumentOutOfRangeException Unknown(BetKind kind) =>
        new(nameof(kind), kind, "Not a bet kind of Lô Đề.");
}
