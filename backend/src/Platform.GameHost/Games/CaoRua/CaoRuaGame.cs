using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Games.CaoRua;
using Platform.GameHost.Tables;
using Platform.Protocol.CaoRua;
using Platform.Protocol.Tables;
using CaoRuaRules = Games.CaoRua;

namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// Cào Rùa as the card tables host it (contract: docs/cong/go88/HOP-DONG-CAO-RUA.md): what the game states of its tables, and the deal.
/// Everything of a round in progress is <see cref="CaoRuaRound"/>; every rule is <c>Games.CaoRua</c>'s. One instance serves every table:
/// it holds nothing.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns the clocks and
/// tells the frames; this class and its round only say WHAT is dealt, told and paid — the house's bonus for J♥ Q♥ K♥ too, which the
/// table's settlement takes from the house's capital (<see cref="TableRules.HouseBonusStakes"/>; contract §18).
/// <para>The table starts its rounds the BaseBettingGame way, as Mậu Binh's (<see cref="StartPolicy.ReadyThenCountdown"/>): it invites
/// (204), takes "ready" (5) from every seat, counts down with this game's 1503 and deals the ready seats, or at once on the owner's 698.</para>
/// <para>One version, 604, Hitclub's and Go88's alike (contract §15), on the generation-B wire alone: the client's 15 names it there
/// (<c>SocketDialects.SimmsJsonTables</c>), and Sunwin's wire names no Cào Rùa.</para>
/// </remarks>
internal sealed class CaoRuaGame : ITableGame, ISteerableDeal
{
    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of <c>Games.CaoRua</c>
    /// that decides who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>A set hand's name for Ba Tây: three cards of J, Q and K, the best rank there is (contract §4.2).</summary>
    public const string ThreeFacesHand = "three_faces";

    /// <summary>A set hand's name for J♥ Q♥ K♥: Ba Tây, and the house's bonus of three stakes (contract §4.4).</summary>
    public const string JqkHeartsHand = "jqk_hearts";

    // A strength: the seat that wins the round above every seat that does not; within each, the rank, then how many rounds of extra
    // draws the seat was still tied in (a dozen at the most: 25 cards are left of a deal of nine).
    private const long WinnerFloor = 1_000_000;
    private const long PerRank = 100;

    /// <summary>J♥ Q♥ K♥, the hand <see cref="DrawHolding"/> builds.</summary>
    private static readonly ImmutableArray<Card> JqkHearts = [.. RoundOutcome.JqkHeartsCodes.Select(code => new Card(code))];

    /// <summary>One size: nine seats (TaoBanViewController.ts:102-107; contract §1).</summary>
    private static readonly int[] TableSizes = [CaoRuaRules.Deal.MaximumPlayers];

    /// <summary>The eight stakes the page draws chips for (CCR:138-195; contract §14, Q3).</summary>
    private static readonly long[] Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000];

    public int GameId => CaoRuaWire.CanonicalGameId;

    /// <summary>
    /// The BaseBettingGame start with this game's 1503 for 7 s (contract §5); a row for every stake, peopled or not (contract §1); the
    /// house pays three stakes at the most into a round — J♥ Q♥ K♥'s bonus.
    /// </summary>
    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        CaoRuaRules.Deal.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(CaoRuaWire.Countdown, CaoRuaClock.Countdown),
        RulesVersion,
        Settlement.DefaultRakeBasisPoints,
        CaoRuaClock.ResultDisplay,
        TableListing.EveryStake,
        BuyIn: null,
        HouseBonusStakes: Settlement.JqkHeartsBonusStakes);

    /// <summary>1504, a seat turning its own cards over (CardGameCommonRequest.ts:83-102). 603-606 never travel (contract §10).</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(CaoRuaWire.Revealed);

    /// <summary>
    /// What a seat can lose in one round, however many are dealt in: its stake (<see cref="Settlement.MaximumLoss"/>; contract §12) — the
    /// bonus is the house's, never a seat's. For two to nine seats and a stake above 0: anything else THROWS rather than name a hold
    /// nothing was proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dealt, CaoRuaRules.Deal.MinimumPlayers);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dealt, CaoRuaRules.Deal.MaximumPlayers);
        return Settlement.MaximumLoss(stake);
    }

    /// <summary>Nothing to tell a round before its deal: no seat leads, every round is played the same way.</summary>
    public string ParametersOf(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return "{}";
    }

    /// <summary>Cào Rùa's table snapshot (<see cref="CaoRuaFrames.Snapshot"/>): <c>gS</c> 1, 4 or 5, <c>pi</c> and <c>pS</c> on every row.</summary>
    public JsonArray Snapshot(TableSnapshot table) => CaoRuaFrames.Snapshot(table);

    /// <summary>Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it 51 times).</summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    /// <summary>Ba Tây, and J♥ Q♥ K♥ (contract §16 R8).</summary>
    public ImmutableArray<string> NamedHands { get; } = [ThreeFacesHand, JqkHeartsHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return CaoRuaRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random));
    }

    public ITableRound Round(DealRequest request, object drawn) => CaoRuaRound.Dealt(request, (CaoRuaRules.Deal)drawn, Rules.RakeBasisPoints);

    /// <summary>
    /// The seat's true end of the deal (contract §16 R7): turning cards over decides nothing, so the deal says who wins — the extra
    /// draws too. A seat that wins (alone, or sharing the pot when the stock runs out) above every seat that does not; then the rank
    /// of its hand; then how many rounds of extra draws it stayed tied in.
    /// </summary>
    public long Strength(object drawn, int seat)
    {
        var outcome = RoundOutcome.Of((CaoRuaRules.Deal)drawn);
        var rounds = outcome.ExtraRounds.Count(round => round.Any(draw => draw.Seat == seat));
        return (outcome.Winners.Contains(seat) ? WinnerFloor : 0) + (outcome.ScoreOf(seat).Rank * PerRank) + rounds;
    }

    /// <summary>
    /// J♥ Q♥ K♥ BUILT for the seat (<see cref="CaoRuaRules.Deal.Around"/>; the lead's choice C, 2026-12-17): a given seat is dealt it
    /// once in 22,100 deals, and the frame's 20,000 drawn deals would miss it four times in ten. Every other card is drawn from the
    /// frame's source, as a deal's are. Null for Ba Tây, which a seat is dealt about once in a hundred deals: the frame finds it
    /// among the deals it draws.
    /// </summary>
    public object? DrawHolding(DealRequest request, IRandomSource random, int seat, string named)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return named == JqkHeartsHand
            ? CaoRuaRules.Deal.Around([.. request.Seats.Select(dealt => dealt.Seat)], new SeatHand(seat, JqkHearts), new Shuffle(random))
            : null;
    }

    public bool Holds(object drawn, int seat, string named)
    {
        var hand = ((CaoRuaRules.Deal)drawn).HandOf(seat);
        return named switch
        {
            ThreeFacesHand => HandScore.Of(hand).IsThreeFaces,
            JqkHeartsHand => hand.All(card => RoundOutcome.JqkHeartsCodes.Contains(card.Code)),
            _ => false,
        };
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : IShuffleSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}
