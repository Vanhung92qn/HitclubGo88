namespace Games.NumberGame;

/// <summary>
/// The kinds of gate of Number Game 609 (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.2-§1.4). The number is the database's
/// (<c>bet_kind</c> smallint); the gates that come in a numbered family carry an index beside it (<see cref="NumberGameBet"/>), so the
/// hundred-odd gates of a 75-ball board need no hundred-odd enum members. The wire carries a name
/// (<see cref="NumberGameBetTypes.WireName"/>).
/// </summary>
public enum NumberGameBetKind : short
{
    /// <summary>One number, <c>no1</c> … <c>no75</c> (Mini <c>no35</c>). Index: the ball.</summary>
    OneNumber = 1,

    /// <summary>A row of fifteen on screen, <c>colK</c>: the balls <c>n ≡ K (mod 5)</c>. Index 1..5.</summary>
    Column = 2,

    /// <summary>A column of five on screen, <c>rowK</c>: the balls <c>5K−4 … 5K</c>. Index 1..15 (Mini 1..7).</summary>
    Row = 3,

    /// <summary>A block of fifteen, <c>group3_K</c>. Index 1..5 (Mini 1..2, the second running to the end of the board).</summary>
    Group3 = 4,

    /// <summary>A block of twenty-five, <c>group5_K</c>. Index 1..3 (Mini 1..2, the second running to the end).</summary>
    Group5 = 5,

    /// <summary>Tài: above the line, <c>over</c>.</summary>
    Over = 6,

    /// <summary>Xỉu: on or below it, <c>under</c>.</summary>
    Under = 7,

    /// <summary>Lẻ, <c>odd</c>.</summary>
    Odd = 8,

    /// <summary>Chẵn, <c>even</c>.</summary>
    Even = 9,

    /// <summary>Tài ∩ Chẵn, <c>next_combo_oe</c>. Not on a Mini table.</summary>
    ComboOverEven = 10,

    /// <summary>Tài ∩ Lẻ, <c>next_combo_oo</c>.</summary>
    ComboOverOdd = 11,

    /// <summary>Xỉu ∩ Chẵn, <c>next_combo_ue</c>.</summary>
    ComboUnderEven = 12,

    /// <summary>Xỉu ∩ Lẻ, <c>next_combo_uo</c>.</summary>
    ComboUnderOdd = 13,

    /// <summary>Next High: this ball above the one before it. A Normal table's segments 2 and 3 only.</summary>
    NextHigh = 14,

    /// <summary>Next Low: below it.</summary>
    NextLow = 15,

    /// <summary>Blue: the coming ball is one of the thirty-five the Supper board paints blue. A Supper table only, at every segment.</summary>
    Blue = 16,

    /// <summary>Red: one of the other forty.</summary>
    Red = 17,

    /// <summary>Warrior, "Banh thứ 2": the second ball above the third. Placed at segment 1, settled once the third ball is out.</summary>
    Warrior2 = 18,

    /// <summary>Warrior, "Banh thứ 3": the third above the second.</summary>
    Warrior3 = 19,
}

/// <summary>A gate: its kind and, for the kinds that come in a numbered family, which one. Index is 0 for the rest.</summary>
public readonly record struct NumberGameBet(NumberGameBetKind Kind, short Index)
{
    /// <summary>A gate with no index.</summary>
    public NumberGameBet(NumberGameBetKind kind)
        : this(kind, 0)
    {
    }

    public override string ToString() => NumberGameBetTypes.IsDefined(this) ? NumberGameBetTypes.WireName(this) : $"{Kind}#{Index}";
}

/// <summary>The gates' names on the wire, how a name read off the wire comes back to a gate, and which segment settles one. Pure.</summary>
public static class NumberGameBetTypes
{
    /// <summary>
    /// The one <c>odds</c> cell the seventy-five single-number gates share: every ball still in the pool is equally likely, so they are
    /// all paid at one rate (NGC:218-233; docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.5).
    /// </summary>
    public const string SingleOddsKey = "single_default";

    /// <summary>The label a Mini table's "Banh thứ 2" button writes into <c>bet_desc</c> (PDM:405-410, with <c>"Đã chọn: "</c> cut off at PDN:941).</summary>
    public const string WarriorSecondLabel = "Banh thứ 2";

    /// <summary>The label of its "Banh thứ 3" button (PDM:411-415).</summary>
    public const string WarriorThirdLabel = "Banh thứ 3";

    /// <summary>The name the client's high button sends, whatever the three things it means there (§1.3).</summary>
    private const string HighWireName = "next_h";

    /// <summary>And its low button's.</summary>
    private const string LowWireName = "next_l";

    /// <summary>
    /// The gate's <c>bet_type</c> — the client's fixed strings (PDN:521-759, PDS:678-685, PDM:287-415), also the keys of the <c>odds</c>
    /// row. Spelled exactly as the client writes them (CLAUDE.md §2). Four kinds share the two Next names; which one a name means on the
    /// way in is decided by the table's version and the segment, never by the name alone (<see cref="TryParse"/>).
    /// </summary>
    public static string WireName(NumberGameBet bet) => bet.Kind switch
    {
        NumberGameBetKind.OneNumber => $"no{bet.Index}",
        NumberGameBetKind.Column => $"col{bet.Index}",
        NumberGameBetKind.Row => $"row{bet.Index}",
        NumberGameBetKind.Group3 => $"group3_{bet.Index}",
        NumberGameBetKind.Group5 => $"group5_{bet.Index}",
        NumberGameBetKind.Over => "over",
        NumberGameBetKind.Under => "under",
        NumberGameBetKind.Odd => "odd",
        NumberGameBetKind.Even => "even",
        NumberGameBetKind.ComboOverEven => "next_combo_oe",
        NumberGameBetKind.ComboOverOdd => "next_combo_oo",
        NumberGameBetKind.ComboUnderEven => "next_combo_ue",
        NumberGameBetKind.ComboUnderOdd => "next_combo_uo",
        NumberGameBetKind.NextHigh or NumberGameBetKind.Blue or NumberGameBetKind.Warrior2 => HighWireName,
        NumberGameBetKind.NextLow or NumberGameBetKind.Red or NumberGameBetKind.Warrior3 => LowWireName,
        _ => throw new ArgumentOutOfRangeException(nameof(bet), bet, "Not a gate of Number Game 609."),
    };

    /// <summary>The cell of the <c>odds</c> row the gate's rate goes in: its wire name, save that all the singles share one cell.</summary>
    public static string OddsKey(NumberGameBet bet) => bet.Kind == NumberGameBetKind.OneNumber ? SingleOddsKey : WireName(bet);

    /// <summary>Whether the kind carries an index, and so comes in a numbered family.</summary>
    public static bool HasIndex(NumberGameBetKind kind) => kind
        is NumberGameBetKind.OneNumber or NumberGameBetKind.Column or NumberGameBetKind.Row
        or NumberGameBetKind.Group3 or NumberGameBetKind.Group5;

    /// <summary>Whether the pair is a gate at all — a kind that exists, with an index exactly when its kind takes one.</summary>
    public static bool IsDefined(NumberGameBet bet) =>
        Enum.IsDefined(bet.Kind) && (HasIndex(bet.Kind) ? bet.Index >= 1 : bet.Index == 0);

    /// <summary>Whether a stored pair is a gate.</summary>
    public static bool IsDefined(short kind, short index) => IsDefined(new NumberGameBet((NumberGameBetKind)kind, index));

    /// <summary>
    /// The segment that settles a bet placed at <paramref name="segment"/>: its own, save Warrior, which asks which of the second and
    /// third balls is larger and so waits for the third (the rules image; §3.2).
    /// </summary>
    public static int SettlesAt(NumberGameBet bet, int segment)
    {
        if (segment is < 1 or > NumberGameGame.Segments)
        {
            throw new ArgumentOutOfRangeException(nameof(segment), segment, $"A round has {NumberGameGame.Segments} segments.");
        }

        return IsWarrior(bet.Kind) ? NumberGameGame.Segments : segment;
    }

    /// <summary>Whether the gate is one of the two Warrior gates.</summary>
    public static bool IsWarrior(NumberGameBetKind kind) => kind is NumberGameBetKind.Warrior2 or NumberGameBetKind.Warrior3;

    /// <summary>
    /// Whether the version offers the gate at that segment. The board decides which kinds and indexes exist at all
    /// (<see cref="NumberGameBoard.Offers"/>); this adds the segment: Warrior is placed at segment 1 alone (TNU:390-395, TMU:119-123),
    /// Next High/Low at segments 2 and 3 alone — there is no ball before the first.
    /// </summary>
    public static bool OfferedAt(NumberGameVariant variant, int segment, NumberGameBet bet)
    {
        if (segment is < 1 or > NumberGameGame.Segments || !NumberGameBoard.Of(variant).Offers(bet))
        {
            return false;
        }

        return bet.Kind switch
        {
            NumberGameBetKind.Warrior2 or NumberGameBetKind.Warrior3 => segment == 1,
            NumberGameBetKind.NextHigh or NumberGameBetKind.NextLow => segment > 1,
            _ => true,
        };
    }

    /// <summary>
    /// The gate a <c>bet_type</c> names on a table of this version, at this segment. <paramref name="warriorLabel"/> is part [1] of the
    /// bet's <c>bet_desc</c> (§4.4); it is read at exactly one place — a Mini table's segment 1, where the client's two Warrior buttons
    /// both send <c>next_l</c> (defect N4, PDM:405-415). A label that is neither of the two is refused, never guessed (the lead's,
    /// 2026-12-27). Everywhere else <c>bet_desc</c> is data and decides nothing.
    /// </summary>
    public static bool TryParse(string? wireName, NumberGameVariant variant, int segment, string? warriorLabel, out NumberGameBet bet)
    {
        bet = default;
        if (string.IsNullOrEmpty(wireName) || segment is < 1 or > NumberGameGame.Segments)
        {
            return false;
        }

        if (!TryName(wireName, variant, segment, warriorLabel, out var named))
        {
            return false;
        }

        bet = named;
        return OfferedAt(variant, segment, bet);
    }

    private static bool TryName(string wireName, NumberGameVariant variant, int segment, string? warriorLabel, out NumberGameBet bet)
    {
        bet = default;
        switch (wireName)
        {
            case HighWireName:
                bet = new NumberGameBet(NextKind(variant, segment, high: true));
                return true;
            case LowWireName:
                // A Mini table's segment 1 sends this name for both Warrior buttons; the label tells them apart or the bet is refused.
                if (variant == NumberGameVariant.Mini && segment == 1)
                {
                    return TryWarriorLabel(warriorLabel, out bet);
                }

                bet = new NumberGameBet(NextKind(variant, segment, high: false));
                return true;
            case "over":
                bet = new NumberGameBet(NumberGameBetKind.Over);
                return true;
            case "under":
                bet = new NumberGameBet(NumberGameBetKind.Under);
                return true;
            case "odd":
                bet = new NumberGameBet(NumberGameBetKind.Odd);
                return true;
            case "even":
                bet = new NumberGameBet(NumberGameBetKind.Even);
                return true;
            case "next_combo_oe":
                bet = new NumberGameBet(NumberGameBetKind.ComboOverEven);
                return true;
            case "next_combo_oo":
                bet = new NumberGameBet(NumberGameBetKind.ComboOverOdd);
                return true;
            case "next_combo_ue":
                bet = new NumberGameBet(NumberGameBetKind.ComboUnderEven);
                return true;
            case "next_combo_uo":
                bet = new NumberGameBet(NumberGameBetKind.ComboUnderOdd);
                return true;
            default:
                return TryIndexed(wireName, out bet);
        }
    }

    private static bool TryWarriorLabel(string? warriorLabel, out NumberGameBet bet)
    {
        bet = default;
        switch (warriorLabel)
        {
            case WarriorSecondLabel:
                bet = new NumberGameBet(NumberGameBetKind.Warrior2);
                return true;
            case WarriorThirdLabel:
                bet = new NumberGameBet(NumberGameBetKind.Warrior3);
                return true;
            default:
                return false;
        }
    }

    /// <summary>What the client's high (or low) button means on this version at this segment (§1.3).</summary>
    private static NumberGameBetKind NextKind(NumberGameVariant variant, int segment, bool high) => variant switch
    {
        NumberGameVariant.Supper => high ? NumberGameBetKind.Blue : NumberGameBetKind.Red,
        _ when segment == 1 => high ? NumberGameBetKind.Warrior2 : NumberGameBetKind.Warrior3,
        _ => high ? NumberGameBetKind.NextHigh : NumberGameBetKind.NextLow,
    };

    private static bool TryIndexed(string wireName, out NumberGameBet bet)
    {
        bet = default;
        foreach (var (prefix, kind) in Prefixes)
        {
            if (!wireName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var digits = wireName[prefix.Length..];
            // The client never pads or signs an index, so "no05" and "no+5" are not names it writes.
            if (digits.Length == 0 || digits.Length > 2 || digits[0] == '0' || !short.TryParse(digits, out var index))
            {
                return false;
            }

            bet = new NumberGameBet(kind, index);
            return true;
        }

        return false;
    }

    /// <summary>Longest first, so <c>group3_</c> and <c>group5_</c> are tried before anything they begin with.</summary>
    private static readonly (string Prefix, NumberGameBetKind Kind)[] Prefixes =
    [
        ("group3_", NumberGameBetKind.Group3),
        ("group5_", NumberGameBetKind.Group5),
        ("col", NumberGameBetKind.Column),
        ("row", NumberGameBetKind.Row),
        ("no", NumberGameBetKind.OneNumber),
    ];
}
