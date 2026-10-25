using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// A ledger over a load test's own runtime-role pool, wired as in a host: its outbox wake-up loop runs (so its
/// NOTIFY traffic is part of what is measured), and what the ledger and the loop log is counted. Without the loop
/// (<c>notify: false</c>) the same ledger sends no NOTIFY at all: risk P4-R2 compares the two (docs/THIET-KE-P4.md §9).
/// Dispose it before the pool: the loop must stop first.
/// </summary>
internal sealed class LoadTestLedger : IAsyncDisposable
{
    private readonly OutboxWakeUp _wakeUp;

    private LoadTestLedger(OutboxWakeUp wakeUp, PostgresLedger ledger, LedgerLogCounter<PostgresLedger> ledgerLog, LedgerLogCounter<OutboxWakeUp> wakeUpLog)
    {
        _wakeUp = wakeUp;
        Ledger = ledger;
        LedgerLog = ledgerLog;
        WakeUpLog = wakeUpLog;
    }

    public PostgresLedger Ledger { get; }

    /// <summary>What the ledger logged at or above the level asked for (deadlock retries are errors).</summary>
    public LedgerLogCounter<PostgresLedger> LedgerLog { get; }

    /// <summary>Warnings of the wake-up loop (a NOTIFY that failed).</summary>
    public LedgerLogCounter<OutboxWakeUp> WakeUpLog { get; }

    public static async Task<LoadTestLedger> StartAsync(
        NpgsqlDataSource pool,
        LogLevel ledgerLogLevel,
        CancellationToken cancellationToken,
        bool notify = true)
    {
        var wakeUpLog = new LedgerLogCounter<OutboxWakeUp>(LogLevel.Warning);
        var wakeUp = new OutboxWakeUp(pool, wakeUpLog);
        if (notify)
        {
            // Never started, the loop never reads its signals: the postings' Signal() calls only fill its one slot.
            await wakeUp.StartAsync(cancellationToken);
        }

        var ledgerLog = new LedgerLogCounter<PostgresLedger>(ledgerLogLevel);
        return new LoadTestLedger(wakeUp, new PostgresLedger(pool, wakeUp, ledgerLog), ledgerLog, wakeUpLog);
    }

    public async ValueTask DisposeAsync()
    {
        await _wakeUp.StopAsync(CancellationToken.None);
        _wakeUp.Dispose();
    }
}
