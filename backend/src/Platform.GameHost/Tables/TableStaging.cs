namespace Platform.GameHost.Tables;

/// <summary>
/// What the card bots ask of a table beyond what a page may (docs/THIET-KE-BOT-GAME-BAI.md §4.7, part E): the director's
/// permit for ONE round of machines alone, staged for a person, and a machine's ask, near that round's end, to hold its
/// clock for a person. The table decides each by its own rules (TableActor.Staging.cs); false: not granted, not answered in
/// the policy's patience, or no such table here.
/// </summary>
internal interface ITableStaging
{
    /// <summary>Lets the waiting table <paramref name="tableId"/>, at which no person sits, deal its machines one round.</summary>
    ValueTask<bool> StageAsync(long tableId, CancellationToken cancellationToken);

    /// <summary>The machine of <paramref name="playerId"/> at <paramref name="place"/> asks for the staged round's clock to be held for a person.</summary>
    ValueTask<bool> HoldAsync(long tableId, int place, long playerId, CancellationToken cancellationToken);

    /// <summary>The table still holds its round's clock: a machine that holds its move back goes by this. Never waits.</summary>
    bool IsHeld(long tableId);

    /// <summary>The table still has its permit for a round of machines alone: machines that were let start one go by this. Never waits.</summary>
    bool IsPermitted(long tableId);
}
