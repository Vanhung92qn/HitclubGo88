namespace Games.MauBinh;

/// <summary>
/// A Mậu Binh — a hand that wins on its own, without comparing rows ("ăn trắng"). The values are the wire's <c>rr</c>,
/// the codes the client prints (soBaiResponse BV:1137 and showSpecialChi BV:1267). 🔴 Not Go88's numbering: there 4 and
/// 5 are the other way round.
/// </summary>
public enum NaturalKind : byte
{
    /// <summary>"3 Sảnh": both five-card rows straights, the three-card row three in a row.</summary>
    ThreeStraights = 2,

    /// <summary>"3 Thùng": both five-card rows flushes, the three-card row one suit.</summary>
    ThreeFlushes = 3,

    /// <summary>"6 Đôi": six pairs (four of a rank count as two).</summary>
    SixPairs = 4,

    /// <summary>"5 Đôi 1 Xám": six pairs and the last card makes a triple of one of them.</summary>
    FivePairsAndTriple = 5,

    /// <summary>"Đồng Hoa": thirteen black or thirteen red. The client prints the same for 8 and 9; this server sends 8.</summary>
    OneColor = 8,

    /// <summary>"Sảnh Rồng": one card of each rank.</summary>
    Dragon = 10,

    /// <summary>"Sảnh Rồng Đồng Hoa": the thirteen cards of one suit.</summary>
    DragonOneSuit = 11,
}

/// <summary>Which Mậu Binh a hand is, and what each is worth.</summary>
public static class Naturals
{
    /// <summary>The <c>rr</c> of a fouled hand ("Binh Lủng", BV:928, 1131).</summary>
    public const int FouledCode = 1;

    /// <summary>
    /// The Mậu Binh this arrangement is, or none — the client's own verdict (getMarkMauBinh, the code that shows BÁO
    /// BINH, BV:2551-2561; later checks win), read in the wire order. Three straights and three flushes depend on the
    /// rows as laid out; the others on the cards alone.
    /// <para>
    /// One exception, on purpose: the client never recognises a dragon of one suit (its check divides without rounding,
    /// BV:2469) and calls it a dragon; this server names it, so a player who declares it is paid as one and the client
    /// prints "Sảnh Rồng Đồng Hoa" from the <c>rr</c> it receives (BV:1137). Thirteen cards of one suit are always a dragon.
    /// </para>
    /// </summary>
    public static NaturalKind? Of(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        // The client's rows are the wire's reversed (BV:579-591): _chi1 = cs[12], cs[11], cs[10] …
        var front = arrangement.Front.Reverse().ToArray();
        var middle = arrangement.Middle.Reverse().ToArray();
        var back = arrangement.Back.Reverse().ToArray();
        return ClientRules.LocalNatural(front, middle, back) switch
        {
            0 => null,
            10 => NaturalKind.ThreeStraights,
            11 => NaturalKind.ThreeFlushes,
            12 => NaturalKind.SixPairs,
            16 => NaturalKind.FivePairsAndTriple,
            13 => NaturalKind.OneColor,
            14 when arrangement.Cards.All(c => c.Suit == arrangement.Cards[0].Suit) => NaturalKind.DragonOneSuit,
            14 => NaturalKind.Dragon,
            var other => throw new InvalidOperationException($"The client's check answered {other}, which it never does."),
        };
    }

    /// <summary>
    /// How many chi a Mậu Binh wins from each other player (owner, 2026-10-27, table L3 — the only table there is, from the
    /// Go88 client; the Sunwin client has none). It also sets the hold: the most a seat can lose to one other is 100.
    /// </summary>
    public static int Payout(NaturalKind kind) => kind switch
    {
        NaturalKind.ThreeStraights => 8,
        NaturalKind.ThreeFlushes => 8,
        NaturalKind.SixPairs => 8,
        NaturalKind.FivePairsAndTriple => 10,
        NaturalKind.OneColor => 30,
        NaturalKind.Dragon => 50,
        NaturalKind.DragonOneSuit => 100,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown Mậu Binh."),
    };

    /// <summary>The largest <see cref="Payout"/>.</summary>
    public const int HighestPayout = 100;
}
