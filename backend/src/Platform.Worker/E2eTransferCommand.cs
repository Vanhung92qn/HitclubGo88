using System.Globalization;
using System.Text.Json;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Operations;
using Platform.Infrastructure.Persistence;

namespace Platform.Worker;

/// <summary>
/// <c>dotnet Platform.Worker.dll e2e-transfer &lt;username&gt; to-safe|to-main &lt;amount&gt; &lt;key&gt;</c>: a
/// <see cref="HarnessTransfer"/> with the worker's own configuration and database role, run by e2e/run.sh in the worker's
/// container (docker exec). Prints one JSON line on stdout — no log line, no credential — and exits 0 once the transfer is
/// applied (or already was, under that key), 1 for a player that does not exist, 2 for arguments it refuses.
/// </summary>
internal static class E2eTransferCommand
{
    public const string Name = "e2e-transfer";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args is not [Name, var username, var to, var amountText, var key]
            || DirectionOf(to) is not { } direction
            || !long.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            await Console.Error.WriteLineAsync($"usage: {Name} <username> to-safe|to-main <amount> <key>");
            return 2;
        }

        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        // No logging provider: stdout carries the answer alone.
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddPlatformDatabase(configuration)
            .AddPlatformLedger()
            .BuildServiceProvider();
        var transfer = new HarnessTransfer(
            services.GetRequiredService<NpgsqlDataSource>(), services.GetRequiredService<PostgresLedger>(), TimeProvider.System);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var startedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        HarnessTransferResult? moved;
        try
        {
            moved = await transfer.MoveAsync(username, direction, amount, key, timeout.Token);
        }
        catch (ArgumentException ex)
        {
            Write(new { ok = false, error = ex.Message });
            return 2;
        }

        if (moved is null)
        {
            Write(new { ok = false, error = "no such player" });
            return 1;
        }

        Write(new
        {
            ok = true,
            transactionId = moved.Posting.TransactionId,
            applied = moved.Posting.Status == PostingStatus.Applied,
            // Epoch milliseconds, the host's clock: before the posting began (a cold process: most of the way to the commit
            // is its own start-up), once its transaction committed, and once the relay was woken.
            startedAtMs,
            committedAtMs = moved.CommittedAt.ToUnixTimeMilliseconds(),
            doneAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        return 0;
    }

    private static HarnessTransferDirection? DirectionOf(string to) => to switch
    {
        "to-safe" => HarnessTransferDirection.ToSafe,
        "to-main" => HarnessTransferDirection.ToMain,
        _ => null,
    };

    private static void Write(object answer) => Console.WriteLine(JsonSerializer.Serialize(answer));
}
