using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Outbox;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>The reconciliation job when the database is out of reach. No database needed.</summary>
public sealed class ReconciliationServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_that_cannot_reach_the_database_is_logged_as_an_error_every_interval()
    {
        // Nothing listens on port 1: every run fails to connect.
        await using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=1;Pooling=false");
        var reconciler = new LedgerReconciler(
            dataSource,
            new OutboxMonitor(dataSource),
            Options.Create(new ReconciliationOptions()),
            new RecordingLogger<LedgerReconciler>());
        var options = new ReconciliationOptions { Interval = TimeSpan.FromMilliseconds(100) };
        var log = new RecordingLogger<ReconciliationService>();

        using (var service = new ReconciliationService(reconciler, Options.Create(options), TimeProvider.System, log))
        {
            await service.StartAsync(Ct);
            await EventuallyAsync(() => log.Records.Count >= 2, "two failed runs", TimeSpan.FromSeconds(20));
            await service.StopAsync(Ct);
        }

        // Each failed run is an error carrying its cause, and the job kept going after the first one.
        Assert.All(log.Records, r => Assert.Equal(LogLevel.Error, r.Level));
        Assert.All(log.Records, r => Assert.NotNull(r.Exception));
    }
}
