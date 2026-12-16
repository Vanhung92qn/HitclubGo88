using Games.XiDach;

namespace Platform.Infrastructure.Games.XiDach;

/// <summary>Where a round stands (V260): every step checked by the row's trigger.</summary>
public enum XiDachRoundStatus : short
{
    Betting = 1,

    /// <summary>Dealt: the hands draw (phase 7). Never voided from here — results start to show.</summary>
    Drawing = 2,

    /// <summary>The dealer's plan is laid: its whole hand and the round's end are written; the settlement is next.</summary>
    Dealer = 3,
    Settled = 4,

    /// <summary>Betting closed with no main stake: no card, no money.</summary>
    Empty = 5,

    /// <summary>Voided before the deal: every stake came back.</summary>
    Voided = 6,
}

/// <summary>A public table of the lobby's list, or one player's solo table.</summary>
public enum XiDachTableKind : short
{
    Public = 1,
    Solo = 2,
}

/// <summary>The driver's hold on the game.</summary>
public sealed record XiDachLease(string Host, Guid HolderId, long Epoch);

/// <summary>Why a command did nothing: nothing was written, and no money moved.</summary>
public enum XiDachRefusal
{
    /// <summary>The round is not at the step the command is for: betting is over, the draws are over.</summary>
    WrongPhase = 1,

    /// <summary>The player has no seat at the round's table.</summary>
    NotSeated = 2,

    /// <summary>The player has no hand in the round.</summary>
    NotInRound = 3,

    /// <summary>A solo table: another hand's turn.</summary>
    NotYourTurn = 4,

    /// <summary>The hand stood, or may not draw (a natural, 21, five cards, bust).</summary>
    HandDone = 5,

    /// <summary>"Chống non" drew for the hand: it draws no more (the client's 0039).</summary>
    AutoDrawn = 6,

    /// <summary>A rule of the bet refused it: <see cref="XiDachAnswer.Rule"/> says which.</summary>
    Rules = 7,

    /// <summary>The request is not one the client sends: no gate, a gate twice, a total of nothing, a command id of the wrong form.</summary>
    BadRequest = 8,

    /// <summary>The game is closed.</summary>
    SwitchClosed = 9,

    /// <summary>The table is full.</summary>
    Full = 10,

    /// <summary>The wallet does not hold what it takes to sit (the table's entry).</summary>
    NotEnoughMoney = 11,

    /// <summary>The player's money still stands in a live round of another table.</summary>
    Elsewhere = 12,

    /// <summary>The player's money stands in the table's live round: it may not leave before the round ends.</summary>
    HasStake = 13,
}

/// <summary>What a command came to: done, nothing new to do (a total already taken), or refused.</summary>
public sealed record XiDachAnswer(XiDachRefusal? Refusal, BetRefusal? Rule = null, bool Unchanged = false)
{
    public static readonly XiDachAnswer Done = new((XiDachRefusal?)null);

    /// <summary>Every total asked was taken already: nothing is written, the player is told its stakes as they are.</summary>
    public static readonly XiDachAnswer NothingNew = new(null, null, true);

    public bool IsDone => Refusal is null;

    public static XiDachAnswer Refused(XiDachRefusal refusal) => new(refusal);

    public static XiDachAnswer RefusedBy(BetRefusal rule) => new(XiDachRefusal.Rules, rule);
}

/// <summary>
/// A bet request as the client sends it: the TOTALS it wants on its gates (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §4) — one gate for a main bet,
/// several for side and cross bets, several hands at a solo table. <see cref="CommandId"/> is the client's: a UUID made per command and
/// kept when the command is sent again (game-network.ts:301-352), so it is the request's idempotency key: the same command again is
/// applied once, and another command asking a total already taken changes nothing.
/// </summary>
public sealed record XiDachBetOrder(long RoundId, long TableId, long PlayerId, long LoginId, string CommandId, IReadOnlyList<BetAsk> Asks);

/// <summary>What a deal came to.</summary>
public enum XiDachDealOutcome
{
    /// <summary>Not dealt: the round is not there to deal, betting is not over, or the lease is not held.</summary>
    NotDue = 0,
    Dealt = 1,

    /// <summary>No main stake: the round ended with no card and no money (1 → 5).</summary>
    Empty = 2,

    /// <summary>The game was closed while the round took bets: it is the void's (<see cref="XiDachRoundStore.VoidAsync"/>).</summary>
    SwitchClosed = 3,
}

/// <summary>A table as it is configured, and the counter its narrators follow.</summary>
public sealed record XiDachTableRow(
    long Id,
    short GameId,
    XiDachTableKind Kind,
    long? OwnerId,
    long Stake,
    long Entry,
    long MainMost,
    long SideLeast,
    long SideMost,
    short Capacity,
    bool AlwaysOn,
    long Seq)
{
    public bool Solo => Kind == XiDachTableKind.Solo;

    public TableLimits Limits => new(Stake, MainMost, SideLeast, SideMost, Solo ? HandKey.SoloHands : 1);
}

/// <summary>A player seated at a table: since when, last seen, how many rounds in a row without a main stake.</summary>
public sealed record XiDachSeatRow(long PlayerId, DateTimeOffset JoinedAt, DateTimeOffset LastSeenAt, short IdleRounds);

/// <summary>A dealt hand as stored: its cards in order, whether it stood or was auto-drawn, what its result is fixed against.</summary>
public sealed record XiDachHandRow(HandKey Key, IReadOnlyList<Card> Cards, bool Stood, bool AutoDrawn, int? DealerCount)
{
    public Hand Hand => Hand.Of(Cards);

    /// <summary>Done: it stood, or it may not draw any more.</summary>
    public bool IsDone => Stood || !Hand.CanDraw;
}

/// <summary>A gate's confirmed total: the highest total taken on it.</summary>
public sealed record XiDachBetTotal(long PlayerId, int HandNo, BetGate Gate, long? TargetId, long Total);

/// <summary>A player's position in a round: its stakes, and — once settled — what came back, what a double loss asked, what was paid of it.</summary>
public sealed record XiDachPosition(long PlayerId, long Stake, long? Returned, long? ExtraDue, long? ExtraPaid);

/// <summary>
/// A guest's main bet as its seat shows it from <see cref="ShownAt"/> (docs/THIET-KE-XI-HOANG-GIA.md §19.3): display only — no position, no
/// escrow, no ledger. A guest with one is dealt a hand (hand 0) of real cards.
/// </summary>
public sealed record XiDachGuestBet(long PlayerId, long Amount, DateTimeOffset ShownAt);

/// <summary>A guest seated at a public table: since when, and the wallet its seat shows (display only).</summary>
public sealed record XiDachGuestRow(long PlayerId, DateTimeOffset JoinedAt, long WalletShown);

/// <summary>A crowd name (identity.player kind 3) as the guests and the virtual top take it: its id, its name, when it was made.</summary>
public sealed record XiDachCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// The guests the driver brings to a public table's next round, worked out from the table as it read it: who leaves, who comes with what
/// wallet, and who bets what, shown how long after the betting opens (docs/THIET-KE-XI-HOANG-GIA.md §19.3). The store applies it under the
/// table's lock, keeping a seat free and the guests at most <see cref="XiDachRoundStore.MostGuests"/>, or not at all: a guest never holds a
/// player's round back.
/// </summary>
public sealed record XiDachGuestPlan(IReadOnlyList<long> Leaving, IReadOnlyList<XiDachGuestRow> Coming, IReadOnlyList<XiDachGuestBetPlan> Bets)
{
    public static readonly XiDachGuestPlan None = new([], [], []);
}

/// <summary>A guest's shown main bet for the round that opens: its amount, and how long after the betting opens it shows.</summary>
public sealed record XiDachGuestBetPlan(long PlayerId, long Amount, TimeSpan ShownAfter);

/// <summary>
/// What a round's opening sees of its public table, under the table's lock, for its guests' plan: the table, how many players sit, the guests
/// seated there, the names seated as guests at the game's other tables, and the database's clock.
/// </summary>
public sealed record XiDachGuestSight(XiDachTableRow Table, int Players, IReadOnlyList<XiDachGuestRow> Seated, IReadOnlySet<long> Elsewhere, DateTimeOffset Clock);

/// <summary>What a guest's decision did: nothing (not its time, or its hand is done), a card, a stand.</summary>
public enum XiDachGuestAct
{
    None = 0,
    Drew = 1,
    Stood = 2,
}

/// <summary>A round as stored, with its hands, its gate totals and its positions — everything, the dealer's hidden cards included.</summary>
public sealed record XiDachRoundRow(
    long Id,
    long TableId,
    long Gn,
    XiDachRoundStatus Status,
    bool Solo,
    long Stake,
    long MainMost,
    long SideLeast,
    long SideMost,
    DateTimeOffset OpensAt,
    DateTimeOffset BettingAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset? DealtAt,
    DateTimeOffset? DrawAt,
    DateTimeOffset? AutoDrawAt,
    DateTimeOffset? HostAt,
    DateTimeOffset? ResultAt,
    DateTimeOffset? FinishAt,
    DateTimeOffset? EndAt,
    DateTimeOffset? EndsAt,
    int? TurnHand,
    DateTimeOffset? TurnEndsAt,
    IReadOnlyList<Card> DealerCards,
    bool Steered,
    IReadOnlyList<XiDachHandRow> Hands,
    IReadOnlyList<XiDachBetTotal> Bets,
    IReadOnlyList<XiDachPosition> Positions)
{
    public TableLimits Limits => new(Stake, MainMost, SideLeast, SideMost, Solo ? HandKey.SoloHands : 1);

    /// <summary>The guests' shown bets (docs/THIET-KE-XI-HOANG-GIA.md §19): each guest with one is dealt hand 0 — real cards, no money.</summary>
    public IReadOnlyList<XiDachGuestBet> GuestBets { get; init; } = [];

    /// <summary>Whether the hand is a guest's: hand 0 of a player with a shown bet in the round.</summary>
    public bool IsGuest(HandKey key) => key.HandNo == 0 && GuestBets.Any(bet => bet.PlayerId == key.PlayerId);

    /// <summary>The guest's shown bet in the round, if it has one.</summary>
    public XiDachGuestBet? GuestBetOf(long playerId) => GuestBets.FirstOrDefault(bet => bet.PlayerId == playerId);

    /// <summary>The player's confirmed stakes, as the bet rules read them.</summary>
    public PlayerStakes StakesOf(long playerId)
    {
        var hands = Solo ? HandKey.SoloHands : 1;
        var mains = new long[hands];
        var pairs = new long[hands];
        long dealerPair = 0;
        var crosses = new Dictionary<long, long>();
        foreach (var bet in Bets.Where(b => b.PlayerId == playerId))
        {
            switch (bet.Gate)
            {
                case BetGate.Main:
                    mains[bet.HandNo] = bet.Total;
                    break;
                case BetGate.PlayerPair:
                    pairs[bet.HandNo] = bet.Total;
                    break;
                case BetGate.DealerPair:
                    dealerPair = bet.Total;
                    break;
                case BetGate.Cross:
                    crosses[bet.TargetId!.Value] = bet.Total;
                    break;
            }
        }

        return new PlayerStakes(mains, pairs, dealerPair, crosses);
    }

    /// <summary>The main total on a hand: 0 without one.</summary>
    public long MainOn(HandKey key) =>
        Bets.Where(b => b.PlayerId == key.PlayerId && b.HandNo == key.HandNo && b.Gate == BetGate.Main).Select(b => b.Total).DefaultIfEmpty(0).Max();

    /// <summary>
    /// The dealer's turn laid at the plan, played again from the stored cards: the same hands in the same order, the dealer's drawn cards
    /// in the order they came. Null before the plan and when the dealer has a natural (it has no turn). A replay that does not end on
    /// the stored hand, or fixes a hand against another count than stored, is a broken round: it throws.
    /// </summary>
    public DealerPlan? Plan()
    {
        if (Status is not (XiDachRoundStatus.Dealer or XiDachRoundStatus.Settled) || Hand.Of([DealerCards[0], DealerCards[1]]).IsNatural)
        {
            return null;
        }

        var drawn = DealerCards.Skip(2).GetEnumerator();
        var plan = DealerPlan.Make(
            [DealerCards[0], DealerCards[1]],
            PlannedHands(Hands),
            _ => drawn.MoveNext() ? drawn.Current : throw new InvalidOperationException($"Xi Dach round {Id}: its plan asks for more dealer cards than it stored."));
        if (!plan.DealerCards.SequenceEqual(DealerCards)
            || Hands.Any(h => !h.Hand.IsNatural && (h.DealerCount is not { } count || plan.CheckedAt[h.Key] != count)))
        {
            throw new InvalidOperationException($"Xi Dach round {Id}: its plan played again does not end where it was stored.");
        }

        return plan;
    }

    /// <summary>The hands the dealer's plan checks, as it sees them, in the order it takes them: every hand but the naturals, fixed at the deal.</summary>
    public static IReadOnlyList<OpenHand> PlannedHands(IEnumerable<XiDachHandRow> hands) =>
        [.. hands.Where(h => !h.Hand.IsNatural).OrderBy(h => h.Key.PlayerId).ThenBy(h => h.Key.HandNo).Select(h => new OpenHand(h.Key, h.Cards.Count))];
}

/// <summary>
/// A table, its seats and its newest round, read in one snapshot with the database's clock: what a narrator tells from. <see cref="Names"/>
/// holds the display name of everyone seated or in the round, the guests' among them.
/// </summary>
public sealed record XiDachTableRead(
    DateTimeOffset Clock,
    XiDachTableRow Table,
    IReadOnlyList<XiDachSeatRow> Seats,
    XiDachRoundRow? Round,
    IReadOnlyDictionary<long, string>? Names = null)
{
    /// <summary>The guests seated at the table now (a public table's; docs/THIET-KE-XI-HOANG-GIA.md §19), in the order they came.</summary>
    public IReadOnlyList<XiDachGuestRow> Guests { get; init; } = [];
}

/// <summary>What the driver needs of a table: whether to open a round, and when its newest round's next step is due.</summary>
public sealed record XiDachTableLook(
    long TableId,
    XiDachTableKind Kind,
    bool AlwaysOn,
    int SeatsAlive,
    long? RoundId,
    XiDachRoundStatus? Status,
    DateTimeOffset? ClosesAt,
    DateTimeOffset? AutoDrawAt,
    DateTimeOffset? TurnEndsAt,
    DateTimeOffset? HostAt,
    DateTimeOffset? FinishAt,
    DateTimeOffset? EndsAt);

/// <summary>Every table's look, with the database's clock.</summary>
public sealed record XiDachTablesLook(DateTimeOffset Clock, IReadOnlyList<XiDachTableLook> Tables);

/// <summary>
/// A round's escrow does not hold what its positions staked: money went where the rows do not say. Nothing is paid; the round waits
/// for a person (CLAUDE.md rules 16, 20).
/// </summary>
public sealed class XiDachEscrowMismatchException(long roundId, string detail)
    : Exception($"Xi Dach round {roundId}: {detail}.")
{
    public long RoundId { get; } = roundId;
}
