using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Poker;
using Platform.GameHost.Tables;
using Platform.Protocol.Poker;
using Platform.Protocol.Tables;
using PokerRules = Games.Poker;

namespace Platform.GameHost.Games.Poker;

/// <summary>
/// Poker — Texas Hold'em — as the card tables host it (docs/THIET-KE-POKER.md §4; contract: docs/HOP-DONG-POKER.md): what the
/// game states of its tables, the deal, and the table's snapshot. Everything of a round in progress is <see cref="PokerRound"/>;
/// every rule is <c>Games.Poker</c>'s. One instance serves every table: it holds nothing.
/// </summary>
/// <remarks>
/// A game of the TABLE STACK (docs/THIET-KE-VI-BAN.md), as Liêng: a seat buys its chips (699, the frame's), keeps them across
/// rounds and is dealt in with what it has — two stakes of them at least, the big blind (seam 2 revision 5). It knows no
/// socket, no ledger and no database: the frame moves the money, owns the clocks, the readiness and the countdown (204 / 5 /
/// 754 / 698) and tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// <para>Hitclub's and Go88's tables are this game too, under the same id 6 (the rules match Sunwin's: docs/cong/SO-LUAT-NHOM-A.md §15):
/// only their frames differ, drawn for the host's wire (docs/cong/go88/HOP-DONG-POKER.md).</para>
/// </remarks>
/// <param name="wire">The wire its tables are told on (<see cref="TableWireKind"/>): the host's, one for all its tables.</param>
internal sealed class PokerGame(TableWireKind wire) : ITableGame, ISteerableDeal
{
    /// <summary>The named hands of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): four of a face, a straight flush — the seat's final hand with the whole board.</summary>
    public const string FourOfAKindHand = "four_of_a_kind";

    public const string StraightFlushHand = "straight_flush";

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.Poker</c> that decides who may bet what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>R17: 2 % of each share of each pot, on what its winner takes from the others (docs/THIET-KE-POKER.md §3).</summary>
    public const int RakeBasisPoints = 200;

    /// <summary>R1: tables of five and of nine seats; a round is dealt to two or more.</summary>
    private static readonly int[] TableSizes = [5, 9];

    /// <summary>R2: the fifteen stakes of the card tables, <c>b</c> the small blind.</summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    /// <summary>
    /// R3: a sitting buys forty stakes at least (<c>mMBI</c>, 20 big blinds) and holds two hundred at the most (<c>MMBI</c>,
    /// 100 big blinds); a seat is dealt in with two stakes — the big blind — at least (F1, seam 2 revision 5): its page takes
    /// 2b off a big blind itself and opens the top-up below 2b (AlonePokerFullScreenGameView.ts:1384, 2086-2096).
    /// </summary>
    internal static BuyInRules BuyIn { get; } = new(LeastStakes: 40, MostStakes: 200, DealtFromStakes: RoundSetup.BigBlindStakes);

    public int GameId => PokerWire.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        PokerRules.Deal.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(PokerWire.BettingCountdown, PokerClock.Countdown),
        RulesVersion,
        RakeBasisPoints,
        PokerClock.ResultDisplay,
        TableListing.EveryTable,
        BuyIn);

    /// <summary>757 raises, 758 calls, 759 folds, 760 checks (AlonePokerMessageManager.ts:18-34). 699 is the frame's.</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(PokerWire.Raise, PokerWire.Call, PokerWire.Fold, PokerWire.Check);

    /// <summary>A game of the table stack holds nothing per round: the frame never asks it (<see cref="TableRules.BuyIn"/>).</summary>
    public long HoldFor(long stake, int dealt) =>
        throw new NotSupportedException("Poker plays from the table stack: a seat brings its chips, nothing is held per round.");

    /// <summary>The button of the table's previous round — this round's passes on to the next seat dealt in (R4) — or null at the table's first round, where it is drawn.</summary>
    public string ParametersOf(DealRequest request) =>
        PreviousButton(request) is { } seat
            ? $$"""{"previousButton":{{seat.ToString(CultureInfo.InvariantCulture)}}}"""
            : """{"previousButton":null}""";

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it once a card dealt: two a
    /// seat and five for the board; <c>Deal.ChooseButton</c> once more at a table's first round), each seat with the chips it
    /// brings (<see cref="DealRequest.Chips"/>: what its stack held at the deal, under its lock).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public ImmutableArray<string> NamedHands { get; } = [FourOfAKindHand, StraightFlushHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        if (request.Chips.Length != request.Seats.Length)
        {
            throw new ArgumentException("A seat of the table stack is dealt in with the chips it brings: one amount a seat.", nameof(request));
        }

        var shuffle = new Shuffle(random);
        var deal = PokerRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], shuffle);
        return new Drawn(deal, PokerRules.Deal.ChooseButton(deal, PreviousButton(request), shuffle));
    }

    public ITableRound Round(DealRequest request, object drawn)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (deal, button) = (Drawn)drawn;
        var chips = request.Seats.Select((dealt, at) => (dealt.Seat, Chips: request.Chips[at])).ToDictionary(seat => seat.Seat, seat => seat.Chips);
        return PokerRound.Dealt(request, new RoundSetup(deal, chips, request.Stake, Rules.RakeBasisPoints, button), wire);
    }

    /// <summary>
    /// EXACT: two seats' strengths compare as their hands do at a showdown — the seat's best five of its two cards and the
    /// whole board (<see cref="HandEvaluator.Evaluate"/>), the same number the settlement compares.
    /// </summary>
    public long Strength(object drawn, int seat) => Final((Drawn)drawn, seat).Value;

    public bool Holds(object drawn, int seat, string named) => (named, Final((Drawn)drawn, seat).Category) switch
    {
        (FourOfAKindHand, HandCategory.FourOfAKind) => true,
        (StraightFlushHand, HandCategory.StraightFlush or HandCategory.RoyalFlush) => true,
        _ => false,
    };

    /// <summary>
    /// 202 for a page that does not resume a round (docs/HOP-DONG-POKER.md §4): the table, each seat's chips (<c>m</c>) and its
    /// main balance with them (<c>rM</c>), the buy-in's bounds. While a round is played this page only watches it, and no
    /// round is asked: each seat dealt in is drawn as it was dealt — no bet, no board, no marks — and the 751 / 753 / 752 that
    /// follow bring the page up to date (§4.3, probe P7).
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return PokerFrames.Snapshot(table, BuyIn.LeastBuyIn(table.Stake), BuyIn.MostBuyIn(table.Stake));
    }

    /// <summary>The seat's final hand: its two cards and the five of the board.</summary>
    private static HandValue Final(Drawn drawn, int seat)
    {
        Card[] cards = [.. drawn.Deal.HoleOf(seat).Cards, .. drawn.Deal.Board];
        return HandEvaluator.Evaluate(cards);
    }

    /// <summary>The button of the table's previous round: the frame hands a game no memory before it has dealt once.</summary>
    private static int? PreviousButton(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Memory switch
        {
            null => null,
            PokerMemory memory => memory.PreviousButton,
            _ => throw new ArgumentException($"A Poker table remembers its previous button, not {request.Memory.GetType().Name}.", nameof(request)),
        };
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }

    /// <summary>A deal not yet a round, and the seat of its button.</summary>
    private sealed record Drawn(PokerRules.Deal Deal, int Button);
}

/// <summary>What a Poker table remembers from one round to the next (<see cref="DealRequest.Memory"/>): the seat of its button.</summary>
internal sealed record PokerMemory(int PreviousButton);
