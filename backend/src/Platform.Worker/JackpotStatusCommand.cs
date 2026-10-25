using Npgsql;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll jackpot-status &lt;game id&gt;</c>: whether the game's jackpot runs (and why not), its pool, and
/// its ten newest asks, whatever came of them (docs/THIET-KE-HU.md model A — LAB ONLY; docs/VAN-HANH.md "Hũ";
/// <see cref="JackpotCommands.StatusAsync"/>). One JSON line; exit 0, 3 for a game with no pool, 4 could not run.
/// </summary>
internal static class JackpotStatusCommand
{
    public const string Name = "jackpot-status";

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
            return await JackpotCommands.StatusAsync(
                configuration, new JackpotStore(services.GetRequiredService<NpgsqlDataSource>()), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return JackpotCommands.CouldNotRun;
        }
    }
}
