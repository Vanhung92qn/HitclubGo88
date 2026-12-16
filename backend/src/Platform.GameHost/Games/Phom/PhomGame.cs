using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Phom;
using Platform.GameHost.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using PhomRules = Games.Phom;

namespace Platform.GameHost.Games.Phom;

/// <summary>
/// Phỏm as the card tables host it (contract: docs/HOP-DONG-PHOM.md): what the game states of its tables, and the deal.
/// Everything of a round in progress is <see cref="PhomRound"/>; every rule is <c>Games.Phom</c>'s. One instance serves
/// every table of its version: it holds nothing but the version.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns
/// the clocks and tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// <para>A version per canonical game id (<see cref="PhomVariants"/>): Sunwin's under 8, Hitclub's and Go88's under 2008. Its
/// hold, its rounds, their settlement and its rake are all of the one version the id names; the table itself — size, stakes,
/// clocks, the commands it takes — is the same for both.</para>
/// <para>Its frames are drawn for the host's wire (<see cref="TableWireKind"/>): Sunwin's as they always were, the generation-B wire's as
/// its page reads them (docs/cong/go88/HOP-DONG-PHOM.md). The wire names no version: a host's table of gids decides which version its
/// pages play.</para>
/// </remarks>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
/// <param name="wire">The wire its tables are told on: the host's, one for all its tables.</param>
internal sealed class PhomGame(int gameId, TableWireKind wire) : ITableGame, ISteerableDeal
{
    // A strength: what ten cards of the most points (130) left over still keep above zero, ten a point, a meld worth a
    // few points, a "cạ" worth less.
    private const long DeadwoodFloor = 2_000;
    private const int PerPointLeft = 10;
    private const int PerMeld = 40;
    private const int PartialMeld = 15;

    /// <summary>
    /// The rules a round is played and, later, played again under: stored with every round. It moves when a rule of
    /// <c>Games.Phom</c> that decides who may play what, who wins or what is paid changes.
    /// </summary>
    public const int RulesVersion = 1;

    /// <summary>The client's Phỏm table has four seats (CreateTablePopup.ts:177); it plays from two.</summary>
    private static readonly int[] TableSizes = [PhomRules.Deal.MaximumPlayers];

    /// <summary>
    /// The stakes served: Tiến Lên's fifteen (the owner's answer 8 of P6). The client draws a tile for every stake a row of
    /// 300 names and none other (TableListView.ts:390-412): the frame sends a row for each (<see cref="TableListing.EveryStake"/>).
    /// </summary>
    private static readonly long[] Stakes =
        [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000];

    // The version's rules. A round carries them (RoundOutcome.Rules) and is settled by them.
    private readonly PhomVariant _variant = PhomVariants.Of(gameId);

    public int GameId => _variant.GameId;

    /// <summary>
    /// The owner starts (the client's START sends cmd 5: <c>_autoReady</c> is false for Phỏm, AlonePokerFullScreenGameView.ts
    /// :272, 1943-1956) — never 204, which would make the owner's page start by itself (AlonePhomMessageManager.ts:192-197).
    /// </summary>
    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        PhomRules.Deal.MinimumPlayers,
        new StartPolicy.OwnerStarts(),
        RulesVersion,
        PhomVariants.Of(gameId).RakeBasisPoints,
        PhomClock.ResultDisplay,
        TableListing.EveryStake);

    /// <summary>852 draw, 853 eat, 854 lay, 856 send, 857 discard, 858 declare (AlonePhomFullScreenGameView.ts:2422-2552).</summary>
    public IReadOnlySet<long> RoomCommands { get; } =
        FrozenSet.Create(PhomWire.Draw, PhomWire.Eat, PhomWire.Lay, PhomWire.Send, PhomWire.Discard, PhomWire.Declare);

    /// <summary>
    /// The version's hold for every other seat dealt in (<see cref="PhomRuleSet.MaximumLoss"/>), reached exactly at two seats
    /// (Games.Phom.Tests.MaximumLossTests): eleven stakes at Sunwin's — three of the seat's cards eaten by each other seat
    /// (1 + 1 + 4), then the seat covers the table for a win (5 each) —, seventeen at Hitclub's and Go88's — eats of 1 + 2 + 4,
    /// then a full win (10). For two to four seats and a stake no amount on the wire is too small for: anything else THROWS
    /// rather than name a hold nothing was proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt) => _variant.Rules.MaximumLoss(stake, dealt);

    /// <summary>Who won the table's last round, when that player is dealt in again: the seat that plays first. Pure.</summary>
    public string ParametersOf(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return FirstSeat(request) is { } seat
            ? string.Create(CultureInfo.InvariantCulture, $$"""{"firstSeat":{{seat}}}""")
            : """{"firstSeat":null}""";
    }

    /// <summary>
    /// Shuffles and deals, every choice drawn from the frame's source (<c>Deal.Shuffle</c> asks it 51 times for the
    /// cards, and once more for the seat that plays first unless the last winner is dealt in).
    /// </summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    /// <summary>Phỏm names no hand a set hand could ask for: its rounds are won in the play (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5).</summary>
    public ImmutableArray<string> NamedHands { get; } = [];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return PhomRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], FirstSeat(request), new Shuffle(random));
    }

    public ITableRound Round(DealRequest request, object drawn) => PhomRound.Dealt(request, (PhomRules.Deal)drawn, Rules.RakeBasisPoints, _variant.Rules, wire);

    /// <summary>
    /// The fewer points left over once the dealt cards are laid as well as they can be, the stronger (the rules' own
    /// search, <see cref="Melds.Best"/>); a meld made already, and a "cạ" that a card would make one of, count too. A
    /// heuristic that only orders hands for the levers.
    /// </summary>
    public long Strength(object drawn, int seat)
    {
        var hand = ((PhomRules.Deal)drawn).Hands.Single(dealt => dealt.Seat == seat).Hand;
        var best = Melds.Best(hand, CardSet.Empty) ?? throw new InvalidOperationException("A hand with nothing eaten always has an arrangement.");
        return DeadwoodFloor - (PerPointLeft * best.Deadwood.Points) + (PerMeld * best.Melds.Length) + (Melds.HasPartialMeld(best.Deadwood) ? PartialMeld : 0);
    }

    public bool Holds(object drawn, int seat, string named) => false;

    /// <summary>
    /// Phỏm's table snapshot is the plain one: a resuming seat's own frame adds the round (<c>pi</c>, cards, melds). On the
    /// generation-B wire no row of it is drawn as dealt (<c>pi:false</c>, <see cref="PhomFrames.Snapshot"/>).
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table) => PhomFrames.Snapshot(table);

    // The seat of the last round's winner, when the same player is dealt in now (owner decision 2026-10-26).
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
/// What a Phỏm table remembers from one round to the next (<see cref="DealRequest.Memory"/>): the PLAYER who won — the
/// seat that player sat in may hold somebody else by the next deal.
/// </summary>
internal sealed record LastWinner(long PlayerId);
