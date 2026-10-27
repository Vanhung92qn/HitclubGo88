using System.Collections.Frozen;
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
/// every table: it holds nothing.
/// </summary>
/// <remarks>
/// It knows no socket, no ledger and no database: the frame holds the money (<see cref="HoldFor"/> says how much), owns
/// the clocks and tells the frames; this class and its round only say WHAT is dealt, told, asked and paid.
/// </remarks>
internal sealed class PhomGame : ITableGame
{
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

    public int GameId => PhomWire.GameId;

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
        Settlement.DefaultRakeBasisPoints,
        PhomClock.ResultDisplay,
        TableListing.EveryStake);

    /// <summary>852 draw, 853 eat, 854 lay, 856 send, 857 discard, 858 declare (AlonePhomFullScreenGameView.ts:2422-2552).</summary>
    public IReadOnlySet<long> RoomCommands { get; } =
        FrozenSet.Create(PhomWire.Draw, PhomWire.Eat, PhomWire.Lay, PhomWire.Send, PhomWire.Discard, PhomWire.Declare);

    /// <summary>
    /// Eleven stakes for every other seat dealt in (<c>Settlement.MaximumLoss</c>): three of the seat's cards eaten by each
    /// other seat (1 + 1 + 4), then the seat covers the table for a win (5 each). Reached exactly at two seats
    /// (Games.Phom.Tests.MaximumLossTests). For two to four seats and a stake no amount on the wire is too small for:
    /// anything else THROWS rather than name a hold nothing was proven for.
    /// </summary>
    public long HoldFor(long stake, int dealt) => Settlement.MaximumLoss(stake, dealt);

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
    public ITableRound Deal(DealRequest request, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(random);
        var deal = PhomRules.Deal.Shuffle([.. request.Seats.Select(dealt => dealt.Seat)], FirstSeat(request), new Shuffle(random));
        return PhomRound.Dealt(request, deal, Rules.RakeBasisPoints);
    }

    /// <summary>Phỏm's table snapshot is the plain one: a resuming seat's own frame adds the round (<c>pi</c>, cards, melds).</summary>
    public JsonArray Snapshot(TableSnapshot table) => TableFrames.Snapshot(table);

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
