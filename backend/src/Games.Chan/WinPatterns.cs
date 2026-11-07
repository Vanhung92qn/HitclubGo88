using System.Collections.Immutable;

namespace Games.Chan;

public enum LaidKind
{
    /// <summary>A pair eaten "under the mat": one card from the hand, one taken from the table.</summary>
    Eaten = 1,

    /// <summary>A claimed four (chíu): three of a face from the hand and the fourth taken.</summary>
    Claimed = 2,
}

/// <summary>A group a seat laid on the table. For a claimed four both faces are the claimed face.</summary>
public sealed record LaidGroup
{
    public LaidGroup(LaidKind kind, Face handFace, Face takenFace)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown laid kind.");
        }

        if (kind == LaidKind.Claimed ? handFace != takenFace : !handFace.PairsWith(takenFace))
        {
            throw new ArgumentException($"{kind} {handFace} with {takenFace} is no group.", nameof(takenFace));
        }

        (Kind, HandFace, TakenFace) = (kind, handFace, takenFace);
    }

    public LaidKind Kind { get; }

    public Face HandFace { get; }

    public Face TakenFace { get; }

    public int SamePairs => Kind == LaidKind.Claimed ? 2 : HandFace == TakenFace ? 1 : 0;

    public int RankPairs => Kind == LaidKind.Eaten && HandFace != TakenFace ? 1 : 0;

    public IEnumerable<Face> Cards => Kind == LaidKind.Claimed ? Enumerable.Repeat(HandFace, Card.CopiesPerFace) : [HandFace, TakenFace];

    public bool Holds(Face face) => HandFace == face || TakenFace == face;
}

public enum WinWay
{
    /// <summary>On a card drawn from the stock (by anyone).</summary>
    Drawn = 1,

    /// <summary>Chíu ù: on the fourth card of a face the hand holds three of.</summary>
    ClaimWin = 2,

    /// <summary>Thiên Ù: the dealer's twenty cards, as dealt.</summary>
    AtDeal = 3,
}

/// <summary>
/// What the round knows about a win, for reading its patterns. The round engine builds it; the patterns only read it.
/// </summary>
/// <param name="Hand">The cards in hand before the winning card (for a win at deal: all twenty).</param>
/// <param name="WinningCard">The card won on; null for a win at deal.</param>
/// <param name="Laid">What the winner laid on the table during the round.</param>
/// <param name="Way">How the win came.</param>
/// <param name="InOwnSpot">Trì: the winning card lies in the winner's own spot — he drew it, or a claimer returned a card there.</param>
/// <param name="Earth">Địa Ù: the win is on the round's first card drawn from the stock, or a claim win before any draw.</param>
/// <param name="StreakEligible">Thông: the winner won the table's previous round and called it right, and nobody new sat down since (table memory).</param>
/// <param name="Claims">How many claims (chíu) the winner made before the win.</param>
/// <param name="FoursAtDeal">Thiên Khai: faces the winner held four of when dealt, and still holds all four of.</param>
/// <param name="NoPairAtDeal">Phá Thiên: the winner's dealt hand held no same pair.</param>
public sealed record WinContext(
    ImmutableArray<Face> Hand,
    Face? WinningCard,
    ImmutableArray<LaidGroup> Laid,
    WinWay Way,
    bool InOwnSpot,
    bool Earth,
    bool StreakEligible,
    int Claims,
    int FoursAtDeal,
    bool NoPairAtDeal)
{
    /// <summary>The cards that are not laid: the hand and the winning card.</summary>
    public IEnumerable<Face> Loose => WinningCard is { } card ? Hand.Append(card) : Hand;

    public LaidPairs LaidPairs => new(Laid.Sum(group => group.SamePairs), Laid.Sum(group => group.RankPairs));

    /// <summary>All twenty cards.</summary>
    public IEnumerable<Face> All => Loose.Concat(Laid.SelectMany(group => group.Cards));
}

/// <summary>
/// The patterns of a win (docs/HOP-DONG-CHAN.md §12.4, help pictures IMG-CU1…7) and the judging of a call (§12.6, IMG-LC6).
/// A hand may pair in several ways; each winning way is one <em>reading</em>. A call is right when it fits one reading (owner
/// decision Q3, 2026-11-07: the patterns a hand "has" are those of the reading that pays most; a call is right if it is within
/// any one reading and calls that reading's mandatory patterns).
/// </summary>
public static class WinPatterns
{
    private static readonly Face TwoMyriads = Face.Of(2, Suit.Myriads);
    private static readonly Face FourMyriads = Face.Of(4, Suit.Myriads);
    private static readonly Face FiveMyriads = Face.Of(5, Suit.Myriads);
    private static readonly Face EightMyriads = Face.Of(8, Suit.Myriads);
    private static readonly Face NineMyriads = Face.Of(9, Suit.Myriads);
    private static readonly Face FiveStrings = Face.Of(5, Suit.Strings);
    private static readonly Face EightStrings = Face.Of(8, Suit.Strings);
    private static readonly Face ThreeMyriads = Face.Of(3, Suit.Myriads);
    private static readonly Face ThreeStrings = Face.Of(3, Suit.Strings);
    private static readonly Face SevenCoins = Face.Of(7, Suit.Coins);

    /// <summary>Every distinct way the win reads, best paying first; empty when the cards do not win.</summary>
    public static IReadOnlyList<PatternTally> Readings(WinContext win)
    {
        ArgumentNullException.ThrowIfNull(win);
        var laid = win.LaidPairs;
        if (win.Loose.Count() + (2 * laid.Total) != HandShape.CardsToWin)
        {
            return [];
        }

        return HandShape.Arrangements(win.Loose)
            .Where(arrangement => arrangement.SamePairs + laid.SamePairs >= HandShape.SamePairsToWin)
            .Select(arrangement => Read(win, arrangement))
            .Distinct()
            .OrderByDescending(reading => reading.Points)
            .ToList();
    }

    /// <summary>Judges a call against the win (help picture IMG-LC6, docs/HOP-DONG-CHAN.md §12.6).</summary>
    public static CallVerdict Judge(WinContext win, PatternTally called)
    {
        ArgumentNullException.ThrowIfNull(called);
        var readings = Readings(win);
        if (readings.Count == 0)
        {
            throw new ArgumentException("The cards do not win: there is nothing to call.", nameof(win));
        }

        if (called.IsEmpty)
        {
            return new CallVerdict(CallOutcome.Silent, called, readings[0], 0, [], []);
        }

        foreach (var reading in readings)
        {
            if (Fits(called, reading))
            {
                return new CallVerdict(CallOutcome.Right, called, reading, called.Points, called.Items.Select(item => item.Pattern).ToList(), []);
            }
        }

        // Wrong: show it against the reading it comes closest to (most called patterns found in it).
        var closest = readings.MaxBy(reading => called.Items.Count(item => reading[item.Pattern] >= item.Times))!;
        var valid = called.Items.Where(item => closest[item.Pattern] >= item.Times).Select(item => item.Pattern).ToList();
        var invalid = called.Items.Where(item => closest[item.Pattern] < item.Times).Select(item => item.Pattern).ToList();
        return new CallVerdict(CallOutcome.Wrong, called, closest, 0, valid, invalid);
    }

    /// <summary>
    /// Whether a call fits a reading: nothing called that the reading lacks (one wrong pattern makes the whole call wrong), Suông
    /// alone, and every mandatory pattern of the reading called — except the lone wait of a heaven win, and the lone wait when a
    /// picture pattern (Hoa, Nhà, Cá) is called instead.
    /// </summary>
    private static bool Fits(PatternTally called, PatternTally reading)
    {
        if (!called.IsWithin(reading))
        {
            return false;
        }

        if (called[Pattern.Plain] > 0 && called.Items.Count() > 1)
        {
            return false;
        }

        foreach (var (pattern, _) in reading.Items)
        {
            if (!Patterns.Rules[pattern].Mandatory || called[pattern] > 0)
            {
                continue;
            }

            var excused = pattern == Pattern.LoneWait
                          && (reading[Pattern.HeavenWin] > 0 || Patterns.Pictures.Any(picture => called[picture] > 0));
            if (!excused)
            {
                return false;
            }
        }

        return true;
    }

    private static PatternTally Read(WinContext win, Arrangement arrangement)
    {
        var laid = win.LaidPairs;
        var samePairs = arrangement.SamePairs + laid.SamePairs;
        var rankPairs = arrangement.RankPairs + laid.RankPairs;
        var all = win.All.ToList();
        var reds = all.Count(face => face.IsRed);
        bool LooseSamePair(Face face) => arrangement.Pairs.Any(pair => pair.IsSamePair && pair.First == face);
        int Held(Face face) => all.Count(card => card == face);

        var tally = PatternTally.Empty;
        if (win.StreakEligible)
        {
            tally = tally.With(Pattern.Streak);
        }

        if (win.InOwnSpot)
        {
            tally = tally.With(Pattern.OwnSpot);
        }

        if (win.Way == WinWay.AtDeal)
        {
            tally = tally.With(Pattern.HeavenWin);
        }

        if (win.Earth)
        {
            tally = tally.With(Pattern.EarthWin);
        }

        if (win.Claims > 0)
        {
            tally = tally.With(Pattern.Claim, Math.Min(win.Claims, Patterns.Rules[Pattern.Claim].MostTimes));
        }

        if (win.Way == WinWay.ClaimWin)
        {
            tally = tally.With(Pattern.ClaimWin);
        }

        var eatenSamePairs = win.Laid.Where(group => group is { Kind: LaidKind.Eaten } && group.HandFace == group.TakenFace).ToList();
        var doubles = eatenSamePairs.GroupBy(group => group.HandFace).Count(faces => faces.Count() >= 2);
        if (doubles > 0)
        {
            tally = tally.With(Pattern.DoublePair, doubles);
        }

        if (win.WinningCard is { } winning && win.Way != WinWay.AtDeal
            && eatenSamePairs.Count(group => group.HandFace == winning) == 1 && LooseSamePair(winning))
        {
            tally = tally.With(Pattern.DoublePairWin);
        }

        if (win.FoursAtDeal > 0)
        {
            tally = tally.With(Pattern.HeavenFour, Math.Min(win.FoursAtDeal, Patterns.Rules[Pattern.HeavenFour].MostTimes));
        }

        if (win.NoPairAtDeal)
        {
            tally = tally.With(Pattern.NoPairStart);
        }

        // Bạch Thủ: six same pairs and four rank pairs, the winning card closing a same pair with the loose card it waited on.
        var sixAndFour = samePairs == 6 && rankPairs == 4;
        var loneWait = win.Way == WinWay.AtDeal
            ? sixAndFour
            : sixAndFour && win.WinningCard is { } card && LooseSamePair(card);
        if (loneWait)
        {
            tally = tally.With(win.WinningCard is { IsChiChi: true } ? Pattern.LoneWaitChiChi : Pattern.LoneWait);
        }

        if (samePairs == HandShape.PairsToWin)
        {
            tally = tally.With(Pattern.TenPairs);
        }

        if (reds == 0)
        {
            tally = tally.With(Pattern.AllBlack);
        }
        else if (reds == 8)
        {
            tally = tally.With(Pattern.EightRed);
        }
        else if (reds == 4 && Held(Face.ChiChi) == 4)
        {
            tally = tally.With(Pattern.FourChiChi);
        }

        var trios = new[] { Held(NineMyriads), Held(EightStrings), Held(Face.ChiChi) }.Min();
        if (trios > 0)
        {
            tally = tally.With(Pattern.RedTrio, trios);
        }

        var shrimps = new[] { Held(ThreeMyriads), Held(ThreeStrings), Held(SevenCoins) }.Min();
        if (shrimps > 0)
        {
            tally = tally.With(Pattern.Shrimp, shrimps);
        }

        // The picture patterns: an own-spot lone wait on Nhị Vạn (Hoa) or Bát Vạn (Cá).
        if (tally[Pattern.LoneWait] > 0 && win.InOwnSpot && win.WinningCard is { } won)
        {
            var ateFiveMyriads = win.Laid.Any(group => group.Kind == LaidKind.Eaten && group.Holds(FiveMyriads));
            if (won == EightMyriads && ateFiveMyriads)
            {
                tally = tally.With(Pattern.FishInCourtyard);
            }

            if (won == TwoMyriads && ateFiveMyriads)
            {
                tally = tally.With(Pattern.FlowerAtTemple);
            }

            if (won == EightMyriads && LooseSamePair(Face.ChiChi) && LooseSamePair(FiveStrings))
            {
                tally = tally.With(Pattern.Fisherman);
            }

            if (won == TwoMyriads && LooseSamePair(FourMyriads) && LooseSamePair(FiveMyriads))
            {
                tally = tally.With(Pattern.MansionFlower);
            }
        }

        // Suông: a win with nothing special.
        return tally.IsEmpty ? tally.With(Pattern.Plain) : tally;
    }
}

public enum CallOutcome
{
    /// <summary>The call fits the win: it pays its points.</summary>
    Right = 1,

    /// <summary>A pattern the win lacks, too many times, Suông with others, or a mandatory pattern left out.</summary>
    Wrong = 2,

    /// <summary>Nothing called (the call clock ran out): no win paid, no penalty (owner decision Q9, 2026-11-07).</summary>
    Silent = 3,
}

/// <param name="Outcome">How the call judged.</param>
/// <param name="Called">What was called.</param>
/// <param name="Reading">The reading the call fits (right), comes closest to (wrong), or the best one (silent).</param>
/// <param name="Points">The call's points when right; 0 otherwise.</param>
/// <param name="Valid">Called patterns the reading has (the client's "cước đúng").</param>
/// <param name="Invalid">Called patterns the reading lacks (the client's "Xướng Sai").</param>
public sealed record CallVerdict(
    CallOutcome Outcome,
    PatternTally Called,
    PatternTally Reading,
    int Points,
    IReadOnlyList<Pattern> Valid,
    IReadOnlyList<Pattern> Invalid);
