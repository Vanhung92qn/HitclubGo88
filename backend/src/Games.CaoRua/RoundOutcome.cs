using System.Collections.Immutable;

namespace Games.CaoRua;

/// <summary>A seat's hand and what it is worth.</summary>
public readonly record struct SeatScore(int Seat, HandScore Score);

/// <summary>One card a seat still tied drew from the stock, in one round of drawing.</summary>
public readonly record struct ExtraDraw(int Seat, Card Card);

/// <summary>
/// How a round of Cào Rùa ends (docs/cong/go88/HOP-DONG-CAO-RUA.md §4.2-4.4) — decided by the deal alone: turning cards over
/// changes nothing (§4.5).
/// <list type="bullet">
/// <item>The best rank alone wins (three faces above 9, then 9 down to 0).</item>
/// <item>Several seats of the best rank draw: each seat still tied takes the next card of the stock, in the deal's order, and only
/// the cards of THAT round are compared (their points: K=Q=J=10 &lt; A &lt; 2 &lt; … &lt; 9); the best alone wins, the seats that
/// tie at the best draw again.</item>
/// <item>A round of drawing the stock has too few cards for: the seats still tied share the pot (<see cref="Settlement"/>).</item>
/// <item>The seat dealt J♥ Q♥ K♥ is paid a bonus by the house, whether it wins or not (§4.4; the lead's B1).</item>
/// </list>
/// </summary>
public sealed class RoundOutcome
{
    /// <summary>The codes of J♥, Q♥ and K♥ (BaCayController.ts checkCardJqkHeart :1057-1065).</summary>
    public static readonly ImmutableArray<int> JqkHeartsCodes = [43, 47, 51];

    private RoundOutcome(ImmutableArray<SeatScore> scores, ImmutableArray<ImmutableArray<ExtraDraw>> extraRounds, ImmutableArray<int> winners, int? jqkHeartsSeat)
    {
        Scores = scores;
        ExtraRounds = extraRounds;
        Winners = winners;
        JqkHeartsSeat = jqkHeartsSeat;
    }

    /// <summary>Every seat of the deal and its hand's worth, in the deal's order.</summary>
    public ImmutableArray<SeatScore> Scores { get; }

    /// <summary>The rounds of drawing, in order: each holds the seats still tied before it, in the deal's order. Empty when the best rank was alone.</summary>
    public ImmutableArray<ImmutableArray<ExtraDraw>> ExtraRounds { get; }

    /// <summary>The seat that won, or — the stock having run out on a tie — the seats that share the pot, in the deal's order.</summary>
    public ImmutableArray<int> Winners { get; }

    /// <summary>The seat dealt exactly J♥ Q♥ K♥: at most one (the deck has one of each card).</summary>
    public int? JqkHeartsSeat { get; }

    public static RoundOutcome Of(Deal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        var scores = deal.Hands.Select(hand => new SeatScore(hand.Seat, HandScore.Of(hand.Cards))).ToImmutableArray();
        var best = scores.Max(score => score.Score.Rank);
        var tied = scores.Where(score => score.Score.Rank == best).Select(score => score.Seat).ToList();

        var rounds = ImmutableArray.CreateBuilder<ImmutableArray<ExtraDraw>>();
        var next = 0;
        while (tied.Count > 1 && deal.Stock.Length - next >= tied.Count)
        {
            var drawn = tied.Select(seat => new ExtraDraw(seat, deal.Stock[next++])).ToImmutableArray();
            rounds.Add(drawn);
            var top = drawn.Max(draw => draw.Card.Points);
            tied = [.. drawn.Where(draw => draw.Card.Points == top).Select(draw => draw.Seat)];
        }

        int? bonus = null;
        foreach (var hand in deal.Hands)
        {
            if (hand.Cards.All(card => JqkHeartsCodes.Contains(card.Code)))
            {
                bonus = hand.Seat;
            }
        }

        return new RoundOutcome(scores, rounds.ToImmutable(), [.. tied], bonus);
    }

    public HandScore ScoreOf(int seat)
    {
        foreach (var score in Scores)
        {
            if (score.Seat == seat)
            {
                return score.Score;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
    }
}
