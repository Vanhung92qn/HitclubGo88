namespace Platform.GameHost.CardBots;

/// <summary>
/// How long ONE bot takes over a move, as a person would (docs/THIET-KE-BOT-GAME-BAI.md §4.10; the owner 2026-11-01: "chưa gì bot đã
/// đánh liền không có suy nghĩ"). The admin's range is the scale; where in it a move lands goes by what the move asks: a seat with
/// nothing to play says so quickly, the opening of a long hand takes a while; a long play takes the fingers longer; now and then a
/// person simply takes their time. Each bot keeps its own tempo for as long as it exists, some quick, some slow.
/// </summary>
/// <param name="draw">A number in [0, 1): the source of the time's variation.</param>
internal sealed class CardBotThinking(long playerId, CardBotTiming timing, TimeSpan most, Func<double> draw)
{
    // The tempo of a bot: this far from its slowest to its quickest, by its id, the golden ratio spreading the ids evenly.
    private const double QuickestTempo = 0.75;
    private const double TempoSpan = 0.6;
    private const double GoldenRatio = 0.6180339887498949;

    // One decision in this many gets a person's pause on top: a look round the table, a look at the phone.
    private const double LongPauseShare = 0.05;

    private static readonly TimeSpan LongPauseLeast = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongPauseMost = TimeSpan.FromSeconds(6);

    // What a person's fingers add for each card past the first.
    private static readonly TimeSpan PerCardLeast = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan PerCardMost = TimeSpan.FromMilliseconds(280);

    // The look at a hand just dealt, once the page has shown it.
    private static readonly TimeSpan LookLeast = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan LookMost = TimeSpan.FromMilliseconds(2_500);

    /// <summary>The bot's own tempo: what its time over any move is multiplied by. By its id alone: every host, every sitting.</summary>
    public double Tempo { get; } = QuickestTempo + (TempoSpan * Fraction(Math.Abs(playerId) * GoldenRatio));

    /// <summary>The bot's look at the hand it was just dealt, once its page has shown it.</summary>
    public TimeSpan LookAtTheDeal() => Between(LookLeast, LookMost) * Tempo;

    /// <summary>The time over <paramref name="intent"/>, never past the game's most, never under the admin's least.</summary>
    public TimeSpan Over(CardBotIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        var time = intent.Pace == CardBotPace.Arrange ? Arranging() : Moving(intent);
        var least = intent.Pace == CardBotPace.Arrange ? timing.ArrangeLeast : timing.ThinkLeast;
        return time < least ? least : time > most ? most : time;
    }

    // Laying out thirteen cards: anywhere in the admin's range, a slow bot later in it.
    private TimeSpan Arranging() => Between(timing.ArrangeLeast, timing.ArrangeMost) * Tempo;

    private TimeSpan Moving(CardBotIntent intent)
    {
        var (from, to) = intent.Effort switch
        {
            CardBotEffort.Nothing => (0.0, 0.2),
            CardBotEffort.Easy => (0.05, 0.4),
            CardBotEffort.Hard => (0.35, 1.0),
            _ => (0.15, 0.65),
        };

        // Most decisions at the quick end of their range, a long one now and then.
        var drawn = draw();
        var span = timing.ThinkMost - timing.ThinkLeast;
        var time = timing.ThinkLeast + (span * (from + ((to - from) * drawn * drawn)));
        time *= Tempo;
        if (intent.Cards > 1)
        {
            time += Between(PerCardLeast, PerCardMost) * (intent.Cards - 1);
        }

        return intent.Effort != CardBotEffort.Nothing && draw() < LongPauseShare ? time + Between(LongPauseLeast, LongPauseMost) : time;
    }

    private TimeSpan Between(TimeSpan least, TimeSpan greatest) => least + ((greatest - least) * draw());

    private static double Fraction(double value) => value - Math.Floor(value);
}
