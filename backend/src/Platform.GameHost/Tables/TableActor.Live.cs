namespace Platform.GameHost.Tables;

// The admin's live view of a table (docs/THIET-KE-ADMIN-GAME-BAI.md §7): while the admin's page watches a table, the host's
// live writer asks the table for its round's record so far, about once a second, and writes it for the admin alone. The
// record is built here, on the table's own loop, where the round is safe to read; nothing of it is told to any seat.
internal sealed partial class TableActor
{
    private void OnReadRecord(ReadRecord ask)
    {
        if (!ask.Reply.TryClaim())
        {
            return;
        }

        // A round still playing, or settling: once its settlement commits, its record is the round's own (game.card_round).
        if (_stage is not (Stage.Playing or Stage.Settling) || _round is not IRecordedRound recorded || _liveRound is not { } roundId)
        {
            ask.Reply.Answer(null);
            return;
        }

        try
        {
            ask.Reply.Answer(new TableLiveRecord(roundId, recorded.RecordSoFar()));
        }
        catch (Exception fault) when (fault is not OperationCanceledException)
        {
            // The view's loss alone: nothing of the round depends on it.
            Say(() => TableLog.RecordNotRead(_logger, TableId, roundId, TableLog.Describe(fault)));
            ask.Reply.Decline();
        }
    }
}
