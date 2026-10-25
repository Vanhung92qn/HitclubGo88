using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll create-bots &lt;total&gt; &lt;starting-balance&gt;</c>: ensures there are at least
/// <c>total</c> bot players (<c>kind = 2</c>), each provisioned through the sign-up path (<see cref="IIdentityService.ProvisionBotAsync"/>) —
/// ledger accounts, a starting balance minted from coin_issuance, and a login — with names that read like real players'
/// (<see cref="BotNames"/>). It
/// counts the bots that exist and creates only the shortfall, so it is safe to run again. Prints one JSON line on stdout
/// and exits 0 when the target is met, 1 when some could not be created, 2 for arguments it refuses.
/// </summary>
internal static class CreateBotsCommand
{
    public const string Name = "create-bots";

    private const int MaxBots = 10_000;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, var countText, var balanceText]
            || !int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var target)
            || target is <= 0 or > MaxBots
            || !long.TryParse(balanceText, NumberStyles.None, CultureInfo.InvariantCulture, out var balance)
            || balance is <= 0 or > IdentityOptions.MaxSignupGrant)
        {
            await Console.Error.WriteLineAsync(
                $"usage: {Name} <total bots 1..{MaxBots}> <starting balance 1..{IdentityOptions.MaxSignupGrant}>");
            return 2;
        }

        // Each bot's starting balance, over the environment so IdentityOptions reads it for this run only.
        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IdentityOptions.SignupGrantKey] = balance.ToString(CultureInfo.InvariantCulture),
            })
            .Build();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddPlatformDatabase(configuration)
            .AddPlatformLedger()
            .AddPlatformClusterBus()
            .AddPlatformIdentity(configuration)
            .BuildServiceProvider();

        var dataSource = services.GetRequiredService<NpgsqlDataSource>();
        var identity = services.GetRequiredService<IIdentityService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var ct = timeout.Token;

        long existing;
        await using (var count = dataSource.CreateCommand("SELECT count(*) FROM identity.player WHERE kind = 2"))
        {
            existing = (long)(await count.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        var toCreate = (int)Math.Max(0, target - existing);
        var random = new Random();
        var created = 0;
        var failed = 0;
        for (var i = 0; i < toCreate; i++)
        {
            var outcome = await LifelikeNames.ProvisionAsync(identity.ProvisionBotAsync, random, ct).ConfigureAwait(false);
            if (outcome.Succeeded)
            {
                created++;
            }
            else
            {
                failed++;
                await Console.Error.WriteLineAsync($"bot {i + 1}: {outcome.Error!.Failure} - {outcome.Error.Message}").ConfigureAwait(false);
            }
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            target,
            existingBefore = existing,
            created,
            failed,
            totalNow = existing + created,
        }));
        return failed == 0 ? 0 : 1;
    }
}
