namespace Platform.GameHost.Tables;

/// <summary>
/// The lines the card tables write. NO line here takes an exception, an exception's message, a frame's body or anything
/// of a round's cards (docs/THIET-KE-P6.md §5.4): a game's rules name cards in their exceptions' messages, and a round in
/// progress must leave no card in a log. A fault is told by its TYPE and where it was thrown — table, round, seat, command.
/// </summary>
internal static partial class TableLog
{
    /// <summary>The type of <paramref name="fault"/> and its stack, without its message: what a line may say of an exception.</summary>
    public static string Describe(Exception fault)
    {
        ArgumentNullException.ThrowIfNull(fault);
        return $"{fault.GetType().FullName}{Environment.NewLine}{fault.StackTrace}";
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: handling a message of player {PlayerId} (kind {Kind}, command {Command}) threw {Fault}. The message failed; the table goes on.")]
    public static partial void CommandFailed(ILogger logger, long tableId, long roundId, long playerId, string kind, long command, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: a fault with no player's input behind it, in {Where}: {Fault}. The table closes.")]
    public static partial void TableFault(ILogger logger, long tableId, long roundId, string where, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: the {What} answered {Outcome}: {Detail}. Nothing is compensated on it; the table closes, and its closing line says what became of the round.")]
    public static partial void MoneyFault(ILogger logger, long tableId, long roundId, string what, string outcome, string detail);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}: player {PlayerId} at seat {Seat} has table money that no round holds (stranded by a fault). The seat is removed; an operator resolves the account.")]
    public static partial void StrandedStack(ILogger logger, long tableId, long playerId, int seat);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId} is QUARANTINED: it could be neither settled nor voided. Its holds stay held until an operator resolves it.")]
    public static partial void Quarantined(ILogger logger, long tableId, long roundId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table {TableId}, round {RoundId}: the {What} has no known outcome after {Attempts} attempt(s) ({Why}); the same request is sent again.")]
    public static partial void MoneyResent(ILogger logger, long tableId, long roundId, string what, int attempts, string why);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId} is IN DOUBT: a hold, a settlement or a void of it was sent and its outcome is not known. The table closes and voids nothing; the round stays 'playing' under its closed table until the resolver of rounds in doubt voids it or finds it settled (the worker's reaper, after its grace; or an operator's tables-void for this round).")]
    public static partial void RoundInDoubt(ILogger logger, long tableId, long roundId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The pool of round ids stopped on {Fault}: no table of this host can start a round until the host restarts (every start reads \"busy\").")]
    public static partial void RoundIdsStopped(ILogger logger, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Round ids could not be drawn ({Left} left): the database is unavailable. Tables that find none tell their owner \"busy\".")]
    public static partial void RoundIdsNotDrawn(ILogger logger, int left);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}: its loop ended on {Fault} while the table was not closed. It is removed from the directory, and the rows it kept - its seats', then its own - are handed to the registry writer: a round it left is 'playing' under a closed table and is ended by the resolver of rounds in doubt after its grace (or by an operator's tables-void for it). Its sockets are not told: their pages stay at a table that no longer answers until they leave or reload. Never normal: a table's code threw where nothing may.")]
    public static partial void LoopDied(ILogger logger, long tableId, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Player {PlayerId} cannot sit: its table stack holds {Amount}. Either a round IN DOUBT still holds it (its table closed; the resolver ends it within its grace, and this line ends by itself) or a fault stranded it: if the line goes on for that player, an operator looks at the player's last card round. Written at every tile the player taps meanwhile, hence a warning: the round in doubt has its own error line where it closed its table.")]
    public static partial void StrandedAtJoin(ILogger logger, long playerId, long amount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The registry writer: {What} ({Id}) has no answer after {Attempts} attempt(s): the database did not answer. The same statement is sent again, and what was handed over after it waits behind it.")]
    public static partial void RegistryResent(ILogger logger, string what, long id, int attempts);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The registry writer found seat row {SeatRowId} of player {PlayerId} at table {TableId} that no seat kept and no reservation covered - left by a seating whose answer was lost - and ended it.")]
    public static partial void SeatRowFound(ILogger logger, long tableId, long playerId, long seatRowId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The registry writer stopped on {Fault}: seats the tables give up from now stay open in the database, and their players stay shut out of every table, until the host restarts. Restart the host.")]
    public static partial void RegistryWriterStopped(ILogger logger, string fault);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table {TableId} closed ({Cause}); round {RoundId} ended as {Outcome}.")]
    public static partial void TableClosed(ILogger logger, long tableId, string cause, long roundId, string outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}: claimed, epoch {Epoch} (the slot's state is {State}: 0 stopped, 1 serving, 2 retiring - the thin slice serves the slot its configuration names whatever this says). Its door stays shut until its earlier epochs are swept.")]
    public static partial void SlotClaimed(ILogger logger, int slot, long epoch, int state);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot}: {What} has no answer after {Attempts} attempt(s): the database did not answer. The same statement is sent again; the slot's door stays shut.")]
    public static partial void SlotNotAnswered(ILogger logger, int slot, string what, int attempts);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot}, epoch {Epoch}: {LiveRoundsLeft} round(s) of its earlier epochs are still playing and {StacksLeft} table stack(s) of their tables are not cashed out after {Passes} pass(es) of the sweep. It sweeps again; the slot's door stays shut.")]
    public static partial void SlotNotSwept(ILogger logger, int slot, long epoch, int liveRoundsLeft, int stacksLeft, int passes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: swept in {Passes} pass(es) - {TablesClosed} table(s) closed, {RoundsVoided} round(s) voided, {RoundsQuarantined} quarantined, {SeatsEnded} seat(s) ended, {StacksCashedOut} table stack(s) cashed out.")]
    public static partial void SlotSwept(ILogger logger, int slot, long epoch, int passes, int tablesClosed, int roundsVoided, int roundsQuarantined, int seatsEnded, int stacksCashedOut);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: the door is open - this host serves its tables.")]
    public static partial void DoorOpened(ILogger logger, int slot, long epoch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The resolver of rounds in doubt: {Voided} round(s) voided and refunded, {Quarantined} quarantined, {Left} left for its next pass (a void or a quarantine that got no answer).")]
    public static partial void DoubtResolved(ILogger logger, int voided, int quarantined, int left);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: stopped - {Tables} table(s) closed, and every row they handed over is written.")]
    public static partial void TablesStopped(ILogger logger, int slot, long epoch, int tables);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table-server slot {Slot}: the host of its tables stopped on {Fault}. No table of this host is served from now; the host stops, and its next start claims the slot and sweeps what this one left.")]
    public static partial void TableHostStopped(ILogger logger, int slot, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot} is held by a process that lives (epoch {Epoch}, a heartbeat within 6 s): this host does not claim it - claiming would fence a host that plays rounds - and waits until it is free. Two processes configured for one slot, or a restart that came back before its old self was gone.")]
    public static partial void SlotHeldByAnother(ILogger logger, int slot, long epoch);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: RETIRING - no new seat; {Tables} table(s) close as their rounds end ({RetireIn} left before the rounds still running are voided).")]
    public static partial void SlotRetiring(ILogger logger, int slot, long epoch, int tables, TimeSpan retireIn);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot}, epoch {Epoch}: the retirement's limit has passed - the rounds of the {Tables} table(s) still open are voided and refunded.")]
    public static partial void SlotRetireLimit(ILogger logger, int slot, long epoch, int tables);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: STOPPED - no table left and every row written. The deploy may stop this colour.")]
    public static partial void SlotStopped(ILogger logger, int slot, long epoch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot}, epoch {Epoch}: SERVES AGAIN after it retired (switched back to) - its {Tables} table(s) still open play on, and it takes seats again.")]
    public static partial void RetiredSlotServesAgain(ILogger logger, int slot, long epoch, int tables);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table-server slot {Slot} was TAKEN by another start (found by {Where}): this host is fenced. Its {Tables} table(s) stopped where they were, voiding nothing - whoever took the slot sweeps them - and it takes no seat and never claims the slot again. Never normal: two processes configured for one slot.")]
    public static partial void SlotFenced(ILogger logger, int slot, string where, int tables);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table-server slot {Slot}, epoch {Epoch}: released - held by nobody, swept.")]
    public static partial void SlotReleased(ILogger logger, int slot, long epoch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Table-server slot {Slot}, epoch {Epoch}: not released - a round of it is still playing (left in doubt by a table). The slot stays held; its next start sweeps the round.")]
    public static partial void SlotNotReleased(ILogger logger, int slot, long epoch);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The switch of game {GameId} could not be read ({Failures} time(s) in a row): {Fault}. What the host knew of it stands for 10 s; then a game read open is closed on this host until a read answers.")]
    public static partial void SwitchNotRead(ILogger logger, int gameId, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The switch of game {GameId} has not been read for {Seconds} s ({Failures} failed read(s) in a row): it was open, and is CLOSED on this host until a read answers.")]
    public static partial void SwitchStale(ILogger logger, int gameId, long seconds, int failures);

    [LoggerMessage(Level = LogLevel.Information, Message = "The switch of game {GameId} is read again (open: {Open}); this host serves it as read.")]
    public static partial void SwitchReadAgain(ILogger logger, int gameId, bool open);

    [LoggerMessage(Level = LogLevel.Information, Message = "Table {TableId}, round {RoundId}: dealt by the admin's lever ({Goal}), one of {Candidates} deal(s) drawn; goal met: {Reached}.")]
    public static partial void DealSteered(ILogger logger, long tableId, long roundId, string goal, int candidates, bool reached);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: steering the deal by the admin's levers threw {Fault}. The round is dealt as any round is.")]
    public static partial void DealNotSteered(ILogger logger, long tableId, long roundId, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: the whole truth could not be shown to its machines: {Fault}. They play on what their own frames say.")]
    public static partial void TruthNotShown(ILogger logger, long tableId, long roundId, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: the round's snapshot for a seat that watches it could not be built: {Fault}. The seat reads the table's plain snapshot.")]
    public static partial void WatchNotShown(ILogger logger, long tableId, long roundId, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Table {TableId}, round {RoundId}: the round's record so far could not be written for the admin's live view: {Fault}. The view waits for the next ask.")]
    public static partial void RecordNotRead(ILogger logger, long tableId, long roundId, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The admin's levers over the card deals could not be read ({Failures} time(s) in a row): {Fault}. No deal is steered until they are.")]
    public static partial void LeversNotRead(ILogger logger, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The seated people's nets for the business day could not be read ({Failures} time(s) in a row): {Fault}. No round is given away until they are; the other levers stand.")]
    public static partial void GiveNotRead(ILogger logger, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The seated bots' nets for the business day could not be read ({Failures} time(s) in a row): {Fault}. No bot recovers until they are; the other levers stand.")]
    public static partial void RecoveryNotRead(ILogger logger, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "Steered round {RoundId} could not be written down after {Attempts} attempt(s): {Fault}. Its journal line is lost; a set hand it applied stays pending in the database and is spent in this host's memory only.")]
    public static partial void SteeredNotWritten(ILogger logger, long roundId, int attempts, string fault);
}
