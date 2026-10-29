namespace Platform.GameHost.CardBots;

/// <summary>What the card-game bots write. A line names players and tables by id and an exception by its type: never a card, never a message a fault carries.</summary>
internal static partial class CardBotLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: bot {Player} sat at table {Table}, seat {Seat}")]
    public static partial void Joined(ILogger logger, long player, long table, int seat);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: bot {Player} could not sit in room {Room}: {Words}")]
    public static partial void JoinRefused(ILogger logger, long player, long room, string words);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: bot {Player} left table {Table} after {Rounds} round(s)")]
    public static partial void Left(ILogger logger, long player, long table, int rounds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card bots: bot {Player} no longer sits at table {Table} ({How})")]
    public static partial void SeatEnded(ILogger logger, long player, long table, string how);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card bots: table {Table} refused what bot {Player} sent: {Words}")]
    public static partial void CommandRefused(ILogger logger, long player, long table, string words);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card bots: bot {Player} was told a frame for table {Table}, seat {Seat}, player {Named}: dropped")]
    public static partial void Misdirected(ILogger logger, long player, long table, int seat, long named);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card bots: the seat of bot {Player} at table {Table} failed ({Fault}): its binding is let go")]
    public static partial void SeatFaulted(ILogger logger, long player, long table, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card bots: the settings could not be read ({Fault}), {Failures} time(s) running: no new bot sits down")]
    public static partial void SettingsNotRead(ILogger logger, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card bots: the reserve could not be read ({Fault}), {Failures} time(s) running")]
    public static partial void ReserveNotRead(ILogger logger, int failures, string fault);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card bots: no bot of the reserve has {Least} to sit at table {Table}")]
    public static partial void NoBotWithMoney(ILogger logger, long table, long least);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: no free bot of the reserve has {Least} to sit at stake {Stake} of game {Game} ({Seats} seats): asked again in a minute")]
    public static partial void NoBotForPool(ILogger logger, int game, long stake, int seats, long least);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card bots: a look at the tables failed ({Fault})")]
    public static partial void TickFailed(ILogger logger, string fault);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: table {Table} deals its {Bots} bots a round staged for a person")]
    public static partial void Staged(ILogger logger, long table, int bots);

    [LoggerMessage(Level = LogLevel.Information, Message = "Card bots: bot {Player} holds its staged round at table {Table} for a person")]
    public static partial void Held(ILogger logger, long player, long table);
}
