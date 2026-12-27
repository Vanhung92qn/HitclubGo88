using Games.Slots.Cc30;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>
/// A paid spin as a command asks it (<c>ng</c>). <paramref name="SessionId"/> and <paramref name="PublicId"/> are taken once for the
/// command and kept for every attempt of it: the ledger's key is made from the session id.
/// </summary>
/// <param name="BetId">The client's <c>bId</c>: the bet key and the extra key joined.</param>
/// <param name="CommandId">The client's <c>cId</c>: a command sent again is answered from the step it made.</param>
public sealed record Cc30SpinOrder(long SessionId, Guid PublicId, short GameId, long PlayerId, long LoginId, string BetId, string CommandId);

/// <summary>A later step of the player's open session as a command asks it (<c>fo</c>, <c>fg</c>, <c>mg</c>).</summary>
/// <param name="Argument">The option of <c>fo</c>, the cell of <c>mg</c>; 0 for <c>fg</c>.</param>
public sealed record Cc30StepOrder(short GameId, long PlayerId, string CommandId, PlayCommand Command, int Argument);

/// <summary>
/// A gamble round as a command asks it (<c>gg</c>): a session of its own, so it carries a session id and a public id of its own,
/// taken once for the command and kept for every attempt of it. What it stakes is NOT in the order - the store reads that off the
/// session the round follows, under the player's account lock (<see cref="Games.Slots.Cc30.ICc30SlotGamble"/>); the client's own
/// <c>totalBet</c> is only read for whether it is zero, which is the player collecting instead of gambling.
/// </summary>
/// <param name="Option">The choice the player made (the hand of Bí Mật Cleopatra: 1 left, 2 right).</param>
public sealed record Cc30GambleOrder(long SessionId, Guid PublicId, short GameId, long PlayerId, long LoginId, int Option, string CommandId);

/// <summary>Why a command was refused. Nothing was written.</summary>
public enum Cc30SlotRefusal
{
    /// <summary>A bet, a game or a command id this family does not take.</summary>
    InvalidBet = 1,

    /// <summary>The game's switch is closed: no session opens.</summary>
    GameClosed,

    /// <summary>The login the spin came with is not live.</summary>
    SessionEnded,

    InsufficientFunds,

    /// <summary>A paid spin while the player's session of the game waits for its next step: the client resumes it on join.</summary>
    SessionOpen,

    /// <summary>A later step with no open session of the game.</summary>
    NoSession,

    /// <summary>A later step the open session does not wait for, or an argument it does not take.</summary>
    OutOfTurn,

    /// <summary>Lost the race for the session's next version every time it was tried: another command keeps moving it.</summary>
    Busy,

    /// <summary>
    /// A paid spin asked again after the ledger compaction (P7b) took the session it opened, its rows and its key: played once
    /// already, never again (<see cref="Platform.Infrastructure.Ledger.LedgerTransactionContext.CompactionReachedAsync"/>).
    /// </summary>
    Compacted,
}

/// <summary>
/// A step as committed: what the frame tells, read back the same when the command comes again or a <c>glt</c> asks for it.
/// </summary>
/// <param name="SessionId">The session's id: the ledger reference (kind 25).</param>
/// <param name="PublicId">The client's play session (<c>id</c>).</param>
/// <param name="Version">The client's <c>v</c> of this step.</param>
/// <param name="Shown">The version's own record of what the step showed: its frame is built from it alone.</param>
/// <param name="Won">What the house paid into the wallet in this step, without a pop.</param>
/// <param name="JackpotTier">The pool that popped in this step; null for none.</param>
/// <param name="JackpotWon">What that pool held and paid.</param>
/// <param name="Boost">What the house added on top of the pool.</param>
/// <param name="SessionWon">Everything the session paid into the wallet up to and with this step (<c>wat</c>).</param>
/// <param name="Finished">This step finished the session (<c>isF</c>).</param>
public sealed record Cc30SlotPlayed(
    long SessionId,
    Guid PublicId,
    short GameId,
    int BetLevel,
    int ExtraLevel,
    int Version,
    string CommandId,
    PlayCommand Command,
    string Shown,
    long Won,
    JackpotTier? JackpotTier,
    long JackpotWon,
    long Boost,
    long SessionWon,
    bool Finished)
{
    /// <summary>The client's <c>bId</c> of the session ("a0" at bet level 10).</summary>
    public string BetId => string.Concat(
        BetLadder.KeyOf(BetLevel),
        ExtraLevel.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>What this step paid into the wallet: its win, the pool of its pop and what the house added.</summary>
    public long Paid => checked(Won + JackpotWon + Boost);
}

/// <summary>A command's fate: played (now, or earlier and read back), or refused with nothing written.</summary>
public sealed record Cc30SlotResult(Cc30SlotPlayed? Played, Cc30SlotRefusal? Refusal)
{
    public static Cc30SlotResult Of(Cc30SlotPlayed played) => new(played, null);

    public static Cc30SlotResult Refused(Cc30SlotRefusal refusal) => new(null, refusal);
}

/// <summary>A player's open session of a game, as a join resumes it (docs/HOP-DONG-SLOT-CC30.md §11.3).</summary>
/// <param name="State">The version's own record of the session (<see cref="Cc30SlotStep.State"/>).</param>
/// <param name="Won">What the session paid so far (<c>wat</c>).</param>
public sealed record Cc30OpenSession(long SessionId, Guid PublicId, int BetLevel, int ExtraLevel, int Version, PlayCommand Next, string State, long Won);
