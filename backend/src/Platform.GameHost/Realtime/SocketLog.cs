namespace Platform.GameHost.Realtime;

/// <summary>
/// The lines of a socket's life, written by its connection, its session and its commands alike — always through the
/// session's logger, so every line keeps the category <c>Platform.GameHost.Realtime.SocketSession</c> whichever class
/// writes it (operators and the socket tests filter on that category).
/// </summary>
internal static partial class SocketLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Frame ignored: request type {Type}")]
    public static partial void IgnoredType(ILogger logger, long type);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Frame ignored: {Zone}/{Plugin}/cmd {Command}")]
    public static partial void IgnoredPlugin(ILogger logger, string zone, string plugin, long command);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a frame could not be decoded")]
    public static partial void Malformed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a frame is not [type, zone, ...]")]
    public static partial void NotAFrame(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a frame over 8 KB")]
    public static partial void TooBig(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: over its budget of {Budget}")]
    public static partial void OverBudget(ILogger logger, string budget);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Zone request {Zone}/{Plugin}/cmd {Command} folded into the one already waiting")]
    public static partial void ZoneRequestFolded(ILogger logger, string zone, string plugin, long command);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Zone request {Zone}/{Plugin}/cmd {Command} dropped: over its budget")]
    public static partial void ZoneRequestOverBudget(ILogger logger, string zone, string plugin, long command);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Zone request ({Zone}) dropped: the queue holds enough of them")]
    public static partial void ZoneRequestDropped(ILogger logger, string zone);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket cut off: the client did not take its close within the grace")]
    public static partial void CutOff(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a newer session of the same login took its place")]
    public static partial void Evicted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Socket session ended")]
    public static partial void Ended(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Socket dropped")]
    public static partial void Dropped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: no login before the deadline")]
    public static partial void NoLogin(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Login {LoginId} ended ({Reason}): its zones on this socket logged out")]
    public static partial void Kicked(ILogger logger, long loginId, Platform.Core.Identity.LoginEnd reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: its login ended while its work queue was full")]
    public static partial void KickClosed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A LogIn's database work failed ({Failure}); it waits and tries again until the database answers")]
    public static partial void LogInWaiting(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Debug, Message = "A LogIn's database work failed again (attempt {Attempt})")]
    public static partial void LogInRetry(ILogger logger, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "A LogIn gave up after {Attempts} attempts on a database that kept failing ({Failure}); the socket closes with 1013")]
    public static partial void LogInGaveUp(ILogger logger, int attempts, string failure);

    [LoggerMessage(Level = LogLevel.Debug, Message = "A minigame LogIn folded into the one waiting with the same signature")]
    public static partial void LogInFolded(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Socket closed: a LogIn failed for a reason that is not the database being slow")]
    public static partial void LogInFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Socket closed: handling a frame failed")]
    public static partial void HandlerFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "A lobby push ({Kind}) was not queued: the work queue is full or the socket closing")]
    public static partial void PushDropped(ILogger logger, string kind);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Room command dropped ({Why}): room {RoomId}, cmd {Command}")]
    public static partial void RoomCommandDropped(ILogger logger, string why, long roomId, long command);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a room command for room {RoomId} came on a socket that is not bound to the seat its player holds there (another tab took it over); its page reconnects and takes the seat back")]
    public static partial void SeatNotBound(ILogger logger, long roomId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Frame} for room {RoomId} not passed to the tables: over its player's budget")]
    public static partial void RoomFrameOverBudget(ILogger logger, string frame, long roomId);

    // Never a frame's body, and nothing a frame carries: a round in progress leaves no card in a log (docs/THIET-KE-P6.md §5.4).
    [LoggerMessage(Level = LogLevel.Error, Message = "{Frames} frame(s) a table told for its table {TableId}, seat {Seat}, player {PlayerId} were NOT sent: this socket is not bound by that binding, or that player is not logged in on it. Never normal: a table told a frame through the wrong watch, or a binding outlived its login.")]
    public static partial void Misdirected(ILogger logger, int frames, long tableId, int seat, long playerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A lobby LogIn could not read where its player stands with the card tables ({Failure}): it is answered without the room to go back to and without its notices")]
    public static partial void StandingUnread(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The notices a LogIn showed could not be marked shown ({Failure}): its player reads them once more at the next login")]
    public static partial void NoticesNotMarked(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Debug, Message = "A stake's tile could not read where its player stands with the card tables: answered busy (counted in realtime.standing.reads)")]
    public static partial void TileStandingUnread(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "A stake's tile of player {PlayerId} found a table stack of {Stack} and no seat: money stranded by a fault, answered with its sentence")]
    public static partial void StrandedAtTile(ILogger logger, long playerId, long stack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lobby could not read the card tables' slots and switches ({Failure}): its tiles answer busy until it can; {HeldBack} more such reads failed since the last line")]
    public static partial void ServingUnread(ILogger logger, string failure, long heldBack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lobby could not read the pools of game {GameId} ({Failure}): its table list shows the counts it read last")]
    public static partial void PoolsUnread(ILogger logger, int gameId, string failure);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The lobby could not read the open tables of game {GameId} ({Failure}): its table list shows the tables it read last")]
    public static partial void TablesUnread(ILogger logger, int gameId, string failure);

    [LoggerMessage(Level = LogLevel.Debug, Message = "LogIn held: the table server's slot {Slot} of this socket's path is not swept yet")]
    public static partial void LogInHeld(ILogger logger, int slot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: the table server's slot {Slot} of its path was not swept within the time a LogIn is held")]
    public static partial void SlotNotReady(ILogger logger, int slot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: another process holds the table server's slot {Slot} of its path")]
    public static partial void SlotElsewhere(ILogger logger, int slot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: its player's seat is at slot {SeatSlot}, not this host's slot {Slot}, and its client plays every seat on this one socket")]
    public static partial void SeatElsewhere(ILogger logger, long seatSlot, int slot);

    [LoggerMessage(Level = LogLevel.Information, Message = "Socket closed: a new seat was asked of this host's slot {Slot}, which takes none now, and its client plays every seat on this one socket")]
    public static partial void NoNewSeatHere(ILogger logger, int slot);
}
