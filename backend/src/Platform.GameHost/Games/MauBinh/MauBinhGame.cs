using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Platform.GameHost.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using MauBinhRules = Games.MauBinh;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// Mậu Binh as the card tables host it (docs/THIET-KE-MAU-BINH.md §5; contract: docs/HOP-DONG-MAU-BINH.md): what the game
/// states of its tables, and the deal. Everything of a round in progress is <see cref="MauBinhRound"/>; every rule is
/// <c>Games.MauBinh</c>'s. One instance serves every table: it holds nothing.
/// </summary>
/// <remarks>
/// The table frame starts its rounds the BaseBettingGame way (<see cref="StartPolicy.ReadyThenCountdown"/>, the p6-framework
/// package): it invites (204), takes "ready" (5) from every seat, counts down with this game's 607 and deals the ready
/// seats, or at once on the owner's 698 — a command of the frame, not of this game.
/// </remarks>
internal sealed class MauBinhGame : ITableGame
{
    /// <summary>The rules a round is played and, later, settled again under: stored with every round.</summary>
    public const int RulesVersion = 1;

    /// <summary>One size: the client only makes four-seat tables (CreateTablePopup.ts:177) and its 313 sends Mu 0.</summary>
    private static readonly int[] TableSizes = [4];

    /// <summary>The twelve stakes of the client's "Tạo bàn" (CreateTablePopup.ts:88): the owner's L8.</summary>
    private static readonly long[] Stakes = [100, 500, 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];

    public int GameId => MauBinhWire.GameId;

    public TableRules Rules { get; } = new(
        [.. TableSizes],
        [.. Stakes],
        MauBinhRules.Settlement.MinimumPlayers,
        new StartPolicy.ReadyThenCountdown(MauBinhWire.Countdown, MauBinhClock.Countdown),
        RulesVersion,
        MauBinhRules.Settlement.DefaultRakeBasisPoints,
        MauBinhClock.ResultDisplay,
        TableListing.EveryStake);

    /// <summary>603 done, 604 arranging again, 605 Báo Binh, 606 a card moved (AloneBinhMessageCode.ts:16-22).</summary>
    public IReadOnlySet<long> RoomCommands { get; } = FrozenSet.Create(MauBinhWire.Arranged, MauBinhWire.Rearrange, MauBinhWire.Declare, MauBinhWire.Update);

    /// <summary>
    /// (Seats dealt − 1) × 100 stakes: the most a seat can lose to one other is a dragon of one suit (100), more than rows
    /// ever take (26) and more than a foul (6) — <c>Settlement.MaximumLoss</c>, reached exactly in its tests. Throws for
    /// any other number of seats, or a stake no amount on the wire could carry.
    /// </summary>
    public long HoldFor(long stake, int dealt) => MauBinhRules.Settlement.MaximumLoss(stake, dealt);

    /// <summary>Nothing to tell a round before its deal: every round is played the same way.</summary>
    public string ParametersOf(DealRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return "{}";
    }

    /// <summary>
    /// The table's 202 between rounds and to a viewer during one (HOP-DONG-MAU-BINH §2): <c>gS</c> 1 at a waiting table —
    /// <c>rmT</c> the countdown the frame runs —, 4 while a round is on: the client reads 4 and 5 as "a round is on" and
    /// Tiến Lên's 3 as "waiting" (BM:66). No card: a seat of the round comes back through <see cref="MauBinhRound.ViewOf"/>.
    /// </summary>
    public JsonArray Snapshot(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return TableFrames.Snapshot(table, table.Phase == TablePhase.Playing ? MauBinhWire.TableArranging : MauBinhWire.TableWaiting, extras: null);
    }

    /// <summary>Shuffles and deals, every choice drawn from the frame's source (51 draws; an answer outside its bound deals nothing).</summary>
    public ITableRound Deal(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        var deal = MauBinhRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], new Shuffle(random));
        return MauBinhRound.Dealt(request, deal, Rules.RakeBasisPoints);
    }

    /// <summary>The frame's one source of chance, as the rules ask for theirs.</summary>
    private sealed class Shuffle(IRandomSource random) : MauBinhRules.IRandomSource
    {
        public int NextBelow(int exclusiveUpperBound) => random.NextBelow(exclusiveUpperBound);
    }
}
