using System.Text.Json.Serialization;
using Games.Blackjack;

namespace Platform.Infrastructure.Games.Blackjack;

/// <summary>Where a round stands (V160): every step checked by the row's trigger.</summary>
public enum BlackjackRoundStatus : short
{
    Betting = 1,

    /// <summary>The bets are frozen; the cards are not out yet.</summary>
    Dealing = 2,
    Checking = 3,
    Playing = 4,

    /// <summary>The seats are through: the settlement is next, and it plays the dealer's cards.</summary>
    DealerTurn = 5,
    Settled = 6,

    /// <summary>Frozen to void: no command applies any more, and only the refund is next.</summary>
    Voiding = 7,
    Voided = 8,
}

/// <summary>The driver's hold on the game.</summary>
public sealed record BlackjackLease(string Host, Guid HolderId, long Epoch);

/// <summary>Why a command did nothing: nothing was written, and no money moved.</summary>
public enum BlackjackRefusal
{
    /// <summary>The round is not at the step the command is for: betting is over, the round has moved on.</summary>
    WrongPhase = 1,

    /// <summary>It is another seat's turn.</summary>
    NotYourTurn = 2,

    /// <summary>The player has no seat at the room, or no hand in the round.</summary>
    NotInRound = 3,

    /// <summary>The move's own rule refuses it.</summary>
    NotAllowed = 4,
    InsufficientFunds = 5,
    NotAMultiple = 6,
    OverLimit = 7,
    NoMainBet = 8,
    TargetHasNoBet = 9,
}

/// <summary>What a command came to, as far as the caller knows. <see cref="Refusal"/> set: nothing was written. Otherwise it is committed.</summary>
public sealed record BlackjackAnswer(BlackjackRefusal? Refusal)
{
    public static readonly BlackjackAnswer Done = new((BlackjackRefusal?)null);

    public static BlackjackAnswer Refused(BlackjackRefusal refusal) => new(refusal);
}

/// <summary>A chip of a main bet (1001) or a pair bet (1002). <see cref="TargetId"/> set: a pair bet.</summary>
/// <param name="RequestId">Chosen by the host when the command arrives: its idempotency key, the same whenever the one command is sent again.</param>
public sealed record BlackjackBetOrder(Guid RequestId, long RoundId, short Room, long PlayerId, long Amount, long? TargetId = null);

/// <summary>What the room and its newest round look like, for the driver and the lobby: read with the database's clock.</summary>
public sealed record BlackjackRoomLook(
    short Room,
    long Stake,
    long Seq,
    int SeatsTaken,
    int SeatsAlive,
    long? RoundId,
    BlackjackRoundStatus? Status,
    bool PhaseDue,
    bool NextMayOpen);

/// <summary>One look at every room.</summary>
public sealed record BlackjackRoomsLook(IReadOnlyList<BlackjackRoomLook> Rooms, DateTimeOffset Clock);

/// <summary>What a socket is told at a room after <c>seq</c>.</summary>
public sealed record BlackjackToldRow(long Seq, BlackjackTold Told);

/// <summary>A seat as a snapshot lists it.</summary>
public sealed record BlackjackSeatRow(long PlayerId, string DisplayName, short Seat);

/// <summary>A hand as a snapshot shows it.</summary>
public sealed record BlackjackHandRow(short HandNo, IReadOnlyList<int> Cards, long Bet, bool Done);

/// <summary>A pair bet as a snapshot shows it.</summary>
public sealed record BlackjackPairRow(long BettorId, long TargetId, long Amount);

/// <summary>A player's part of the live round as a snapshot shows it.</summary>
public sealed record BlackjackPlayerRow(long PlayerId, short Seat, long Bet, long Insurance, SeatExit Exit, IReadOnlyList<BlackjackHandRow> Hands);

/// <summary>
/// A room as a socket joins it: read in one snapshot of the database, so it shows everything told up to <see cref="Seq"/>.
/// 🔴 <see cref="DealerUp"/> and only it: the statement does not read the hole card.
/// </summary>
public sealed record BlackjackTableRead(
    long Seq,
    long Stake,
    IReadOnlyList<BlackjackSeatRow> Seats,
    long? RoundId,
    BlackjackRoundStatus? Status,
    TimeSpan Remaining,
    int? DealerUp,
    int? TurnSeat,
    IReadOnlyList<BlackjackPlayerRow> Players,
    IReadOnlyList<BlackjackPairRow> Pairs);

/// <summary>What is told, by kind: what each frame of the room needs, and only what any player at the table may see.</summary>
public enum BlackjackToldKind
{
    BettingOpened = 1,
    BetPlaced = 2,
    PairPlaced = 3,
    Dealt = 4,
    TurnChanged = 5,
    EvenMoney = 6,
    InsuranceBought = 7,
    Surrendered = 8,
    Hit = 9,
    StoodFirstHand = 10,
    Split = 11,
    Doubled = 12,
    Finished = 13,
    PlayerJoined = 14,
    PlayerLeft = 15,
    Dismissed = 16,
    Chat = 17,
    Voided = 18,
}

/// <summary>A hand in what is told.</summary>
public sealed record BlackjackToldHand(
    [property: JsonPropertyName("cs")] IReadOnlyList<int> Cards,
    [property: JsonPropertyName("bH")] long Bet,
    [property: JsonPropertyName("d")] bool Done);

/// <summary>A player's entry in what is told: only what the frame tells.</summary>
public sealed record BlackjackToldEntry(
    [property: JsonPropertyName("p")] long PlayerId)
{
    [JsonPropertyName("m")]
    public long? Gold { get; init; }

    [JsonPropertyName("h")]
    public BlackjackToldHand? Hand { get; init; }

    [JsonPropertyName("h2")]
    public BlackjackToldHand? SecondHand { get; init; }

    /// <summary>The player's state as the wire numbers it (<c>pS</c>).</summary>
    [JsonPropertyName("s")]
    public int? State { get; init; }

    [JsonPropertyName("x")]
    public long? Returned { get; init; }

    [JsonPropertyName("n")]
    public long? Net { get; init; }

    [JsonPropertyName("r")]
    public int? Result { get; init; }

    [JsonPropertyName("wo")]
    public IReadOnlyList<long>? WonPairsOn { get; init; }

    [JsonPropertyName("wm")]
    public long? PairWinnings { get; init; }
}

/// <summary>
/// One thing told at a room, as it is kept in game.blackjack_event. 🔴 <see cref="DealerCards"/> holds the up card alone until
/// <see cref="BlackjackToldKind.Finished"/>: the row is read by every host and shown to everyone at the table.
/// </summary>
public sealed record BlackjackTold(
    [property: JsonPropertyName("k")] BlackjackToldKind Kind)
{
    [JsonPropertyName("ms")]
    public long? Milliseconds { get; init; }

    [JsonPropertyName("p")]
    public long? PlayerId { get; init; }

    [JsonPropertyName("t")]
    public long? TargetId { get; init; }

    /// <summary>A total: a player's bet, the money on a pair, an insurance.</summary>
    [JsonPropertyName("tt")]
    public long? Total { get; init; }

    /// <summary>The chip just put down, what came back.</summary>
    [JsonPropertyName("a")]
    public long? Amount { get; init; }

    [JsonPropertyName("m")]
    public long? Gold { get; init; }

    [JsonPropertyName("n")]
    public long? Net { get; init; }

    [JsonPropertyName("dc")]
    public IReadOnlyList<int>? DealerCards { get; init; }

    [JsonPropertyName("es")]
    public IReadOnlyList<BlackjackToldEntry>? Entries { get; init; }

    /// <summary>The move before: <c>fP</c>, or null for none.</summary>
    [JsonPropertyName("l")]
    public BlackjackToldEntry? Last { get; init; }

    [JsonPropertyName("e")]
    public BlackjackToldEntry? Entry { get; init; }

    /// <summary>Whose turn it is now.</summary>
    [JsonPropertyName("tp")]
    public long? TurnPlayer { get; init; }

    [JsonPropertyName("dn")]
    public string? DisplayName { get; init; }

    [JsonPropertyName("st")]
    public int? Seat { get; init; }

    /// <summary>A chat line, the words of a dismissal.</summary>
    [JsonPropertyName("w")]
    public string? Words { get; init; }
}

/// <summary>The escrow does not hold what the round's rows say is in it: nothing is paid (CLAUDE.md rule 16); the round waits for a person.</summary>
public sealed class BlackjackEscrowMismatchException(long roundId, string detail)
    : Exception($"Blackjack round {roundId}: {detail}.")
{
    public long RoundId { get; } = roundId;
}
