using Npgsql;
using Platform.Infrastructure.Ledger;

namespace Platform.Infrastructure.Persistence;

/// <summary>Which database failures are worth trying again later: the ledger's own rule, for callers outside it.</summary>
public static class DatabaseErrors
{
    /// <summary>
    /// A timeout, or an Npgsql failure the ledger answers "unavailable — retry with the same key" for: I/O, pool
    /// exhaustion, a lock or statement timeout, a connection lost or refused. Anything else would fail again.
    /// </summary>
    public static bool IsTransient(Exception exception) =>
        exception is TimeoutException || exception is NpgsqlException npgsql && PostgresLedger.IsTransient(npgsql);

    /// <summary>
    /// A failure in one log line, without a stack trace: the SQLSTATE and the server's message when the server answered,
    /// else the exception and what it wraps (a refused connection is an NpgsqlException around a SocketException).
    /// </summary>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            PostgresException postgres => $"{postgres.SqlState} {postgres.MessageText}",
            { InnerException: { } inner } => $"{exception.GetType().Name}: {exception.Message} ({inner.GetType().Name}: {inner.Message})",
            _ => $"{exception.GetType().Name}: {exception.Message}",
        };
    }
}
