using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Cluster;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll create-crowd-pools &lt;game id&gt; &lt;starting-balance&gt;</c>: ensures a game with a crowd
/// (a row in game.crowd_settings) has its two crowd POOLS (P7c) — one per side, the players of kind 3 that bet the crowd's real
/// money — each provisioned as a bot is (<see cref="PostgresIdentityService.ProvisionCrowdPoolAsync"/>: ledger accounts, a starting
/// balance minted from coin_issuance, a login) and entered in game.crowd_pool. A side that has its pool keeps it, so it is safe
/// to run again. Prints one JSON line and exits 0 when both sides have a pool, 1 when a side could not get one, 2 for
/// arguments it refuses, 3 for a game without a crowd.
/// </summary>
internal static class CreateCrowdPoolsCommand
{
    public const string Name = "create-crowd-pools";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, var gameText, var balanceText]
            || !short.TryParse(gameText, NumberStyles.None, CultureInfo.InvariantCulture, out var game)
            || game <= 0
            || !long.TryParse(balanceText, NumberStyles.None, CultureInfo.InvariantCulture, out var balance)
            || balance is <= 0 or > IdentityOptions.MaxSignupGrant)
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <game id> <starting balance 1..{IdentityOptions.MaxSignupGrant}>");
            return 2;
        }

        // Each pool's starting balance, over the environment so IdentityOptions reads it for this run only. The crowd director
        // tops a pool up as it needs (as BotFund does the bots).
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
        // The crowd's provisioning is the Postgres service's own: no host serves it through IIdentityService.
        var identity = ActivatorUtilities.CreateInstance<PostgresIdentityService>(services);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;

        await using (var crowd = dataSource.CreateCommand("SELECT EXISTS (SELECT FROM game.crowd_settings WHERE game_id = $1)"))
        {
            crowd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
            if (!(bool)(await crowd.ExecuteScalarAsync(ct).ConfigureAwait(false))!)
            {
                await Console.Error.WriteLineAsync(
                    $"{Name}: game {game} has no crowd - a game gets its crowd settings from the migration that brings it; nothing was created")
                    .ConfigureAwait(false);
                return 3;
            }
        }

        var random = new Random();
        var pools = new List<object>();
        var failed = 0;
        foreach (var side in new short[] { 1, 2 })
        {
            if (await PoolOfAsync(dataSource, game, side, ct).ConfigureAwait(false) is { } existing)
            {
                pools.Add(new { side, playerId = existing, created = false });
                continue;
            }

            var outcome = await LifelikeNames.ProvisionAsync(identity.ProvisionCrowdPoolAsync, random, ct).ConfigureAwait(false);
            if (!outcome.Succeeded)
            {
                failed++;
                await Console.Error.WriteLineAsync($"side {side}: {outcome.Error!.Failure} - {outcome.Error.Message}").ConfigureAwait(false);
                continue;
            }

            await using var insert = dataSource.CreateCommand("INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES ($1, $2, $3)");
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = side });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = outcome.Value });
            try
            {
                await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                pools.Add(new { side, playerId = outcome.Value, created = true });
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // Another run gave the side its pool in between: the player just made holds its starting balance and is no
                // pool, and create-crowd would count it as an identity — named, for a person to see to.
                failed++;
                await Console.Error.WriteLineAsync(
                    $"side {side}: another run gave it a pool first; player {outcome.Value} was made with {balance} coins and is NO pool")
                    .ConfigureAwait(false);
            }
        }

        Console.WriteLine(JsonSerializer.Serialize(new { game, startingBalance = balance, pools, failed }));
        return failed == 0 ? 0 : 1;
    }

    private static async Task<long?> PoolOfAsync(NpgsqlDataSource dataSource, short game, short side, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT player_id FROM game.crowd_pool WHERE game_id = $1 AND side = $2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = side });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long id ? id : null;
    }
}
