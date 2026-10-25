using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Tables;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll tables-switch --to &lt;slot&gt; --limit &lt;seconds&gt; --by &lt;name&gt;</c>: the switch of the serving
/// table-server slot (<see cref="SlotCommands.SwitchAsync"/>; the deploy's step 2, docs/THIET-KE-P6.md §4.4) — by the deploy
/// script, or a person — with the worker's own configuration and database role, run once in its container (docker exec).
/// Prints one JSON line on stdout — no log line, no credential — and exits 0, 3 for a refusal, 4 for arguments it refuses,
/// a database it cannot reach or an answer that was lost (<see cref="SlotCommands"/>: none is a code Docker or the worker
/// itself returns).
/// </summary>
internal static class TablesSwitchCommand
{
    public const string Name = "tables-switch";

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
            return await SlotCommands.SwitchAsync(services.GetRequiredService<CardTableStore>(), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return SlotCommands.CouldNotRun;
        }
    }
}
