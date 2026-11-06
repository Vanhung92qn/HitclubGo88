namespace Games.Slots.Cc30;

/// <summary>
/// The commands that move a play session (docs/HOP-DONG-SLOT-CC30.md §2.1), by what the client sends: a paid spin opens a
/// session, every later step of it is one of the others. The client numbers the session's frames 1, 2, 3… (<c>v</c>).
/// </summary>
public enum PlayCommand : short
{
    /// <summary><c>ng</c>: the paid spin that opens a session.</summary>
    NormalSpin = 1,

    /// <summary><c>fo</c>: the player's choice among the free options.</summary>
    FreeSpinOption = 2,

    /// <summary><c>fg</c>: a free spin, of whatever free game the session plays.</summary>
    FreeSpin = 3,

    /// <summary><c>mg</c>: one pick of a mini game.</summary>
    MiniGame = 4,
}

/// <summary>An operator's order for a player's next paid spin of a version (docs/TINH-NANG-CHO-PHEP.md); the version reads its kind.</summary>
/// <param name="Kind">One of the version's order kinds.</param>
/// <param name="Tier">The jackpot an order names, for a kind that names one.</param>
public sealed record Cc30SlotOrder(short Kind, JackpotTier? Tier);

/// <summary>What a paid spin meets, read in its transaction (docs/THIET-KE-SLOT-CC30.md §9): an order first, then the auto-lose.</summary>
/// <param name="Order">The order this spin consumes; null when none waits, or the one waiting does not fit this spin's bet.</param>
/// <param name="AutoLoseBp">The game's auto-lose, in parts of ten thousand of its paid spins.</param>
public sealed record Cc30SlotLevers(Cc30SlotOrder? Order, int AutoLoseBp)
{
    public static readonly Cc30SlotLevers None = new(null, 0);
}

/// <summary>One step of a play session: what the store books and keeps, and what the version's frame tells.</summary>
/// <param name="Won">What the house pays into the wallet in this step, without the pool of a pop.</param>
/// <param name="Pop">The jackpot this step pops, with what the house adds on top of its pool; null for none.</param>
/// <param name="Next">The command the session waits for now; null when this step finished it.</param>
/// <param name="State">The session as the version needs it for its next step: the version's own JSON, kept by the store as it is.</param>
/// <param name="Shown">What the step shows: the version's own JSON, from which its frame is built, the first time and on a resend alike.</param>
/// <param name="Source">Where a paid spin's outcome came from; <see cref="OutcomeSource.Drawn"/> for a later step.</param>
public sealed record Cc30SlotStep(long Won, JackpotPop? Pop, PlayCommand? Next, string State, string Shown, OutcomeSource Source);

/// <summary>
/// One version of the cc30 slot family as the session store sees it: its service, bets and jackpots, and the steps of its
/// play sessions. Nothing here knows an account, a socket or a clock (CLAUDE.md §8); every version is data and a reading of it.
/// </summary>
public interface ICc30Slot
{
    /// <summary>The client's <c>GAME_ID</c>, which is the cc30 service the frames carry (<c>sId</c>).</summary>
    string ServiceId { get; }

    /// <summary>The client's gid of this version. The family's own code never names one.</summary>
    short GameId { get; }

    BetLadder Bets { get; }

    JackpotLadder Jackpots { get; }

    /// <summary>Whether an order can be laid on a paid spin of this bet. One that cannot waits for a spin it fits.</summary>
    bool Fits(Cc30SlotOrder order, CoinBet bet);

    /// <summary>The paid spin that opens a session. An order in the levers must fit the bet (<see cref="Fits"/>).</summary>
    Cc30SlotStep Spin(CoinBet bet, Cc30SlotLevers levers, IRandomSource random);

    /// <summary>A later step of an open session; null when the session does not wait for this command, or the argument is not one it takes.</summary>
    /// <param name="state">The <see cref="Cc30SlotStep.State"/> of the session's last step.</param>
    /// <param name="argument">The command's argument: the option of <c>fo</c>, the cell of <c>mg</c>; 0 for a command without one.</param>
    Cc30SlotStep? Advance(string state, PlayCommand command, int argument, IRandomSource random);
}

/// <summary>Every version of the family this server runs. Another version joins here, and nowhere else in the family.</summary>
public static class Cc30Slots
{
    public static IReadOnlyList<ICc30Slot> All { get; } =
    [
        new NaTra.NaTraGame(),
    ];

    /// <summary>The version of a gid; null for one this family does not run.</summary>
    public static ICc30Slot? Of(long gameId) => All.FirstOrDefault(slot => slot.GameId == gameId);
}
