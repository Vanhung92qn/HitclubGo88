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
/// <c>dotnet Platform.Worker.dll create-crowd &lt;total&gt;</c>: ensures there are at least <c>total</c> crowd identities
/// (P7c: players of kind 3 that are no game's pool) — the names a crowd pool's chunks are shown betting under, made like the
/// bots' (<see cref="BotNames"/>). An identity is a player row and nothing else — no wallet, no money, no login
/// (<see cref="PostgresIdentityService.ProvisionCrowdIdentityAsync"/>) — so the command moves no money. It counts the identities that
/// exist and creates only the shortfall, so it is safe to run again. Prints one JSON line and exits 0 when the target is met,
/// 1 when some could not be created, 2 for arguments it refuses.
/// </summary>
internal static class CreateCrowdCommand
{
    public const string Name = "create-crowd";

    /// <summary>More names than the busiest crowd a game may show (game.crowd_settings.peak_bettors ≤ 20,000).</summary>
    private const int MaxIdentities = 50_000;

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, var countText]
            || !int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out var target)
            || target is <= 0 or > MaxIdentities)
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <total crowd identities 1..{MaxIdentities}>");
            return 2;
        }

        // The worker's own configuration: an identity gets no grant, so the sign-up grant it carries is never used.
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddPlatformDatabase(configuration)
            .AddPlatformLedger()
            .AddPlatformClusterBus()
            .AddPlatformIdentity(configuration)
            .BuildServiceProvider();

        var dataSource = services.GetRequiredService<NpgsqlDataSource>();
        // The crowd's provisioning is the Postgres service's own: no host serves it through IIdentityService.
        var identity = ActivatorUtilities.CreateInstance<PostgresIdentityService>(services);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        var ct = timeout.Token;

        long existing;
        await using (var count = dataSource.CreateCommand(
                         """
                         SELECT count(*)
                           FROM identity.player AS p
                          WHERE p.kind = 3
                            AND NOT EXISTS (SELECT FROM game.crowd_pool AS c WHERE c.player_id = p.id)
                         """))
        {
            existing = (long)(await count.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        var toCreate = (int)Math.Max(0, target - existing);
        var random = new Random();
        var created = 0;
        var failed = 0;
        for (var i = 0; i < toCreate; i++)
        {
            var outcome = await LifelikeNames.ProvisionAsync(identity.ProvisionCrowdIdentityAsync, random, ct).ConfigureAwait(false);
            if (outcome.Succeeded)
            {
                created++;
            }
            else
            {
                failed++;
                await Console.Error.WriteLineAsync($"identity {i + 1}: {outcome.Error!.Failure} - {outcome.Error.Message}").ConfigureAwait(false);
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
