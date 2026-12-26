namespace Games.LongTu;

/// <summary>
/// Long Tu's one version so far, the Hitclub and Go88 vgmn_203 (docs/cong/go88/HOP-DONG-LONG-TU.md): its code lives in the family's layer
/// until a second version comes (CLAUDE.md §2), and then moves to a folder of its own with this id.
/// </summary>
public static class LongTuGame
{
    /// <summary>
    /// The canonical id (docs/cong/README.md §5): the lease, the switch and the levers are the game's. A new family's, 601-999 — under the
    /// table pools' (4096) and the house rooms' (4700) limits.
    /// </summary>
    public const short GameId = 612;
}

/// <summary>
/// A round's outcome, the client's <c>rs.wS</c>: the numbers of <c>LongTu.WiningSide</c> (T595/LongTuData.ts:25-29, both clients). A bet is
/// on <see cref="Blue"/> or <see cref="Red"/> alone; <see cref="Draw"/> gives every stake back (contract §2).
/// </summary>
public enum RoundOutcome : short
{
    /// <summary>The blue side's four cards score more.</summary>
    Blue = 1,

    /// <summary>The red side's four cards score more.</summary>
    Red = 2,

    /// <summary>The two sides score the same: every stake comes back, whichever side it was on.</summary>
    Draw = 3,
}

/// <summary>The side a bet is on: never <see cref="RoundOutcome.Draw"/> — the client has no cell for it (contract §1).</summary>
public enum BetSide : short
{
    Blue = 1,

    Red = 2,
}

/// <summary>
/// What decided a round's shown cards — a column of the round, written by the close, never inferred (as Tam Hoa's, the lead 2026-12-17):
/// only a round of <see cref="Drawn"/> must show the cards its commitment names; the reconciliation skips the others, and only them
/// (contract §7, §8.3).
/// </summary>
public enum ResultSource : short
{
    /// <summary>The eight cards drawn at the open, the ones the hash commits to.</summary>
    Drawn = 1,

    /// <summary>The admin's set result (chỉnh cầu): the last card of each side swapped at the close.</summary>
    AdminSet = 2,

    /// <summary>The admin's auto-lose: the last card of each side swapped at the close.</summary>
    AutoLose = 3,
}
