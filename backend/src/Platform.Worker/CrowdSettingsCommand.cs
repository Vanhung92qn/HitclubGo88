using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll crowd-settings show &lt;game id&gt;</c> and
/// <c>crowd-settings set &lt;game id&gt; &lt;setting&gt; &lt;value&gt; --by &lt;name&gt;</c>: the knobs of a game's crowd (P7c §14,
/// game.crowd_settings) read, or one of them changed — how many crowd names a round shows, how much the pools bet, the shape
/// of the day, the loss ceiling — which the crowd director takes from its next round. The database bounds every value: one
/// out of its bounds is refused and nothing changes. Prints one JSON line, every setting as the text <c>set</c> takes, and
/// exits 0 when done, 3 for a game without a crowd, 4 for arguments it refuses (an unknown setting, a value not of its kind or
/// out of its bounds) or a database it cannot reach.
/// </summary>
internal static class CrowdSettingsCommand
{
    public const string Name = "crowd-settings";

    private const int Done = 0;
    private const int NoCrowd = 3;
    private const int Refused = 4;

    private static readonly JsonSerializerOptions Compact = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> RunAsync(string[] args)
    {
        var set = args is [Name, "set", _, _, _, "--by", _];
        if (!(set || args is [Name, "show", _])
            || !short.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out var game)
            || game <= 0
            || set && (string.IsNullOrWhiteSpace(args[6]) || args[6].Trim().Length > 100))
        {
            await Console.Error.WriteLineAsync(
                $"usage: {Name} show <game id> | {Name} set <game id> <setting> <value> --by <name>; settings: {string.Join(", ", CrowdSettingsStore.Keys)}");
            return Refused;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var store = new CrowdSettingsStore(services.GetRequiredService<NpgsqlDataSource>());

            if (await store.ReadAsync(game, timeout.Token).ConfigureAwait(false) is not { } before)
            {
                await Console.Error.WriteLineAsync($"{Name}: game {game} has no crowd - a game gets its crowd settings from the migration that brings it")
                    .ConfigureAwait(false);
                return NoCrowd;
            }

            if (!set)
            {
                Console.WriteLine(Json(before).ToJsonString(Compact));
                return Done;
            }

            var (key, value) = (args[3], args[4]);
            try
            {
                if (!await store.SetAsync(game, key, value, args[6].Trim(), TimeProvider.System.GetUtcNow(), timeout.Token).ConfigureAwait(false))
                {
                    await Console.Error.WriteLineAsync($"{Name}: game {game} has no crowd any more; nothing was changed").ConfigureAwait(false);
                    return NoCrowd;
                }
            }
            catch (ArgumentException ex)
            {
                await Console.Error.WriteLineAsync($"{Name}: {ex.Message} Nothing was changed.").ConfigureAwait(false);
                return Refused;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                await Console.Error.WriteLineAsync($"{Name}: {key} = {value} is out of its bounds ({ex.ConstraintName}); nothing was changed")
                    .ConfigureAwait(false);
                return Refused;
            }

            var after = await store.ReadAsync(game, timeout.Token).ConfigureAwait(false);
            var line = new JsonObject
            {
                ["game"] = game,
                ["changed"] = key,
                ["before"] = CrowdSettingsStore.TextOf(before, key),
                ["after"] = after is null ? null : CrowdSettingsStore.TextOf(after, key),
                ["settings"] = after is null ? null : Json(after),
            };
            Console.WriteLine(line.ToJsonString(Compact));
            return Done;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NpgsqlException or OperationCanceledException)
        {
            // No connection string, or the database out of reach: whether a setting changed is not known.
            await Console.Error.WriteLineAsync($"{Name} could not run: {DatabaseErrors.Describe(ex)}").ConfigureAwait(false);
            return Refused;
        }
    }

    private static JsonObject Json(CrowdSettings settings)
    {
        var json = new JsonObject { ["game"] = settings.GameId };
        foreach (var key in CrowdSettingsStore.Keys)
        {
            json[key] = CrowdSettingsStore.TextOf(settings, key);
        }

        json["changed_at"] = settings.ChangedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        json["changed_by"] = settings.ChangedBy;
        return json;
    }
}
