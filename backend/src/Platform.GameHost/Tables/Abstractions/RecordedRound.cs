namespace Platform.GameHost.Tables;

// The round in play as the admin's live view reads it (docs/THIET-KE-ADMIN-GAME-BAI.md §7; the owner, 2026-11-03: the admin
// sees a table's round live, "hiện cả bài úp"): NOT one of the frozen seams. A settled round's record already leaves the round,
// with every hand in it, for game.card_round.record (RoundEnd.Record); this gives the same bytes while the round plays.

/// <summary>
/// A round that writes its record SO FAR: the deal — every hand, the folded ones too —, and every move made until now, as the
/// record its settlement will write (<see cref="RoundRecord"/>, the same format). It goes to ONE place: the table answers it
/// to the host's live writer (TableLiveWriter), which writes it into game.card_table_live for the admin while the admin's page
/// watches the table — never into a frame, a log line or any socket (LiveRecordTests).
/// </summary>
internal interface IRecordedRound
{
    /// <summary>The round's record so far. Pure; built on the table's own loop.</summary>
    RoundRecord RecordSoFar();
}
