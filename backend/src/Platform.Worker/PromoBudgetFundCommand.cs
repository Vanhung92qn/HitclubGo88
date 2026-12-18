using Npgsql;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll promo-budget-fund &lt;amount&gt; --key &lt;key&gt; --by &lt;name&gt; --note &lt;text&gt;</c>: coins into the
/// promotion budget the quests' rewards are paid from, or back out of it (<see cref="PromoBudgetCommands.FundAsync"/>; docs/VAN-HANH.md "Quỹ nhiệm
/// vụ"), with the worker's own configuration and database role, run once in its container (docker exec) by a person. Prints one JSON line on
/// stdout — the budget's balance after the move and its ledger transaction, nothing else — and exits 0 once the move is done (now, or before
/// under the same key), 3 refused, 4 for arguments it refuses or a database it cannot reach, 5 for a key that names another move, 6 for a
/// move not known to be done (run it again with the same key).
/// </summary>
internal static class PromoBudgetFundCommand
{
    public const string Name = "promo-budget-fund";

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
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var store = new PromoBudgetStore(
                services.GetRequiredService<NpgsqlDataSource>(),
                services.GetRequiredService<PostgresLedger>(),
                services.GetRequiredService<ILogger<PromoBudgetStore>>());
            return await PromoBudgetCommands.FundAsync(store, args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return PromoBudgetCommands.CouldNotRun;
        }
    }
}
