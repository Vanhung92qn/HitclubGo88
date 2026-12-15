using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.XiTo;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.XiTo;
using XiToRules = Games.XiTo;

namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// Xì Tố as the card tables host it (docs/THIET-KE-XI-TO.md §4; contract: docs/HOP-DONG-XI-TO.md): what the game states of
/// its tables, the deal, and the table's snapshot. Everything of a round in progress is <see cref="XiToRound"/>; every
/// rule is <c>Games.XiTo</c>'s. One instance serves every table of its version: it holds nothing but the version.
/// </summary>
/// <remarks>
/// A game of the TABLE STACK (docs/THIET-KE-VI-BAN.md), as Liêng: a seat buys its chips (699, the frame's), keeps them
/// across rounds and is dealt in with what it has. It knows no socket, no ledger and no database: the frame moves the
/// money, owns the clocks, the readiness and the countdown (204 / 5 / 800 / 698) and tells the frames; this class and its
/// round only say WHAT is dealt, told, asked and paid.
/// <para>A version per canonical game id (<see cref="XiToVariants"/>): Sunwin's under 7, a raise capped at twenty stakes and betting from
/// the second card; Hitclub's and Go88's under 2007, no cap and betting from the third card. Its rounds, their settlement and its rake
/// are all of the one version the id names; the table itself — sizes, stakes, buy-in, clocks, the commands it takes — is the same for
/// both.</para>
/// <para>Its frames are drawn for the host's wire (<see cref="TableWireKind"/>): Sunwin's as they always were, the generation-B wire's as
/// its page reads them (docs/cong/go88/HOP-DONG-XI-TO.md). The wire names no version: a host's table of gids decides which version its
/// pages play.</para>
/// </remarks>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
/// <param name="wire">The wire its tables are told on: the host's, one for all its tables.</param>
internal sealed class XiToGame(int gameId, TableWireKind wire) : ITableGame, ISteerableDeal
{
    /// <summary>The named hands of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): "Thùng phá sảnh", "Tứ quý".</summary>
    public const string StraightFlushHand = "straight_flush";

    public const string FourOfAKindHand = "four_of_a_kind";

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.XiTo</c> that decides who may bet what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>X1: tables of five seats only (AloneCreateTableView.ts:97); a round is dealt to two or more.</summary>
    private static readonly int[] TableSizes = [5];

    /// <summary>X14: the fifteen stakes of the card tables, as Liêng serves them.</summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    /// <summary>X14: a sitting buys ten stakes at least (<c>mMBI</c>) and holds a hundred at the most (<c>MMBI</c>).</summary>
    internal static BuyInRules BuyIn { get; } = new(LeastStakes: 10, MostStakes: 100);

    // The version's rules. A round carries them (RoundSetup.Rules) and is settled by them.
    private readonly XiToVariant _variant = XiToVariants.Of(gameId);

    public int GameId => _variant.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        XiToRules.Deal.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(XiToWire.BettingCountdown, XiToClock.Countdown),
        RulesVersion,
        XiToVariants.Of(gameId).RakeBasisPoints,
        XiToClock.ResultDisplay,
        TableListing.EveryTable,
        BuyIn);

    /// <summary>805 chooses the card to turn up, 808 raises, 809 calls, 810 folds, 811 checks (AloneXitoMessageCode.ts:16-26). 699 is the frame's.</summary>
    public IReadOnlySet<long> RoomCommands { get; } =
        FrozenSet.Create(XiToWire.Reveal, XiToWire.Raise, XiToWire.Call, XiToWire.Fold, XiToWire.Check);

    public ImmutableArray<string> NamedHands { get; } = [StraightFlushHand, FourOfAKindHand];

    /// <summary>A game of the table stack holds nothing per round: the frame never asks it (<see cref="TableRules.BuyIn"/>).</summary>
    public long HoldFor(long stake, int dealt) =>
        throw new NotSupportedException("Xì Tố plays from the table stack: a seat brings its chips, nothing is held per round.");

    /// <summary>Nothing: who bets first is the cards' to say, and a table remembers nothing from one round to the next.</summary>
    public string ParametersOf(DealRequest request) => "{}";

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it five times a seat dealt
    /// in), each seat with the chips it brings (<see cref="DealRequest.Chips"/>: what its stack held at the deal, under its lock).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        if (request.Chips.Length != request.Seats.Length)
        {
            throw new ArgumentException("A seat of the table stack is dealt in with the chips it brings: one amount a seat.", nameof(request));
        }

        return XiToRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random));
    }

    public ITableRound Round(DealRequest request, object drawn)
    {
        ArgumentNullException.ThrowIfNull(request);
        var deal = (XiToRules.Deal)drawn;
        var chips = request.Seats.Select((dealt, at) => (dealt.Seat, Chips: request.Chips[at])).ToDictionary(seat => seat.Seat, seat => seat.Chips);
        return XiToRound.Dealt(request, new RoundSetup(_variant.Rules, deal, chips, request.Stake, Rules.RakeBasisPoints), wire);
    }

    /// <summary>EXACT: two seats' strengths compare as their five cards do at a showdown (<see cref="Hand.Key"/>).</summary>
    public long Strength(object drawn, int seat) => new Hand(((XiToRules.Deal)drawn).CardsOf(seat)).Key;

    public bool Holds(object drawn, int seat, string named) => (named, new Hand(((XiToRules.Deal)drawn).CardsOf(seat)).Kind) switch
    {
        (StraightFlushHand, HandKind.StraightFlush) => true,
        (FourOfAKindHand, HandKind.FourOfAKind) => true,
        _ => false,
    };

    /// <summary>
    /// 202 for a page that does not resume a round (docs/HOP-DONG-XI-TO.md §3): the table, each seat's chips (<c>m</c>) and
    /// its main balance with them (<c>rM</c>), the buy-in's bounds. While a round is played this page only watches it, and
    /// no round is asked (the seam hands the game none): each seat dealt in is drawn as it was dealt — its ante in, nobody
    /// in turn, no card face up — and the 803s that follow bring each one up to date.
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var round = table.Phase == TablePhase.Waiting
            ? null
            : new XiToRoundOnTable(
                table.Stake,
                [.. table.Players.Where(player => player.Dealt).Select(player => new XiToSeatInRound(player.PlayerId, XiToSeatStatus.None, table.Stake, player.Chips - table.Stake, []))],
                []);
        return XiToFrames.Snapshot(table, BuyIn.LeastBuyIn(table.Stake), BuyIn.MostBuyIn(table.Stake), round);
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}
