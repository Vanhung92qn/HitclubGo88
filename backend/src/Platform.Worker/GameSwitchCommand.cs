using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll game-switch &lt;game id&gt; open|close --by &lt;name&gt; [--note &lt;text&gt;]</c>: the operator's
/// switch of a game (<see cref="GameCommands.SwitchAsync"/>; docs/VAN-HANH.md "Tạm dừng một game") with the worker's own
/// configuration and database role, run once in its container (docker exec) by a person. Prints one JSON line on stdout —
/// the row before and after; no log line, no credential — and exits 0 once the game is as asked (changed now, or already
/// so), 3 for a game this database does not know, 4 for arguments it refuses or a database it cannot reach
/// (<see cref="GameCommands"/>: neither is a code Docker or the worker itself returns).
/// </summary>
internal static class GameSwitchCommand
{
    public const string Name = "game-switch";

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            return await GameCommands.SwitchAsync(
                new GameSwitchStore(services.GetRequiredService<NpgsqlDataSource>()), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return GameCommands.CouldNotRun;
        }
    }
}
