using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// Where a table hands what it has ALREADY done in memory to the host's registry writer (docs/THIET-KE-P6.md §5.8): a
/// seat is removed memory first, database after. The writer ends the row at least once
/// (<see cref="ISeatRegistry.EndSeatAsync"/>, again after every answer that did not come) and closes a table's row after
/// its last seat's. A round in progress never waits for any of it: every method returns at once, on any thread, and
/// cannot fail.
/// </summary>
/// <remarks>The writer itself — its loop, its order per table, its drain at shutdown — is step P6.4b.</remarks>
internal interface IRegistryWrites
{
    /// <summary>
    /// The seat is gone from memory: the writer ends THAT row, by its id. However late it does so, it cannot end the row
    /// of the same player's next sitting at the same place (docs/THIET-KE-P6.md §5.8).
    /// </summary>
    /// <param name="seatRowId">The id the seat kept from its confirmation (<see cref="Seating.Seated"/>).</param>
    void SeatEnded(long seatRowId);

    /// <summary>
    /// A row of <paramref name="seat"/> may exist and nobody knows its id (<see cref="Seating.Unknown"/>): the writer
    /// LOOKS, so that nobody waits for the absent player to ask again. The key says WHERE to look; it never says what to
    /// end (docs/THIET-KE-P6.md §5.8; review FC2-1).
    /// </summary>
    /// <remarks>
    /// <para>ONE PASS of the look, in this order: the writer READS the player's open row
    /// (<see cref="ISeatRegistry.ReadStandingAsync"/>) and then asks memory ONE question about THAT row
    /// (<see cref="TableDirectory.HeldAs"/>) — the garbage rule's own, and no other: the row is ended, by its id, only
    /// when NO seat in memory keeps its id AND its player has no place reserved at its table. The row found may be the
    /// player's NEXT sitting at that very place (it retried and sat): a seat keeps it, and it is never ended.</para>
    /// <para>THE LOOK IS NEVER DROPPED. It is asked again until it has an answer, and only three things are one: the
    /// pass ENDED a row (the database answered the ending); the player's open row is a SITTING (a seat keeps its id —
    /// a player has one open row at most, so nothing is left to find); or the player has NO open row at that table and
    /// no attempt of the INSERT can still commit (the store bounds one attempt: until that time has passed since the
    /// look was handed over, "no row" is not an answer). Everything else — the read or the ending not answered, the
    /// player's place still RESERVED at that table — keeps the look.</para>
    /// <para>What bounds it: a reservation lives until its table's next turn (the join's release is in its lane; its
    /// own clock ends it after <see cref="TablePolicy.Reservation"/>) or until the table closes; a table takes no turn
    /// only while it waits for its own round's money — for as long as the ledger is away, and no longer. At the host's
    /// stop the tables close before the writer drains: no reservation is left then.</para>
    /// </remarks>
    void SeatMayExist(SeatKey seat);

    /// <summary>The table is closed in memory: every seat of it has been handed over before this.</summary>
    void TableClosed(long tableId);

    /// <summary>
    /// A "Báo quây" its player has ALREADY been answered for (docs/THIET-KE-P6.md §5.13): the writer records it
    /// (<see cref="ISeatRegistry.RecordReportAsync"/>), at least once — a host that dies first loses it, which is accepted.
    /// </summary>
    void Reported(TableReport report);
}
