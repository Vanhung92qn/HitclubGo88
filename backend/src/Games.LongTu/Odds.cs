namespace Games.LongTu;

/// <summary>
/// How the rest of a round can fall, counted exactly: the number of equally likely ways the cards still to be turned over can be dealt, by
/// who wins. Every count is a number of card-level selections, so the three together are the whole space — their ratios ARE the
/// probabilities, with no rounding anywhere (contract §2).
/// </summary>
/// <param name="BlueWins">Ways the blue side ends with the higher score.</param>
/// <param name="RedWins">Ways the red side does.</param>
/// <param name="Draws">Ways the two end level.</param>
public readonly record struct Chances(long BlueWins, long RedWins, long Draws)
{
    /// <summary>Every way, drawn and level alike.</summary>
    public long All => checked(BlueWins + RedWins + Draws);

    /// <summary>The ways <paramref name="side"/> wins.</summary>
    public long WinsOf(BetSide side) => side == BetSide.Blue ? BlueWins : RedWins;
}

/// <summary>One betting turn's two quotes, in hundredths (the wire's <c>cB.bSBOdd</c> and <c>cB.rSBOdd</c> × 100).</summary>
/// <param name="BlueHundredths">What a winning stake on blue gets back, stake included; <see cref="Odds.Closed"/> when the cell is shut.</param>
/// <param name="RedHundredths">The same for red.</param>
public readonly record struct TurnOdds(int BlueHundredths, int RedHundredths)
{
    /// <summary>The quote of <paramref name="side"/>.</summary>
    public int Of(BetSide side) => side == BetSide.Blue ? BlueHundredths : RedHundredths;

    /// <summary>Whether <paramref name="side"/> takes bets this turn at all.</summary>
    public bool Takes(BetSide side) => Of(side) > Odds.Closed;
}

/// <summary>
/// What each side is quoted at each betting turn (contract §2) [ĐỊNH NGHĨA — no rules picture in either client]. The client shows two
/// quotes a turn, one a side (T595/LongTuEntryButton.ts:64-67), and pays <c>stake × quote</c>; from the second turn on the sides are no
/// longer even, so one constant would be money for nothing (by the third turn a hand can be certain). So every cell is priced off the board
/// in front of it, at one return:
/// <list type="bullet">
/// <item>The quote is the one that makes a stake on that cell come back at exactly <see cref="RtpPercent"/> % — a draw's refund counted in:
///   <c>P(win) × quote + P(draw) × 1 = 0.97</c>, so <c>quote = (0.97 × ways − draws) / wins</c>, every count exact over the cards not yet
///   turned over (<see cref="Chances"/>). Rounded DOWN to the hundredth, so the house keeps at least its margin.</item>
/// <item>Which means the return is the same WHATEVER the player does — one side or both, one turn or three, early or after watching two
///   cards fall: every cell on every board pays 0.97, give or take the rounding down. There is nothing to pick and no sure thing to find
///   (contract §2).</item>
/// <item>A side that CANNOT win — no pair of last cards would do it — is quoted <see cref="Closed"/>, and the wire sends its cell an
///   <c>eid</c> of −1: the client hides the quote and ignores the tap (contract §2).</item>
/// <item>🔴 So is a side whose fair quote comes out at <see cref="LeastHundredths"/> or less (the lead, 2026-12-27): a player who wins and
///   gets back no more than the stake reads it as a fault. Lifting such a quote to 1.00 instead would be a money printer — stake the limit on
///   the certain side every round and take the difference with no risk —, so the cell is closed rather than priced. Once a round is settled
///   beyond doubt both cells of the turn are closed, one for no win and one for too small a one; the last cards are still turned over.</item>
/// <item>And so is one over <see cref="MaxHundredths"/>: holding such a cell AT the cap instead would pay a fraction of what the bet is
///   worth (a ×500 chance sold at ×100 returns about 19 %), which is the one thing that would break the line above. A closed cell is honest;
///   a capped one is a trap. The cap also keeps the largest payout, 100,000,000 × 100, far inside
///   <c>MoneyLimits.MaxAbsoluteAmount</c>.</item>
/// </list>
/// </summary>
public static class Odds
{
    /// <summary>What a round gives back, as a percentage of what is staked on it, whatever the player does.</summary>
    public const int RtpPercent = 97;

    /// <summary>The highest quote offered, in hundredths: ×100. Over it the cell is closed, not capped.</summary>
    public const int MaxHundredths = 10_000;

    /// <summary>The quote of a cell that takes no bets: the client hides it and ignores the tap.</summary>
    public const int Closed = 0;

    /// <summary>
    /// The quote a cell must beat to be offered at all, in hundredths: ×1.00. At it or under, winning would give back no more than the
    /// stake, so the cell is closed instead (the lead, 2026-12-27).
    /// </summary>
    public const int LeastHundredths = 100;

    /// <summary>Pascal's triangle up to the four cards of a rank. Static: <see cref="Choose"/> is called inside the DP's innermost loop.</summary>
    private static readonly long[][] Binomials =
    [
        [1],
        [1, 1],
        [1, 2, 1],
        [1, 3, 3, 1],
        [1, 4, 6, 4, 1],
    ];

    /// <summary>
    /// The quote, in hundredths, of a side that wins in <paramref name="wins"/> of the ways, loses in <paramref name="losses"/> and is
    /// refunded in <paramref name="draws"/>: <c>⌊(<see cref="RtpPercent"/> × ways − 100 × draws) / wins⌋</c>, the one price at which the
    /// cell returns <see cref="RtpPercent"/> % of what goes on it. <see cref="Closed"/> when the side cannot win at all, when the quote
    /// would be <see cref="LeastHundredths"/> or less, or when it would be over <see cref="MaxHundredths"/>.
    /// </summary>
    public static int Hundredths(long wins, long losses, long draws)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(wins);
        ArgumentOutOfRangeException.ThrowIfNegative(losses);
        ArgumentOutOfRangeException.ThrowIfNegative(draws);
        if (wins == 0)
        {
            return Closed;
        }

        var ways = checked(wins + losses + draws);
        var quote = checked((RtpPercent * ways) - (100 * draws)) / wins;
        return quote > LeastHundredths && quote <= MaxHundredths ? (int)quote : Closed;
    }

    /// <summary>Both quotes of a turn at which <paramref name="chances"/> stand.</summary>
    public static TurnOdds Quote(Chances chances) => new(
        Hundredths(chances.BlueWins, chances.RedWins, chances.Draws),
        Hundredths(chances.RedWins, chances.BlueWins, chances.Draws));

    /// <summary>
    /// The quotes of all <see cref="RoundRules.Turns"/> betting turns of <paramref name="deal"/>, turn 0 first: each counted on the cards
    /// turned over by the time that turn opens, and so fixed when the round opens (contract §2). A lever that swaps the last cards at the
    /// close does not touch them.
    /// </summary>
    public static TurnOdds[] ForRound(Deal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        var quotes = new TurnOdds[RoundRules.Turns];
        for (var turn = 0; turn < quotes.Length; turn++)
        {
            var (blue, red) = deal.Shown(turn);
            quotes[turn] = Quote(ChancesAfter(blue, red));
        }

        return quotes;
    }

    /// <summary>
    /// How the round can still fall once <paramref name="blueShown"/> and <paramref name="redShown"/> are on the table: each side draws
    /// the same number more, from the cards nobody has seen, every selection equally likely.
    /// </summary>
    public static Chances ChancesAfter(IReadOnlyList<int> blueShown, IReadOnlyList<int> redShown)
    {
        ArgumentNullException.ThrowIfNull(blueShown);
        ArgumentNullException.ThrowIfNull(redShown);
        if (blueShown.Count != redShown.Count)
        {
            throw new ArgumentException("The two sides have turned over as many cards as each other.", nameof(blueShown));
        }

        if (blueShown.Count > Deck.PerSide)
        {
            throw new ArgumentOutOfRangeException(nameof(blueShown), blueShown.Count, $"A side holds at most {Deck.PerSide} cards.");
        }

        var toCome = Deck.PerSide - blueShown.Count;
        var ahead = Deck.ScoreOf(blueShown) - Deck.ScoreOf(redShown);
        if (toCome == 0)
        {
            return ahead switch
            {
                > 0 => new Chances(1, 0, 0),
                < 0 => new Chances(0, 1, 0),
                _ => new Chances(0, 0, 1),
            };
        }

        return Count(Deck.RanksLeft(blueShown.Concat(redShown)), toCome, ahead);
    }

    /// <summary>
    /// Counts every way <paramref name="toCome"/> more cards can go to each side out of <paramref name="ranksLeft"/> (rank 1 first), by how
    /// the round then ends, with the blue side already <paramref name="ahead"/> points up.
    /// <para>
    /// Rank by rank: of the <c>c</c> cards left of a rank, <c>i</c> go to blue and <c>j</c> to red in <c>C(c, i) × C(c − i, j)</c> ways —
    /// which counts the CARDS, suits and all, so every selection of real cards is counted once. What the sides hold of the same rank cancels,
    /// so the only thing carried along is how many cards each side still needs and how far apart the scores are; that keeps the work to a few
    /// hundred thousand additions of whole numbers, exact (contract §2).
    /// </para>
    /// </summary>
    private static Chances Count(int[] ranksLeft, int toCome, int ahead)
    {
        // The scores can part by at most 13 a card, either way.
        var span = Deck.Ranks * toCome;
        var width = (2 * span) + 1;
        var ways = new long[toCome + 1, toCome + 1, width];
        ways[0, 0, span] = 1;
        for (var rank = 1; rank <= Deck.Ranks; rank++)
        {
            var left = ranksLeft[rank - 1];
            if (left == 0)
            {
                continue;
            }

            var next = new long[toCome + 1, toCome + 1, width];
            for (var toBlue = 0; toBlue <= toCome; toBlue++)
            {
                for (var toRed = 0; toRed <= toCome; toRed++)
                {
                    for (var apart = 0; apart < width; apart++)
                    {
                        var standing = ways[toBlue, toRed, apart];
                        if (standing == 0)
                        {
                            continue;
                        }

                        for (var blue = 0; blue <= Math.Min(left, toCome - toBlue); blue++)
                        {
                            for (var red = 0; red <= Math.Min(left - blue, toCome - toRed); red++)
                            {
                                var selections = Choose(left, blue) * Choose(left - blue, red);
                                var moved = apart + (rank * (blue - red));
                                next[toBlue + blue, toRed + red, moved] = checked(
                                    next[toBlue + blue, toRed + red, moved] + (standing * selections));
                            }
                        }
                    }
                }
            }

            ways = next;
        }

        long blueWins = 0;
        long redWins = 0;
        long draws = 0;
        for (var apart = 0; apart < width; apart++)
        {
            var standing = ways[toCome, toCome, apart];
            if (standing == 0)
            {
                continue;
            }

            switch (ahead + apart - span)
            {
                case > 0:
                    blueWins = checked(blueWins + standing);
                    break;
                case < 0:
                    redWins = checked(redWins + standing);
                    break;
                default:
                    draws = checked(draws + standing);
                    break;
            }
        }

        return new Chances(blueWins, redWins, draws);
    }

    /// <summary>How many ways to take <paramref name="taken"/> of <paramref name="of"/>, for the four cards of a rank.</summary>
    private static long Choose(int of, int taken) => Binomials[of][taken];
}
