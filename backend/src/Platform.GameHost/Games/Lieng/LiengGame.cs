using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Tables;
using Platform.Protocol.Lieng;
using Platform.Protocol.Tables;
using LiengRules = Games.Lieng;

namespace Platform.GameHost.Games.Lieng;

/// <summary>
/// Liêng as the card tables host it (docs/THIET-KE-LIENG.md §4; contract: docs/HOP-DONG-LIENG.md): what the game states of
/// its tables, the deal, and the table's snapshot. Everything of a round in progress is <see cref="LiengRound"/>; every
/// rule is <c>Games.Lieng</c>'s. One instance serves every table of its version: it holds nothing but the version.
/// </summary>
/// <remarks>
/// A game of the TABLE STACK (docs/THIET-KE-VI-BAN.md): a seat buys its chips (699, the frame's), keeps them across rounds
/// and is dealt in with what it has. It knows no socket, no ledger and no database: the frame moves the money, owns the
/// clocks, the readiness and the countdown (204 / 5 / 708 / 698) and tells the frames; this class and its round only say
/// WHAT is dealt, told, asked and paid.
/// <para>A version per canonical game id (<see cref="LiengVariants"/>): Sunwin's under 5, one betting round; Hitclub's and Go88's
/// under 2005, three. Its rounds, their settlement and its rake are all of the one version the id names; the table itself —
/// sizes, stakes, buy-in, clocks, the commands it takes — is the same for both.</para>
/// <para>Its frames are drawn for the host's wire (<see cref="TableWireKind"/>): Sunwin's as they always were, the generation-B wire's as
/// its page reads them (docs/cong/go88/HOP-DONG-LIENG.md) — and on that wire alone a round answers its page's echoes with nothing
/// (<see cref="LiengRound"/>). The wire names no version: a host's table of gids decides which version its pages play.</para>
/// </remarks>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
/// <param name="wire">The wire its tables are told on: the host's, one for all its tables.</param>
internal sealed class LiengGame(int gameId, TableWireKind wire) : ITableGame, ISteerableDeal
{
    /// <summary>The named hands of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): "Sáp", three of a face; "Liêng", three in a row.</summary>
    public const string TripleHand = "triple";

    public const string StraightHand = "straight";

    // A strength: the kind above every height, the height above every best card (a height is 14 at the most; a card is
    // one of 4 × 13: its suit's strength, then its rank from the two).
    private const long KindWeight = 1_000_000;
    private const long HeightWeight = 1_000;
    private const int Ranks = 13;
    private const int LowestRank = 2;

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.Lieng</c> that decides who may bet what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>M1: tables of five and of nine seats; a round is dealt to two or more.</summary>
    private static readonly int[] TableSizes = [5, 9];

    /// <summary>M1: the fifteen stakes of the card tables, as Tiến Lên serves them.</summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    /// <summary>M2: a sitting buys ten stakes at least (<c>mMBI</c>) and holds a hundred at the most (<c>MMBI</c>).</summary>
    internal static BuyInRules BuyIn { get; } = new(LeastStakes: 10, MostStakes: 100);

    // The version's rules. A round carries them (RoundSetup.Rules) and is settled by them.
    private readonly LiengVariant _variant = LiengVariants.Of(gameId);

    public int GameId => _variant.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        LiengRules.Deal.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(LiengWire.BettingCountdown, LiengClock.Countdown),
        RulesVersion,
        LiengVariants.Of(gameId).RakeBasisPoints,
        LiengClock.ResultDisplay,
        TableListing.EveryTable,
        BuyIn);

    /// <summary>704 raises, 705 calls, 706 folds, 710 checks, 709 shows cards (AloneLiengMessageManager.ts:19-35). 699 is the frame's.</summary>
    public IReadOnlySet<long> RoomCommands { get; } =
        FrozenSet.Create(LiengWire.Raise, LiengWire.Call, LiengWire.Fold, LiengWire.Check, LiengWire.Show);

    /// <summary>A game of the table stack holds nothing per round: the frame never asks it (<see cref="TableRules.BuyIn"/>).</summary>
    public long HoldFor(long stake, int dealt) =>
        throw new NotSupportedException("Liêng plays from the table stack: a seat brings its chips, nothing is held per round.");

    /// <summary>
    /// The seat that won the table's previous round — the one the seat that bets first comes after (L4) — or null at the
    /// table's first round, where that seat is drawn.
    /// </summary>
    public string ParametersOf(DealRequest request) =>
        PreviousWinner(request) is { } seat
            ? $$"""{"previousWinner":{{seat.ToString(CultureInfo.InvariantCulture)}}}"""
            : """{"previousWinner":null}""";

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it three times a seat dealt
    /// in; <c>Deal.ChooseFirstSeat</c> once more at a table's first round), each seat with the chips it brings
    /// (<see cref="DealRequest.Chips"/>: what its stack held at the deal, under its lock).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public ImmutableArray<string> NamedHands { get; } = [TripleHand, StraightHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        if (request.Chips.Length != request.Seats.Length)
        {
            throw new ArgumentException("A seat of the table stack is dealt in with the chips it brings: one amount a seat.", nameof(request));
        }

        var shuffle = new Shuffle(random);
        var deal = LiengRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], shuffle);
        return new Drawn(deal, LiengRules.Deal.ChooseFirstSeat(deal, PreviousWinner(request), shuffle));
    }

    public ITableRound Round(DealRequest request, object drawn)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (deal, first) = (Drawn)drawn;
        var chips = request.Seats.Select((dealt, at) => (dealt.Seat, Chips: request.Chips[at])).ToDictionary(seat => seat.Seat, seat => seat.Chips);
        return LiengRound.Dealt(request, new RoundSetup(_variant.Rules, deal, chips, request.Stake, Rules.RakeBasisPoints, first), wire);
    }

    /// <summary>
    /// EXACT: two seats' strengths compare as their hands do at a showdown (<see cref="Hand.Compare"/>) — the kind, then
    /// the height within it, then the best card (suit first, then rank: 52 ranks of a card).
    /// </summary>
    public long Strength(object drawn, int seat)
    {
        var hand = ((Drawn)drawn).Deal.HandOf(seat);
        var best = hand.BestCard;
        return ((long)hand.Kind * KindWeight) + ((long)hand.Height * HeightWeight) + (best.SuitStrength * Ranks) + (best.Rank - LowestRank);
    }

    public bool Holds(object drawn, int seat, string named) => (named, ((Drawn)drawn).Deal.HandOf(seat).Kind) switch
    {
        (TripleHand, HandKind.Triple) => true,
        (StraightHand, HandKind.Straight) => true,
        _ => false,
    };

    /// <summary>
    /// 202 for a page that does not resume a round (docs/HOP-DONG-LIENG.md §4): the table, each seat's chips (<c>m</c>) and
    /// its main balance with them (<c>rM</c>), the buy-in's bounds. While a round is played this page only watches it, and
    /// no round is asked: each seat dealt in is drawn as it was dealt — its ante in, nobody in turn — and the 701s that
    /// follow bring each one up to date (the client's own fields: AloneLiengMessageManager.ts:113-127).
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var round = table.Phase == TablePhase.Waiting
            ? null
            : new LiengRoundOnTable(
                table.Stake,
                [.. table.Players.Where(player => player.Dealt).Select(player => new LiengSeatInRound(player.PlayerId, LiengSeatStatus.None, table.Stake, player.Chips - table.Stake, []))]);
        return LiengFrames.Snapshot(table, BuyIn.LeastBuyIn(table.Stake), BuyIn.MostBuyIn(table.Stake), round);
    }

    /// <summary>The seat that won the table's previous round: the frame hands a game no memory before it has dealt once.</summary>
    private static int? PreviousWinner(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Memory switch
        {
            null => null,
            LiengMemory memory => memory.PreviousWinnerSeat,
            _ => throw new ArgumentException($"A Liêng table remembers its previous winner, not {request.Memory.GetType().Name}.", nameof(request)),
        };
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }

    /// <summary>A deal not yet a round, and the seat that bets first in it.</summary>
    private sealed record Drawn(LiengRules.Deal Deal, int FirstSeat);
}

/// <summary>What a Liêng table remembers from one round to the next (<see cref="DealRequest.Memory"/>): the seat that won its main pot.</summary>
internal sealed record LiengMemory(int PreviousWinnerSeat);
