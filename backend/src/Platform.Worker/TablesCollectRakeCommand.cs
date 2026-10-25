using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll tables-collect-rake</c>: the collection of the pending card rake into house_rake (<see cref="SlotCommands.CollectRakeAsync"/>) — safe while tables settle — with the worker's own configuration and database role, run once in its
/// container (docker exec) by a person. Prints one JSON line on stdout — no log line, no credential — and exits 0 (collected, or nothing pending), or 4 for arguments it refuses, a database it cannot reach or an outcome it cannot tell
/// (<see cref="SlotCommands"/>: none is a code Docker or the worker itself returns).
/// </summary>
internal static class TablesCollectRakeCommand
{
    public const string Name = "tables-collect-rake";

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .AddPlatformLedger()
                .AddSingleton(TimeProvider.System)
                .AddCardTableStore()
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await SlotCommands.CollectRakeAsync(services.GetRequiredService<CardTableStore>(), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return SlotCommands.CouldNotRun;
        }
    }
}
