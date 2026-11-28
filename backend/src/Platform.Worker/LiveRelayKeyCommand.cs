using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll live-relay-key add &lt;name&gt;</c> · <c>live-relay-key revoke &lt;name&gt;</c>: a relay source's keys for its
/// receiving servers (docs/THIET-KE-NGUON-LIVE-CHUNG.md §10, V552). <c>add</c> gives the name a new key and prints it — the only time it is
/// seen: the database keeps its SHA-256 alone; the receiving server puts it in its own .env (LIVE_RELAY_KEY), never in a repository or a log.
/// <c>revoke</c> ends the name's live key: its next call is answered 401. With the worker's own configuration and database role, run once
/// in its container (docker exec) by a person. Prints one JSON line on stdout — no log line — and exits 0 once done, 3 when there is
/// nothing to do (the name has a live key already · has none to revoke), 4 for arguments it refuses or a database it cannot reach.
/// </summary>
internal static class LiveRelayKeyCommand
{
    public const string Name = "live-relay-key";

    private const int Done = 0;
    private const int Nothing = 3;
    private const int CouldNotRun = 4;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null, WriteIndented = false };

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length != 3 || args[1] is not ("add" or "revoke") || !LiveRelayConsumers.IsName(args[2]))
        {
            await Console.Error.WriteLineAsync($"usage: {Name} add <name> | {Name} revoke <name> (a-z, 0-9 and '-', at most 48, a letter or digit first)");
            return CouldNotRun;
        }

        var (verb, name) = (args[1], args[2]);
        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection().AddLogging().AddPlatformDatabase(configuration).BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var consumers = new LiveRelayConsumers(services.GetRequiredService<NpgsqlDataSource>());
            if (verb == "add")
            {
                var key = await consumers.AddAsync(name, timeout.Token);
                await Console.Out.WriteLineAsync(JsonSerializer.Serialize(
                    key is null
                        ? new Dictionary<string, object?> { ["name"] = name, ["added"] = false, ["note"] = "the name has a live key: revoke it first" }
                        : new Dictionary<string, object?> { ["name"] = name, ["added"] = true, ["key"] = key },
                    Json));
                return key is null ? Nothing : Done;
            }

            var revoked = await consumers.RevokeAsync(name, timeout.Token);
            await Console.Out.WriteLineAsync(JsonSerializer.Serialize(
                new Dictionary<string, object?> { ["name"] = name, ["revoked"] = revoked }, Json));
            return revoked ? Done : Nothing;
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync($"{Name}: {ex.GetType().Name}: {ex.Message}");
            return CouldNotRun;
        }
    }
}
