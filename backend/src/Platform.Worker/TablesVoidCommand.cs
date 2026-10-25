using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll tables-void --round &lt;id&gt; --by &lt;name&gt; --note &lt;why&gt;</c>: an operator's void of one round (<see cref="SlotCommands.VoidAsync"/>) — a quarantined round, or one in doubt, or one whose host's slot was taken since — with the worker's own configuration and database role, run once in its
/// container (docker exec) by a person. Prints one JSON line on stdout — no log line, no credential — and exits 0, 3 for a refusal (with why), 4 for arguments it refuses, a database it cannot reach or an outcome it cannot tell
/// (<see cref="SlotCommands"/>: none is a code Docker or the worker itself returns).
/// </summary>
internal static class TablesVoidCommand
{
    public const string Name = "tables-void";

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
            return await SlotCommands.VoidAsync(services.GetRequiredService<CardTableStore>(), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return SlotCommands.CouldNotRun;
        }
    }
}
