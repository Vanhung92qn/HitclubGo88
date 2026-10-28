using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll create-bots &lt;total&gt; &lt;starting-balance&gt;</c>, or
/// <c>create-bots &lt;total&gt; &lt;least&gt; &lt;most&gt;</c>: ensures there are at least <c>total</c> bot players
/// (<c>kind = 2</c>), each provisioned through the sign-up path (<see cref="PostgresIdentityService.ProvisionBotAsync(string, string, long, CancellationToken)"/>) —
/// ledger accounts, a starting balance minted from coin_issuance, and a login — with names that read like real players'
/// (<see cref="BotNames"/>). With two sums each bot's starting balance is drawn between them (<see cref="BotGrants.Spread"/>):
/// the card-game bots' reserve, whose wallets must not all hold the same sum (docs/THIET-KE-BOT-GAME-BAI.md §4.4). It
/// counts the bots that exist and creates only the shortfall, so it is safe to run again. Prints one JSON line on stdout
/// and exits 0 when the target is met, 1 when some could not be created, 2 for arguments it refuses.
/// </summary>
internal static class CreateBotsCommand
{
    public const string Name = "create-bots";

    private const int MaxBots = 10_000;

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryRead(args, out var target, out var least, out var most))
        {
            await Console.Error.WriteLineAsync(
                $"usage: {Name} <total bots 1..{MaxBots}> <starting balance 1..{IdentityOptions.MaxSignupGrant}>"
                + $" | {Name} <total bots> <least> <most>");
            return 2;
        }

        // A sign-up grant the options accept: a bot's own grant is passed with it, never read from them.
        var configuration = new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IdentityOptions.SignupGrantKey] = least.ToString(CultureInfo.InvariantCulture),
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
        var identity = ActivatorUtilities.CreateInstance<PostgresIdentityService>(services);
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
        var minted = 0L;
        for (var i = 0; i < toCreate; i++)
        {
            var grant = least == most ? least : BotGrants.Spread(least, most);
            var outcome = await LifelikeNames.ProvisionAsync(
                (username, display, token) => identity.ProvisionBotAsync(username, display, grant, token), random, ct).ConfigureAwait(false);
            if (outcome.Succeeded)
            {
                created++;
                minted += grant;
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
            least,
            most,
            minted,
        }));
        return failed == 0 ? 0 : 1;
    }

    /// <summary>The total, and the sums each grant lies between: one sum is both.</summary>
    private static bool TryRead(string[] args, out int target, out long least, out long most)
    {
        (target, least, most) = (0, 0, 0);
        string countText, leastText, mostText;
        switch (args)
        {
            case [Name, var count, var balance]:
                (countText, leastText, mostText) = (count, balance, balance);
                break;
            case [Name, var count, var low, var high]:
                (countText, leastText, mostText) = (count, low, high);
                break;
            default:
                return false;
        }

        return int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out target)
            && target is > 0 and <= MaxBots
            && long.TryParse(leastText, NumberStyles.None, CultureInfo.InvariantCulture, out least)
            && long.TryParse(mostText, NumberStyles.None, CultureInfo.InvariantCulture, out most)
            && least is > 0 and <= IdentityOptions.MaxSignupGrant
            && most >= least
            && most <= IdentityOptions.MaxSignupGrant;
    }
}
