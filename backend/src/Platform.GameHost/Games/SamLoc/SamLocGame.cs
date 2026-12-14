using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.SamLoc;
using Platform.GameHost.Tables;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using SamLocRules = Games.SamLoc;

namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// Sâm Lốc as the card tables host it (docs/THIET-KE-SAM-LOC.md §6; contract: docs/HOP-DONG-SAM-LOC.md): what the game
/// states of its tables, the deal, and its table snapshot (the plain 202 with <c>tfbs</c>). Everything of a round in
/// progress is <see cref="SamLocRound"/>; every rule is <c>Games.SamLoc</c>'s. One instance serves every table of its version:
/// it holds nothing but the version.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns
/// the clocks and tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// <para>A version per canonical game id (<see cref="SamLocVariants"/>): Sunwin's under 2, Hitclub's and Go88's under 2002. Its hold,
/// its rounds, their settlement and its rake are all of the one version the id names.</para>
/// </remarks>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
/// <param name="wire">The wire its tables are told on (<see cref="TableWireKind"/>): the host's, one for all its tables.</param>
internal sealed class SamLocGame(int gameId, TableWireKind wire = TableWireKind.Sunwin) : ITableGame, ISteerableDeal
{
    /// <summary>The named hand of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): the seat WINS at the deal ("tới trắng").</summary>
    public const string InstantWinHand = "instant_win";

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.SamLoc</c> that decides who may play what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>The seat counts of a table (the client's <c>Mu</c>, TableListView.ts:285-290): two and five; a table of five plays from two.</summary>
    private static readonly int[] TableSizes = [2, 5];

    /// <summary>
    /// The fifteen stakes the client's table list draws a tile for (TableListView.ts:411), as at Tiến Lên's tables. A
    /// sixteenth would leave that list blank.
    /// </summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    private readonly SamLocVariant _variant = SamLocVariants.Of(gameId);

    public int GameId => _variant.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        SamLocRules.Deal.MinimumPlayers,
        new StartPolicy.OwnerStarts(),
        RulesVersion,
        SamLocVariants.Of(gameId).RakeBasisPoints,
        SamLocClock.ResultDisplay,
        TableListing.PoolsWithPlayers);

    /// <summary>
    /// 704 answers "Báo Sâm?", 705 plays cards, 706 passes (GamePlayManager.ts:362-386). The frame makes each an ordered
    /// move of the player's budget.
    /// </summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(SamLocWire.Declare, SamLocWire.Play, SamLocWire.Pass);

    /// <summary>
    /// The most a seat can owe — its end-of-round bill and its chop debts together — under the version's own prices
    /// (<c>SamLocPrices.MaximumBillInCards</c>, proven on every hand there is: MaximumLossTests): 45, 60, 75 or 90 stakes for two
    /// to five seats dealt in at Sunwin's, 55, 70, 85 or 100 at Hitclub's and Go88's. For any other number of seats, or a stake no
    /// amount on the wire could carry, it THROWS (<see cref="ArgumentOutOfRangeException"/>) rather than name a hold nothing was
    /// proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt) => _variant.Rules.MaximumLoss(stake, dealt);

    /// <summary>The seat whose previous winner leads when nobody declares, as the text the round is stored with.</summary>
    public string ParametersOf(DealRequest request) =>
        PreviousWinner(request) is { } seat ? $$"""{"previousWinner":{{seat}}}""" : """{"previousWinner":null}""";

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it 52 times: 51 for the
    /// cards, one for a seat to lead — used when the previous winner is not dealt in; an answer outside its bound deals
    /// nothing).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public ImmutableArray<string> NamedHands { get; } = [InstantWinHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return SamLocRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random), PreviousWinner(request));
    }

    public ITableRound Round(DealRequest request, object drawn) => SamLocRound.Dealt(request, (SamLocRules.Deal)drawn, _variant.Rules, Rules.RakeBasisPoints, wire);

    public long Strength(object drawn, int seat) => SamLocStrength.Of(((SamLocRules.Deal)drawn).Hands.Single(hand => hand.Seat == seat).Hand);

    /// <summary>The instant win of a set hand is the seat that WINS at the deal (the first in the order of play among several).</summary>
    public bool Holds(object drawn, int seat, string named) =>
        named == InstantWinHand && InstantWins.Winner((SamLocRules.Deal)drawn) is { } winner && winner.Seat == seat;

    /// <summary>
    /// 202 between rounds, and to a viewer during one: the frame's plain snapshot with <c>tfbs</c> — the client times every
    /// asking of the table by it, and draws a bar of <c>NaN</c> without it (docs/HOP-DONG-SAM-LOC.md §3.1).
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table) => SamLocFrames.Snapshot(table);

    /// <summary>
    /// What the table remembers of a round for its next deal (owner, answer S10): the seat that won it and the player in
    /// it. Nobody after a round that went out on a two — that seat pays everybody, it did not win —; the next deal then
    /// draws a seat to lead.
    /// </summary>
    internal static object Remember(RoundOutcome outcome, ImmutableArray<DealtSeat> seats)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.WinnerSeat is not { } seat)
        {
            return new Winner(null);
        }

        foreach (var dealt in seats)
        {
            if (dealt.Seat == seat)
            {
                return new Winner(dealt);
            }
        }

        throw new InvalidOperationException($"The round's winner, seat {seat}, was not dealt in.");
    }

    /// <summary>
    /// The seat that leads when nobody declares, if it is the previous round's winner: the same player in the same seat,
    /// dealt in again. A table's first round, a winner that left or changed seats: null, and the deal draws one.
    /// </summary>
    private static int? PreviousWinner(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Memory is Winner { Seat: { } won } && request.Seats.Contains(won) ? won.Seat : null;
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }

    /// <summary>Who won the table's previous round: a seat and its player, or nobody.</summary>
    private sealed record Winner(DealtSeat? Seat);
}
