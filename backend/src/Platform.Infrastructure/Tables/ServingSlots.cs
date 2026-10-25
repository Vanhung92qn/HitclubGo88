using System.Collections.Immutable;

namespace Platform.Infrastructure.Tables;

// Which slot SERVES (docs/THIET-KE-P6.md §4.4, §5.16): the deployment's switch between the two colours — one slot per
// colour, blue 1 and green 2 — and what an operator or a deploy script reads of the slots. Not part of seam 1: no table
// and no host asks it; the worker's tables-switch and tables-list do (SlotCommands).

/// <summary>What one switch of the serving slot did (<see cref="CardTableStore.SwitchServingAsync"/>).</summary>
public abstract record ServingSwitch
{
    /// <summary>
    /// The target serves from now on, in the same transaction that set every other serving slot retiring — with
    /// <paramref name="RetireBy"/> the database's clock plus the limit asked for. <paramref name="Retiring"/> is empty at a
    /// first start, when no slot served.
    /// </summary>
    /// <param name="RoundsPlayingOnRetiring">Rounds still playing on the slots set retiring: what a limit of 0 voids at once.</param>
    /// <param name="Stopped">
    /// Serving or retiring slots that NOBODY holds, sent straight to stopped (review rs2, M2): their colour is gone, so
    /// nothing would ever mark them stopped, and every later switch would be refused for a retirement under way.
    /// </param>
    public sealed record Switched(int Slot, ImmutableArray<int> Retiring, DateTimeOffset? RetireBy, int RoundsPlayingOnRetiring, ImmutableArray<int> Stopped) : ServingSwitch;

    /// <summary>The target served already: nothing was written (the switch asked again, after its answer was lost).</summary>
    public sealed record AlreadyServing(int Slot) : ServingSwitch;

    /// <summary>Nothing was written, and why: the switch would leave players at a slot nobody serves, or two retirements at once.</summary>
    public sealed record Refused(SwitchRefusal Why, string Detail) : ServingSwitch;

    /// <summary>Nothing was written: the database could not be asked.</summary>
    public sealed record Unavailable : ServingSwitch;

    /// <summary>The statement was sent and its answer never came: it may have committed. Ask again — the switch is idempotent.</summary>
    public sealed record Unknown : ServingSwitch;
}

/// <summary>Why a switch of the serving slot was refused.</summary>
public enum SwitchRefusal
{
    /// <summary>The database has no such slot (<c>game.card_host</c>): a slot comes from a migration.</summary>
    NoSuchSlot = 1,

    /// <summary>
    /// The target is not READY: no process holds it, or its heartbeat is older than
    /// <see cref="CardTableStore.HeartbeatFreshFor"/>, or it has not swept what its earlier epochs left (<c>ready_at</c>).
    /// Players sent there would wait at a door that does not open.
    /// </summary>
    TargetNotReady = 2,

    /// <summary>
    /// Another slot is still retiring: its rounds are playing out. One retirement at a time — finish it first (wait for it
    /// to reach "stopped"). Switching BACK to the retiring slot is not this: the target may be the one that retires.
    /// </summary>
    RetirementUnderWay = 3,
}

/// <summary>A table-server slot as an operator and a deploy script read it, on the DATABASE's clock (<see cref="CardTableStore.ReadSlotsAsync"/>).</summary>
/// <param name="Incarnation">The process start that holds it; null when nobody does (stopped cleanly, or fenced).</param>
/// <param name="HeartbeatAge">Now minus its last heartbeat; null when it never had one.</param>
/// <param name="ReadyAt">When its earlier epochs were swept under its current epoch; null until they are.</param>
/// <param name="RetireBy">With <see cref="SlotState.Retiring"/>: when the rounds still playing on it are voided.</param>
/// <param name="Ready">
/// Held, swept, and a heartbeat no older than <see cref="CardTableStore.HeartbeatFreshFor"/>: the rule a switch to it is
/// judged by, at the same instant as the rest of the row.
/// </param>
/// <param name="OpenTables">Its tables that are open, of any epoch.</param>
/// <param name="RoundsPlaying">Its rounds that are playing, of any epoch.</param>
/// <param name="RoundsQuarantined">Its rounds that are quarantined: frozen holds, until an operator ends them.</param>
public sealed record SlotStatus(
    int Slot,
    SlotState State,
    long Epoch,
    Guid? Incarnation,
    TimeSpan? HeartbeatAge,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? RetireBy,
    bool Ready,
    int OpenTables,
    int RoundsPlaying,
    int RoundsQuarantined);

/// <summary>Why an operator's void of a round (<see cref="CardTableStore.OperatorVoidAsync"/>) moved nothing.</summary>
public enum OperatorVoidRefusal
{
    /// <summary>No round has that id.</summary>
    NoSuchRound = 1,

    /// <summary>The round is settled: its result stands.</summary>
    RoundSettled = 2,

    /// <summary>
    /// The round plays at an open table of the host that holds its slot now and still beats (within
    /// <see cref="CardTableStore.OperatorVoidHolderSilentFor"/>): that host plays it. Close its table first.
    /// </summary>
    PlayingAtALiveTable = 3,
}
