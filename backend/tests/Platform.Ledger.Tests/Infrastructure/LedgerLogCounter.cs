using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// Counts what the component under test logs at or above a level. <c>PostgresLedger</c> logs an ERROR each time it
/// retries a deadlock, so a hammer test sees retries the caller never notices; <c>OutboxWakeUp</c> logs a WARNING
/// when a NOTIFY fails.
/// </summary>
public sealed class LedgerLogCounter<T>(LogLevel minimumLevel) : ILogger<T>
{
    private const int KeptMessages = 10;

    private readonly ConcurrentQueue<string> _firstMessages = new();
    private int _count;

    public int Count => Volatile.Read(ref _count);

    /// <summary>The first few messages, for failure reports.</summary>
    public IReadOnlyCollection<string> FirstMessages => _firstMessages.ToArray();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= minimumLevel && logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!IsEnabled(logLevel))
        {
            return;
        }

        if (Interlocked.Increment(ref _count) <= KeptMessages)
        {
            _firstMessages.Enqueue($"{logLevel}: {formatter(state, exception)}");
        }
    }
}
