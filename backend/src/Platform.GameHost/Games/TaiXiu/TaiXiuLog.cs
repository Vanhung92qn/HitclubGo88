using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>The lines Tài Xỉu's requests write in their socket's log.</summary>
internal static partial class TaiXiuLog
{
    /// <summary>A request's read or write failed: one line, a Warning when the database is slow or away (as cmd 310's).</summary>
    public static void QueryFailed(ILogger logger, long command, Exception exception)
    {
        if (DatabaseWork.IsTransient(exception))
        {
            QueryUnavailable(logger, command, DatabaseWork.Describe(exception));
        }
        else
        {
            QueryError(logger, exception, command);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu cmd {Command} not served: {Reason}")]
    private static partial void QueryUnavailable(ILogger logger, long command, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Tài Xỉu cmd {Command} failed")]
    private static partial void QueryError(ILogger logger, Exception exception, long command);

    /// <summary>A session detail (1007) holds as many bets as it may: the round may have more, and the client's totals of it show short.</summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu session {Sid}: its detail holds the bound of {Bound} bets; the client's totals of that round may show short")]
    public static partial void SessionDetailAtBound(ILogger logger, long sid, int bound);

    /// <summary>
    /// A round's crowd cannot be shown as stored — a chunk whose shares are not its bet, a pool's bet without its chunk (P7c
    /// §6.2): its session detail is not shown rather than shown wrong, and someone must look.
    /// </summary>
    [LoggerMessage(Level = LogLevel.Critical, Message = "Tài Xỉu session {Sid}: the crowd cannot be shown as stored; its detail is not served")]
    public static partial void CrowdDisplayBroken(ILogger logger, Exception exception, long sid);
}
