using Npgsql;
using Platform.Infrastructure.Operations;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll e2e-mark-test-account &lt;username&gt;</c>: a <see cref="TestAccountMark"/> with the
/// worker's own configuration and database role, run by e2e/run.sh in the worker's container (docker exec) right after
/// the harness signed a player up on production (review P5.6, C-10). Prints one JSON line on stdout — no log line, no
/// credential — and exits 0 once the player is a test account (or already was), 1 for a player that does not exist or has
/// already bet, 2 for arguments it refuses.
/// </summary>
internal static class E2eMarkTestAccountCommand
{
    public const string Name = "e2e-mark-test-account";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, var username])
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <username>");
            return TestAccountMark.NotAHarnessPlayer;
        }

        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        // No logging provider: stdout carries the answer alone.
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddPlatformDatabase(configuration)
            .BuildServiceProvider();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        return await new TestAccountMark(services.GetRequiredService<NpgsqlDataSource>()).RunAsync(username, Console.Out, timeout.Token);
    }
}
