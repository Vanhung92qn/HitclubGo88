using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll chan-void --round &lt;id&gt; --by &lt;name&gt; --note &lt;why&gt;</c>: an operator's void of one Chắn round
/// (<see cref="ChanRoundStore.VoidAsync"/>, docs/THIET-KE-CHAN.md §5) — one still in play that nothing will end: its moves no longer replay
/// (the rules changed under it), or its escrow's brake stopped the settlement. Every hold goes back from the round's escrow, one ledger
/// transaction keyed <c>chan:void:{round}</c>: run again, it does nothing twice. With the worker's own configuration and database role,
/// run once in its container (docker exec) by a person. Prints one JSON line on stdout — no log line, no credential — and exits 0 once
/// the round is voided, 3 when it is not in play (settled, voided, unknown) or the escrow does not hold its holds, 4 for arguments it
/// refuses, a database it cannot reach, or an outcome it cannot tell (run it again: the same key).
/// </summary>
internal static class ChanVoidCommand
{
    public const string Name = "chan-void";

    private const short GameId = 408;
    private const int Voided = 0;
    private const int Refused = 3;
    private const int CouldNotRun = 4;

    public static async Task<int> RunAsync(string[] args)
    {
        if (Parse(args[1..]) is not { } asked)
        {
            await Console.Error.WriteLineAsync($"usage: {Name} --round <id> --by <name> --note <why>");
            return CouldNotRun;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
            // No logging provider: stdout carries the answer alone.
            await using var services = new ServiceCollection()
                .AddLogging()
                .AddPlatformDatabase(configuration)
                .AddPlatformLedger()
                .AddSingleton(TimeProvider.System)
                .BuildServiceProvider();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var store = new ChanRoundStore(services.GetRequiredService<NpgsqlDataSource>(), services.GetRequiredService<PostgresLedger>(), GameId);
            bool voided;
            try
            {
                voided = await store.VoidAsync(asked.Round, timeout.Token);
            }
            catch (ChanEscrowMismatchException ex)
            {
                await Console.Out.WriteLineAsync(Answer(asked, voided: false, ex.Message));
                return Refused;
            }

            await Console.Out.WriteLineAsync(Answer(asked, voided, voided ? null : "the round is not in play"));
            return voided ? Voided : Refused;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NpgsqlException or OperationCanceledException)
        {
            // No connection string, a database out of reach, or a commit whose outcome is unknown: the same command again is safe.
            await Console.Error.WriteLineAsync($"{Name} could not run (the outcome may be unknown: run it again, the same key): {ex.Message}");
            return CouldNotRun;
        }
    }

    private sealed record Asked(long Round, string By, string Note);

    private static Asked? Parse(string[] args)
    {
        long? round = null;
        string? by = null, note = null;
        for (var i = 0; i + 1 < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--round" when long.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0:
                    round = id;
                    break;
                case "--by" when args[i + 1].Length is > 0 and <= 64:
                    by = args[i + 1];
                    break;
                case "--note" when args[i + 1].Length is > 0 and <= 500:
                    note = args[i + 1];
                    break;
                default:
                    return null;
            }
        }

        return args.Length % 2 == 0 && round is { } r && by is not null && note is not null ? new Asked(r, by, note) : null;
    }

    private static string Answer(Asked asked, bool voided, string? why) =>
        JsonSerializer.Serialize(new { command = Name, round = asked.Round, voided, by = asked.By, note = asked.Note, why });
}
