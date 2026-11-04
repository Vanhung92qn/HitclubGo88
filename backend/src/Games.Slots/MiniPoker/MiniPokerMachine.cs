namespace Games.Slots.MiniPoker;

/// <summary>
/// Mini Poker (gid 199, bundle slot_mnpk): five cards, drawn evenly from one deck, paid by the table the client prints
/// (slot_mnpk/data/sprites/main/tut_mnpk.png): its RTP is that table's over the deck, with no weights to set.
/// </summary>
public sealed class MiniPokerMachine : ISlotMachine
{
    public const short Gid = 199;

    /// <summary>The one line a spin names: <c>ls:[0]</c> (MiniPokerGameView.ts:243).</summary>
    private static readonly int[][] TheLine = [[]];

    /// <summary>Parts of ten thousand of the stake, by rank: "Hệ số" of tut_mnpk.png.</summary>
    public static readonly IReadOnlyDictionary<HandRank, int> Paytable = new Dictionary<HandRank, int>
    {
        [HandRank.StraightFlush] = 10_000_000,
        [HandRank.FourOfAKind] = 1_500_000,
        [HandRank.FullHouse] = 500_000,
        [HandRank.Flush] = 200_000,
        [HandRank.Straight] = 130_000,
        [HandRank.Triple] = 80_000,
        [HandRank.TwoPair] = 50_000,
        [HandRank.JacksOrBetter] = 25_000,
    };

    // The client's words for a hand, MauBinh_CardLib.ts:75.
    private static readonly Dictionary<HandRank, string> Words = new()
    {
        [HandRank.JackStraightFlush] = "Thùng Phá Sảnh",
        [HandRank.StraightFlush] = "Thùng Phá Sảnh",
        [HandRank.FourOfAKind] = "Tứ Quý",
        [HandRank.FullHouse] = "Cù Lũ",
        [HandRank.Flush] = "Thùng",
        [HandRank.Straight] = "Sảnh",
        [HandRank.Triple] = "Xám Cô",
        [HandRank.TwoPair] = "Thú",
        [HandRank.JacksOrBetter] = "Đôi J+",
        // Never in the client's words: it shows a pair only when it pays (MiniPokerGameView.ts:205). The history tells every spin.
        [HandRank.LowPair] = "Đôi",
        [HandRank.HighCard] = "Mậu Thầu",
    };

    public short GameId => Gid;

    public IReadOnlyList<long> Stakes { get; } = [100, 1_000, 10_000];

    public IReadOnlyList<IReadOnlyList<int>> Lines => TheLine;

    public long? TotalBet(long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Stakes.Contains(stake) && lines.Count == 1 && lines[0] == 0 ? stake : null;
    }

    public IReadOnlyList<short> Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        Span<short> deck = stackalloc short[Hand.Deck];
        for (short code = 0; code < Hand.Deck; code++)
        {
            deck[code] = code;
        }

        var cards = new short[Hand.Size];
        for (var i = 0; i < Hand.Size; i++)
        {
            var pick = i + random.NextBelow(Hand.Deck - i);
            (deck[i], deck[pick]) = (deck[pick], deck[i]);
            cards[i] = deck[i];
        }

        return cards;
    }

    public IReadOnlyList<short> DrawJackpot(IRandomSource random, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(random);

        // Four runs hold a Jack, from 7-J to 10-A, in four suits: sixteen hands. Numbers 7..14, the Ace's code being 0..3.
        var lowest = 7 + random.NextBelow(4);
        var suit = random.NextBelow(4);
        var cards = new short[Hand.Size];
        for (var i = 0; i < Hand.Size; i++)
        {
            var number = lowest + i;
            cards[i] = (short)(((number == 14 ? 1 : number) - 1) * 4 + suit);
        }

        // In no particular order: the reels stop on them one by one.
        for (var i = Hand.Size - 1; i > 0; i--)
        {
            var pick = random.NextBelow(i + 1);
            (cards[i], cards[pick]) = (cards[pick], cards[i]);
        }

        return cards;
    }

    public bool Accepts(IReadOnlyList<short> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        return symbols.Count == Hand.Size && symbols.All(code => code is >= 0 and < Hand.Deck) && symbols.Distinct().Count() == Hand.Size;
    }

    public SpinOutcome Evaluate(IReadOnlyList<short> symbols, long stake, IReadOnlyList<int> lines)
    {
        var rank = Hand.Rank(symbols);
        if (rank == HandRank.JackStraightFlush)
        {
            return new SpinOutcome([new LineWin(0, 0, Jackpot: true)], 0, Jackpot: true);
        }

        if (!Paytable.TryGetValue(rank, out var rate))
        {
            return new SpinOutcome([], 0, Jackpot: false);
        }

        var won = PayRates.Pay(stake, rate);
        return new SpinOutcome([new LineWin(0, won, Jackpot: false)], won, Jackpot: false);
    }

    public string Describe(IReadOnlyList<short> symbols, bool jackpot) => jackpot ? "Nổ Hũ" : Words[Hand.Rank(symbols)];

    /// <summary>The five cards in the order dealt, as in <c>sbs</c> (seen on the real client, 2026-11-05).</summary>
    public IReadOnlyList<short> HistorySymbols(IReadOnlyList<short> symbols) => symbols;
}
