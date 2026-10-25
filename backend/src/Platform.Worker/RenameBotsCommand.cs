using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll rename-bots all</c>: gives every bot (<c>kind = 2</c>) new names that read like real
/// players' (<see cref="BotNames"/>) — the owner's decision of 2026-10-13, for the bots created before it, whose names were
/// all one formula. Only bots: the database renames a player of kind 2 and nothing else (V017). Running it again renames
/// them again, so "all" is said out loud. Prints one JSON line and exits 0 when every bot was renamed, 1 when some kept
/// their names, 2 when it could not run or for arguments it refuses. Moves no money.
/// </summary>
internal static class RenameBotsCommand
{
    public const string Name = "rename-bots";

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, "all"])
        {
            await Console.Error.WriteLineAsync($"usage: {Name} all");
            return 2;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton(TimeProvider.System)
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();

            using var patience = new CancellationTokenSource(Patience);
            var report = await new BotRenamer(services.GetRequiredService<NpgsqlDataSource>())
                .RenameAllAsync(new Random(), patience.Token).ConfigureAwait(false);

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                bots = report.Bots,
                renamed = report.Renamed,
                failed = report.Failed,
                sample = report.Sample,
            }));
            return report.Failed == 0 ? 0 : 1;
        }
        catch (InvalidOperationException ex)
        {
            // No connection string, or a database setting out of range: not a worker's container.
            await Console.Error.WriteLineAsync($"rename-bots could not run: {ex.Message}").ConfigureAwait(false);
            return 2;
        }
    }
}
