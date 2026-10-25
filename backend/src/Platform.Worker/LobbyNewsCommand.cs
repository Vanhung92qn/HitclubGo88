using Npgsql;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll lobby-news publish|retract|list …</c>: the lobby's news, published, retracted or listed
/// (<see cref="LobbyCommands.NewsAsync"/>; docs/VAN-HANH.md "Thư và tin tức") with the worker's own configuration and
/// database role, run once in its container (docker exec) by a person. Prints one JSON line on stdout and exits 0 once done,
/// 3 for a news item not in view, 4 for arguments it refuses or a database it cannot reach.
/// </summary>
internal static class LobbyNewsCommand
{
    public const string Name = "lobby-news";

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
            return await LobbyCommands.NewsAsync(
                new LobbyNews(services.GetRequiredService<NpgsqlDataSource>()), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return LobbyCommands.CouldNotRun;
        }
    }
}
