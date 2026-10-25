using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll tables-list</c>: every table-server slot as the database has it
/// (<see cref="SlotCommands.ListAsync"/>) — by the deploy script, or a person — with the worker's own configuration and
/// database role, run once in its container (docker exec). Prints one JSON line on stdout — no log line, no credential —
/// and exits 0, or 4 for arguments it refuses or a database it cannot reach (<see cref="SlotCommands"/>: neither is a code
/// Docker or the worker itself returns).
/// </summary>
internal static class TablesListCommand
{
    public const string Name = "tables-list";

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
            return await SlotCommands.ListAsync(services.GetRequiredService<CardTableStore>(), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return SlotCommands.CouldNotRun;
        }
    }
}
