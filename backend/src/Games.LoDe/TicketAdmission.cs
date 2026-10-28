using Platform.Core.Ledger;

namespace Games.LoDe;

/// <summary>Why a ticket was refused. The host answers each with the client's own words for it.</summary>
public enum TicketRefusal
{
    /// <summary>No number at all: "Vui lòng chọn số!" (lode LoDeController.ts:397, lodesieutoc LDSTController.ts:158).</summary>
    NoNumbers = 1,

    /// <summary>A Xiên, Đá or trượt ticket without exactly its count: "Bạn cần chọn N số!" (lode NumberEditBox.ts:117).</summary>
    WrongCount = 2,

    /// <summary>More numbers than the kind takes: "Bạn chỉ được chọn tối đa N số!" (lode NumberEditBox.ts:119).</summary>
    TooManyNumbers = 3,

    /// <summary>A number that is not exactly the kind's digits (the client's pickers only make those).</summary>
    MalformedNumber = 4,

    /// <summary>
    /// The same number twice. The client never sends one (its edit box keeps distinct numbers, NumberEditBox.ts:117-119);
    /// taken, a Xiên with "12" twice would need one number to come out at the price of two.
    /// </summary>
    RepeatedNumber = 5,

    /// <summary>Less than 1,000 a number: "Tiền cược tối thiểu cho 1 con là 1,000" (LoDeController.ts:1335).</summary>
    UnitBelowMinimum = 6,

    /// <summary>The stated total is not stake × pay count × numbers, to the coin: nothing is guessed or rounded.</summary>
    TotalMismatch = 7,

    /// <summary>More than 900,000,000 on one ticket: "Tổng cược tối đa là 900,000,000" (maximumBetGold, LoDeController.ts:705).</summary>
    TotalAboveMaximum = 8,

    /// <summary>The kind is not bet on this sheet: a three-digit head prize in the North.</summary>
    NotOffered = 9,

    /// <summary>What the ticket could win is beyond what a JavaScript client can show (CLAUDE.md rule 13): a catalog price gone wrong.</summary>
    ReturnOutOfRange = 10,
}

/// <summary>A ticket taken, at <see cref="Cost"/>; or refused, and why — <see cref="Count"/> is the number the client's message names.</summary>
public sealed record TicketVerdict
{
    private TicketVerdict(TicketRefusal? refusal, long cost, int count)
    {
        Refusal = refusal;
        Cost = cost;
        Count = count;
    }

    public TicketRefusal? Refusal { get; }

    public bool IsTaken => Refusal is null;

    /// <summary>What the ticket costs, when taken.</summary>
    public long Cost { get; }

    /// <summary>The count of <see cref="TicketRefusal.WrongCount"/> and <see cref="TicketRefusal.TooManyNumbers"/>; 0 otherwise.</summary>
    public int Count { get; }

    public static TicketVerdict Taken(long cost) => new(null, cost, 0);

    public static TicketVerdict Refused(TicketRefusal refusal, int count = 0) => new(refusal, 0, count);
}

/// <summary>
/// Whether a ticket may be sold: the server checks again everything the clients check (both apply the same rules) and what
/// they cannot, so a hand-made request gets no further than the client's own. Pure: whether the draw is still open is the
/// store's question, asked against the database's clock.
/// </summary>
public static class TicketAdmission
{
    /// <summary>The least stake a number (LoDeController.ts:1335, LDSTController.ts:822).</summary>
    public const long LeastUnitStake = 1_000;

    /// <summary>The most one ticket may cost (maximumBetGold = 9e8: LoDeController.ts:705, LDSTController.ts:374).</summary>
    public const long MostTicketTotal = 900_000_000;

    /// <param name="numbers">As the client sent them: strings with their leading zeros.</param>
    /// <param name="price">The catalog's price for this kind on this sheet.</param>
    /// <param name="statedTotal">The client's <c>amount</c>: what it showed the player and expects to be charged.</param>
    public static TicketVerdict Decide(
        BetKind kind, SheetLayout layout, IReadOnlyList<string> numbers, long unitStake, Price price, long statedTotal)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(numbers);
        if (price.PayCount < 1 || price.RateBp < 1)
        {
            throw new ArgumentException($"A price pays at least one unit and returns something, not {price}.", nameof(price));
        }

        if (!BetKinds.IsOffered(kind, layout))
        {
            return TicketVerdict.Refused(TicketRefusal.NotOffered);
        }

        if (numbers.Count == 0)
        {
            return TicketVerdict.Refused(TicketRefusal.NoNumbers);
        }

        var (least, most) = BetKinds.NumbersOf(kind);
        if (least == most && numbers.Count != least)
        {
            return TicketVerdict.Refused(TicketRefusal.WrongCount, least);
        }

        if (numbers.Count > most)
        {
            return TicketVerdict.Refused(TicketRefusal.TooManyNumbers, most);
        }

        var digits = BetKinds.DigitsOf(kind);
        if (numbers.Any(number => number is null || number.Length != digits || !number.All(char.IsAsciiDigit)))
        {
            return TicketVerdict.Refused(TicketRefusal.MalformedNumber);
        }

        if (numbers.Distinct(StringComparer.Ordinal).Count() != numbers.Count)
        {
            return TicketVerdict.Refused(TicketRefusal.RepeatedNumber);
        }

        if (unitStake < LeastUnitStake)
        {
            return TicketVerdict.Refused(TicketRefusal.UnitBelowMinimum);
        }

        var cost = CostOf(kind, numbers.Count, unitStake, price);
        if (cost > MostTicketTotal)
        {
            return TicketVerdict.Refused(TicketRefusal.TotalAboveMaximum);
        }

        if (cost != statedTotal)
        {
            return TicketVerdict.Refused(TicketRefusal.TotalMismatch);
        }

        if (MostReturned(kind, layout, unitStake, price) > MoneyLimits.MaxAbsoluteAmount)
        {
            return TicketVerdict.Refused(TicketRefusal.ReturnOutOfRange);
        }

        return TicketVerdict.Taken((long)cost);
    }

    /// <summary>
    /// stake × pay count × numbers — once for the whole ticket for Xiên, Đá and trượt (<see cref="BetKinds.CostsPerNumber"/>):
    /// the clients' own sum (LoDeController.ts:1294-1297, LDSTController.ts:801-804). Exact for any long stake.
    /// </summary>
    public static Int128 CostOf(BetKind kind, int numberCount, long unitStake, Price price) =>
        (Int128)unitStake * price.PayCount * (BetKinds.CostsPerNumber(kind) ? numberCount : 1);

    /// <summary>
    /// The most a ticket can ever get back: every number of the sheet its kind looks at matching one of its numbers (they
    /// are distinct, and a number of the sheet has one face), or its one payment.
    /// </summary>
    public static Int128 MostReturned(BetKind kind, SheetLayout layout, long unitStake, Price price)
    {
        var matches = BetKinds.MatchOf(kind) == TicketMatch.PerMatch ? BetKinds.Coverage(kind, layout) : 1;
        return (Int128)unitStake * price.RateBp * matches / Price.RateScale;
    }
}
