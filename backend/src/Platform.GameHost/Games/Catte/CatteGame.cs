using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Catte;
using Platform.GameHost.Tables;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;
using CatteRules = Games.Catte;

namespace Platform.GameHost.Games.Catte;

/// <summary>
/// Catte as the card tables host it (contract: docs/cong/go88/HOP-DONG-CATTE.md): what the game states of its tables, and the deal.
/// Everything of a round in progress is <see cref="CatteRound"/>; every rule is <c>Games.Catte</c>'s. One instance serves every
/// table: it holds nothing.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns the clocks and
/// tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// <para>One version, 5003, Hitclub's and Go88's alike (contract §15), on the generation-B wire alone: the client's 18 names it there
/// (<c>SocketDialects.SimmsJsonTables</c>), and Sunwin's wire names no Catte.</para>
/// </remarks>
internal sealed class CatteGame : ITableGame, ISteerableDeal
{
    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.Catte</c> that decides who may play what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>A set hand's name for each instant win the deal can make (contract §4.2), the strongest first.</summary>
    public const string FourOfAKindHand = "four_of_a_kind";

    public const string SameSuitHand = "same_suit";

    public const string AllBelowSixHand = "all_below_six";

    // A strength: an instant win above any hand that plays (it wins at the deal), the stronger kind higher.
    private const long InstantWinFloor = 1_000_000;
    private const long PerInstantWinKind = 1_000;

    /// <summary>A table of two ("SOLO") or six (TaoBanViewController.ts:67-72; RoomController.ts:103-106); it plays from two.</summary>
    private static readonly int[] TableSizes = [CatteRules.Deal.MinimumPlayers, CatteRules.Deal.MaximumPlayers];

    /// <summary>The stakes served: Tiến Lên's fifteen (contract §2; THIET-KE-BAN-CHOI.md Q1).</summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    public int GameId => CatteWire.CanonicalGameId;

    /// <summary>
    /// The owner starts (the client's START sends cmd 5, CC:952-954); the table list is the "chống quay" one, a tile for each of the
    /// client's own stakes with the players of the rows added (RoomController.ts:103-106, contract §2) — as Tiến Lên's.
    /// </summary>
    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        CatteRules.Deal.MinimumPlayers,
        new StartPolicy.OwnerStarts(),
        RulesVersion,
        Settlement.DefaultRakeBasisPoints,
        CatteClock.ResultDisplay,
        TableListing.PoolsWithPlayers);

    /// <summary>1803 a card face up, 1804 a card face down ("thiệp") — both <c>{cs:[code]}</c> (CatteRequest.ts:28-41).</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(CatteWire.PlayUp, CatteWire.PlayDown);

    /// <summary>
    /// What a seat can lose in one round, however many are dealt in: it pays the winner alone, twelve stakes at the most — shut out with
    /// two aces in hand (8 + 2 × 2), or an instant win's 12 (<see cref="Settlement.MaximumLoss"/>; Games.Catte.Tests reach it). For two
    /// to six seats and a stake above 0: anything else THROWS rather than name a hold nothing was proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dealt, CatteRules.Deal.MinimumPlayers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dealt, CatteRules.Deal.MaximumPlayers);
        return Settlement.MaximumLoss(stake);
    }

    /// <summary>Who won the table's last round, when that player is dealt in again: the seat that leads round 1 (contract §4.1). Pure.</summary>
    public string ParametersOf(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return FirstSeat(request) is { } seat
            ? string.Create(CultureInfo.InvariantCulture, $$"""{"firstSeat":{{seat}}}""")
            : """{"firstSeat":null}""";
    }

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it 51 times for the cards, and once
    /// more for the seat that leads unless the last winner is dealt in).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    /// <summary>The three instant wins (contract §4.2): a set hand may ask for one; the seat wins at the deal unless a stronger one is dealt too.</summary>
    public ImmutableArray<string> NamedHands { get; } = [FourOfAKindHand, SameSuitHand, AllBelowSixHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return CatteRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], FirstSeat(request), new Shuffle(random));
    }

    public ITableRound Round(DealRequest request, object drawn) => CatteRound.Dealt(request, (CatteRules.Deal)drawn, Rules.RakeBasisPoints);

    /// <summary>
    /// An instant win above everything, the stronger kind higher; any other hand by its high cards — the square of each card's rank
    /// above one: an ace 169, a king 144, a two 1, so the cards that win tricks weigh far more than the rest. A heuristic that only
    /// orders hands for the levers: tricks are won in the play.
    /// </summary>
    public long Strength(object drawn, int seat)
    {
        var hand = ((CatteRules.Deal)drawn).HandOf(seat);
        if (InstantWins.KindOf(hand) is { } kind)
        {
            return InstantWinFloor + (PerInstantWinKind * (int)kind);
        }

        var strength = 0L;
        foreach (var card in hand)
        {
            var above = card.Rank - 1;
            strength += above * above;
        }

        return strength;
    }

    public bool Holds(object drawn, int seat, string named) =>
        InstantWins.KindOf(((CatteRules.Deal)drawn).HandOf(seat)) is { } kind && named == NameOf(kind);

    /// <summary>Catte's table snapshot: the table's, and <c>tfegTb</c> (<see cref="CatteFrames.Snapshot"/>).</summary>
    public JsonArray Snapshot(TableSnapshot table) => CatteFrames.Snapshot(table);

    private static string NameOf(InstantWinKind kind) => kind switch
    {
        InstantWinKind.FourOfAKind => FourOfAKindHand,
        InstantWinKind.SameSuit => SameSuitHand,
        InstantWinKind.AllBelowSix => AllBelowSixHand,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "No such instant win."),
    };

    // The seat of the last round's winner, when the same player is dealt in now (contract §4.1, as Phỏm's).
    private static int? FirstSeat(DealRequest request)
    {
        if (request.Memory is LastWinner winner)
        {
            foreach (var dealt in request.Seats)
            {
                if (dealt.PlayerId == winner.PlayerId)
                {
                    return dealt.Seat;
                }
            }
        }

        return null;
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}

/// <summary>
/// What a Catte table remembers from one round to the next (<see cref="DealRequest.Memory"/>): the PLAYER who won — the seat that
/// player sat in may hold somebody else by the next deal.
/// </summary>
internal sealed record LastWinner(long PlayerId);
