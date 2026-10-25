using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll game-status &lt;game id&gt;</c>: how a game stands (<see cref="GameCommands.StatusAsync"/>)
/// — its switch, whose its lease is and for how long, its newest round — with the worker's own configuration and database
/// role, run once in its container (docker exec) by a person, or by a probe after a deploy. Prints one JSON line on stdout
/// — no log line, no credential — and exits 0, 3 for a game this database does not know, 4 for arguments it refuses or a
/// database it cannot reach (<see cref="GameCommands"/>: neither is a code Docker or the worker itself returns).
/// </summary>
internal static class GameStatusCommand
{
    public const string Name = "game-status";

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
            return await GameCommands.StatusAsync(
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
