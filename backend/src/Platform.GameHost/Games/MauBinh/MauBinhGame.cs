using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using MauBinhRules = Games.MauBinh;
using MauBinhVariant = Games.MauBinh.MauBinhVariant;
using MauBinhVariants = Games.MauBinh.MauBinhVariants;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// Mậu Binh as the card tables host it (docs/THIET-KE-MAU-BINH.md §5; contract: docs/HOP-DONG-MAU-BINH.md): what the game
/// states of its tables, and the deal. Everything of a round in progress is <see cref="MauBinhRound"/>; every rule is
/// <c>Games.MauBinh</c>'s. One instance serves every table of its version: it holds nothing but the version.
/// </summary>
/// <remarks>
/// The table frame starts its rounds the BaseBettingGame way (<see cref="StartPolicy.ReadyThenCountdown"/>, the p6-framework
/// package): it invites (204), takes "ready" (5) from every seat, counts down with this game's 607 and deals the ready
/// seats, or at once on the owner's 698 — a command of the frame, not of this game.
/// <para>A version per canonical game id (<see cref="MauBinhVariants"/>): Sunwin's under 4, Hitclub's and Go88's under 2004. Its
/// hold, its rounds, their settlement and its rake are all of the one version the id names; the table itself — sizes, stakes,
/// clocks, the commands it takes — is the same for both.</para>
/// <para>Its frames are drawn for the host's wire (<see cref="TableWireKind"/>): Sunwin's as they always were; on the generation-B wire
/// the table's own frames draw that wire's rows (<see cref="TableSnapshot.Wire"/>), and a round tells a refused declaration as that
/// page reads it (<see cref="MauBinhRound"/>; docs/cong/go88/HOP-DONG-MAU-BINH.md §7.2). The wire names no version: a host's table of
/// gids decides which version its pages play.</para>
/// </remarks>
/// <param name="gameId">The version's canonical game id; one no version has throws.</param>
/// <param name="wire">The wire its tables are told on: the host's, one for all its tables.</param>
internal sealed class MauBinhGame(int gameId, TableWireKind wire) : ITableGame, ISteerableDeal
{
    /// <summary>The named hand of a set hand (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §5): a Mậu Binh the seat can declare.</summary>
    public const string NaturalHand = "natural";

    /// <summary>The rules a round is played and, later, settled again under: stored with every round.</summary>
    public const int RulesVersion = 1;

    /// <summary>One size: the client only makes four-seat tables (CreateTablePopup.ts:177) and its 313 sends Mu 0.</summary>
    private static readonly int[] TableSizes = [4];

    /// <summary>The twelve stakes of the client's "Tạo bàn" (CreateTablePopup.ts:88): the owner's L8.</summary>
    private static readonly long[] Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];

    private readonly MauBinhVariant _variant = MauBinhVariants.Of(gameId);

    public int GameId => _variant.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        MauBinhRules.Settlement.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(MauBinhWire.Countdown, MauBinhClock.Countdown),
        RulesVersion,
        MauBinhVariants.Of(gameId).RakeBasisPoints,
        MauBinhClock.ResultDisplay,
        TableListing.EveryStake);

    /// <summary>603 done, 604 arranging again, 605 Báo Binh, 606 a card moved (AloneBinhMessageCode.ts:16-22).</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(MauBinhWire.Arranged, MauBinhWire.Rearrange, MauBinhWire.Declare, MauBinhWire.Update);

    /// <summary>
    /// (Seats dealt − 1) × the most a seat can lose to one other under the version's rules (<c>Settlement.MaximumLoss</c>,
    /// reached exactly in its tests): 100 stakes at Sunwin's — a dragon of one suit, more than rows ever take (26) and more
    /// than a foul (6) —, 144 at Hitclub's and Go88's — the richest rows (36) with "Sập Hầm" as much again and "Sập Làng" twice,
    /// more than any natural. Throws for any other number of seats, or a stake no amount on the wire could carry.
    /// </summary>
    public long HoldFor(long stake, int dealt) => MauBinhRules.Settlement.MaximumLoss(_variant.Rules, stake, dealt);

    /// <summary>Nothing to tell a round before its deal: every round is played the same way.</summary>
    public string ParametersOf(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return "{}";
    }

    /// <summary>
    /// The table's 202 between rounds, to a viewer during one, and to anybody during a result (HOP-DONG-MAU-BINH §2):
    /// <c>gS</c> 1 waiting, 4 while a round is on, 5 with the result to replay (<c>fi</c>) — the client reads 4 and 5 as
    /// "a round is on" and Tiến Lên's 3 as "waiting" (BM:66) —, <c>pi</c>/<c>pS</c> on every row. No card but the
    /// result's: a seat of a round in progress comes back through <see cref="MauBinhRound.ViewOf"/>.
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table) => MauBinhFrames.TableSnapshot(table);

    /// <summary>Shuffles and deals, every choice drawn from the frame's source (51 draws; an answer outside its bound deals nothing).</summary>
    public ITableRound Deal(DealRequest request, IRandomSource random) => Round(request, Draw(request, random));

    public ImmutableArray<string> NamedHands { get; } = [NaturalHand];

    public object Draw(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        return MauBinhRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random));
    }

    public ITableRound Round(DealRequest request, object drawn) =>
        MauBinhRound.Dealt(request, (MauBinhRules.Deal)drawn, _variant.Rules, Rules.RakeBasisPoints, wire);

    public long Strength(object drawn, int seat) => MauBinhStrength.Of(CardsOf(drawn, seat));

    /// <summary>A Mậu Binh the seat can declare ("tới trắng" — the player still declares it: one nobody declares plays as rows, owner's L5).</summary>
    public bool Holds(object drawn, int seat, string named) => named == NaturalHand && MauBinhStrength.NaturalOf(CardsOf(drawn, seat)) is not null;

    private static ImmutableArray<MauBinhRules.Card> CardsOf(object drawn, int seat) => ((MauBinhRules.Deal)drawn).Hands.Single(hand => hand.Seat == seat).Cards;

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : MauBinhRules.IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}
