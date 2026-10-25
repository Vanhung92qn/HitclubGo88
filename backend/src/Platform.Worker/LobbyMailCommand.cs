using Npgsql;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll lobby-mail &lt;username&gt; --by &lt;name&gt; --title &lt;text&gt; --content &lt;text&gt;</c>: one mail to
/// one player, from "Hệ thống" (<see cref="LobbyCommands.MailAsync"/>; docs/VAN-HANH.md "Thư và tin tức") with the worker's own
/// configuration and database role, run once in its container (docker exec) by a person. Prints one JSON line on stdout and
/// exits 0 once the mail is written, 3 for a username no player has, 4 for arguments it refuses or a database it cannot reach.
/// </summary>
internal static class LobbyMailCommand
{
    public const string Name = "lobby-mail";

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
            return await LobbyCommands.MailAsync(
                new LobbyMailbox(services.GetRequiredService<NpgsqlDataSource>()), args[1..], Console.Out, Console.Error, timeout.Token);
        }
        catch (InvalidOperationException ex)
        {
            // No connection string: not a worker's container.
            await Console.Error.WriteLineAsync($"{Name} could not run: {ex.Message}");
            return LobbyCommands.CouldNotRun;
        }
    }
}
