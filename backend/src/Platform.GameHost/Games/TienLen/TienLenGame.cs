using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.LightBombs;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using TienLenRules = Games.TienLen;

namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// Tiến Lên Miền Nam as the card tables host it (docs/THIET-KE-P6.md §5.1, §5.10; contract: docs/HOP-DONG-TIEN-LEN.md):
/// what the game states of its tables, and the deal. Everything of a round in progress is <see cref="TienLenRound"/>;
/// every rule is <c>Games.TienLen</c>'s. One instance serves every table: it holds nothing.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns
/// the clocks and tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// </remarks>
internal sealed class TienLenGame : ITableGame, ISteerableDeal
{
    /// <summary>The named hand of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): the seat WINS at the deal ("ăn trắng").</summary>
    public const string InstantWinHand = "instant_win";

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.TienLen</c> that decides who may play what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>The seat counts of a table (the client's <c>Mu</c>): "solo" and four seats; a table of four plays from two.</summary>
    private static readonly int[] TableSizes = [2, 4];

    /// <summary>
    /// The fifteen stakes the client's table list draws a tile for (TableListView.ts:411) — all of them served (the
    /// owner's answer 8). A sixteenth would leave that list blank.
    /// </summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    /// <summary>
    /// What a table remembers from one round to the next (<see cref="DealRequest.Memory"/>): that a round was dealt here,
    /// and nothing else — so the next round is not the table's opening round, which has its own instant wins (rule G11).
    /// NOT who won: "Lượt đi trước sẽ là ngẫu nhiên kể cả khi bạn vừa thắng ván bài trước đó" — the seat that plays
    /// first is drawn anew at every deal (<c>Deal.Shuffle</c>).
    /// </summary>
    internal static object DealtHere { get; } = new DealtHereMark();

    public int GameId => TienLenWire.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        TienLenRules.Deal.MinimumPlayers,
        new StartPolicy.OwnerStarts(),
        RulesVersion,
        LightBombsRules.DefaultRakeBasisPoints,
        TienLenClock.ResultDisplay,
        TableListing.PoolsWithPlayers);

    /// <summary>253 plays cards, 254 passes (GamePlayManager.ts:345-360). The frame makes each an ordered move of the player's budget.</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(TienLenWire.Play, TienLenWire.Pass);

    /// <summary>
    /// One hundred stakes, whoever is dealt in: the most a seat can owe — its end-of-round bill and its chop debts
    /// together (<c>LightBombsRules.MaximumBillInCards</c>, proven on every hand there is). For two to four seats and a
    /// stake of the game: for any other number of seats, or a stake no amount on the wire could carry, it THROWS
    /// (<see cref="ArgumentOutOfRangeException"/>) rather than name a hold nothing was proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt) => LightBombsRules.Prices.MaximumLoss(stake, dealt);

    public string ParametersOf(DealRequest request) => IsOpening(request) ? """{"opening":true}""" : """{"opening":false}""";

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it 52 times: 51 for the
    /// cards, one for the seat that plays first; an answer outside its bound deals nothing).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public ImmutableArray<string> NamedHands { get; } = [InstantWinHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        var deal = TienLenRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random));
        return new Drawn(deal, IsOpening(request) ? LightBombsRules.OpeningRound.InstantWins : LightBombsRules.OtherRounds.InstantWins);
    }

    public ITableRound Round(DealRequest request, object drawn)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TienLenRound.Dealt(request, ((Drawn)drawn).Deal, IsOpening(request), Rules.RakeBasisPoints);
    }

    public long Strength(object drawn, int seat)
    {
        var (deal, inForce) = (Drawn)drawn;
        return TienLenStrength.Of(deal.Hands.Single(hand => hand.Seat == seat).Hand, inForce);
    }

    public bool Holds(object drawn, int seat, string named)
    {
        var (deal, inForce) = (Drawn)drawn;
        return named == InstantWinHand && InstantWins.Winner(deal, inForce) is { } winner && winner.Seat == seat;
    }

    /// <summary>Tiến Lên's table snapshot is the plain one: no field of its own beyond what a resuming seat's frame adds.</summary>
    public JsonArray Snapshot(TableSnapshot table) => TableFrames.Snapshot(table);

    /// <summary>The table's first round: the frame hands a game no memory before it has dealt once.</summary>
    private static bool IsOpening(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Memory is null;
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }

    private sealed class DealtHereMark
    {
        public override string ToString() => "a round was dealt here";
    }

    /// <summary>A deal not yet a round, and the instant wins in force for it.</summary>
    private sealed record Drawn(TienLenRules.Deal Deal, ImmutableArray<InstantWinKind> InForce);
}
