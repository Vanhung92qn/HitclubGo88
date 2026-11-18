using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll live-void --round &lt;id&gt; --by &lt;name&gt; --note &lt;why&gt;</c>: an operator's void of one live round
/// (<see cref="LiveBetStore.VoidByOperatorAsync"/>, docs/THIET-KE-LIVE.md §5.6; the owner's approval of 2026-11-12, after chan-void) — open,
/// closed or frozen, and nothing else will end it: its settlement or its refund fails every time. Every stake goes back from the round's
/// escrow, one ledger transaction keyed <c>live:operator-void:{round}</c>: run again, it does nothing twice. With the worker's own
/// configuration and database role, run once in its container (docker exec) by a person. Prints one JSON line on stdout — no log line, no
/// credential — and exits 0 once the round is voided, 3 when it is not in play (settled, voided, unknown) or its escrow does not hold its
/// stakes, 4 for arguments it refuses, a database it cannot reach, a round whose players changed while it was read, or an outcome it cannot
/// tell (run it again: the same key).
/// </summary>
internal static class LiveVoidCommand
{
    public const string Name = "live-void";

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
            var store = new LiveBetStore(
                services.GetRequiredService<NpgsqlDataSource>(), services.GetRequiredService<PostgresLedger>(), new LiveRulesCatalog(), TimeProvider.System);
            bool voided;
            try
            {
                voided = await store.VoidByOperatorAsync(asked.Round, asked.By, timeout.Token);
            }
            catch (LiveEscrowMismatchException ex)
            {
                await Console.Out.WriteLineAsync(Answer(asked, voided: false, ex.Message, null));
                return Refused;
            }

            // What the round IS now, said as it is: a run again after a void whose outcome was not known reads "voided by an operator".
            var round = await store.ReadRoundAsync(asked.Round, timeout.Token);
            if (voided)
            {
                await Console.Out.WriteLineAsync(Answer(asked, voided: true, "voided by an operator: every stake refunded (status and void reason below)", round));
                return Voided;
            }

            // Not voided: not in play — or still in play, its players changed under the read: the same command again.
            if (round is { Status: LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed or LiveBetRoundStatus.Voiding })
            {
                await Console.Out.WriteLineAsync(Answer(asked, voided: false, "the round changed while it was read: run it again", round));
                return CouldNotRun;
            }

            await Console.Out.WriteLineAsync(Answer(
                asked,
                voided: false,
                round is null ? "no such round"
                    : round.Status == LiveBetRoundStatus.Voided ? $"already refunded by its driver (void reason {round.VoidReason})"
                    : $"the round is not in play ({round.Status})",
                round));
            return Refused;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NpgsqlException or OperationCanceledException)
        {
            // No connection string, a database out of reach, or a commit whose outcome is unknown: the same command again is safe.
            await Console.Error.WriteLineAsync($"{Name} could not run (the outcome may be unknown: run it again, the same key): {ex.Message}");
            return CouldNotRun;
        }
    }

    private sealed record Asked(long Round, string By, string Note);

    private static string Answer(Asked asked, bool voided, string reason, LiveBetRoundRecord? round) =>
        JsonSerializer.Serialize(new
        {
            command = Name,
            round = asked.Round,
            voided,
            reason,
            status = round?.Status.ToString(),
            voidReason = round?.VoidReason?.ToString(),
            by = asked.By,
            note = asked.Note,
        });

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
                case "--by" when !string.IsNullOrWhiteSpace(args[i + 1]) && args[i + 1].Length <= 100:
                    by = args[i + 1].Trim();
                    break;
                case "--note" when !string.IsNullOrWhiteSpace(args[i + 1]) && args[i + 1].Length <= 500:
                    note = args[i + 1].Trim();
                    break;
                default:
                    return null;
            }
        }

        return round is { } r && by is not null && note is not null && args.Length == 6 ? new Asked(r, by, note) : null;
    }
}
