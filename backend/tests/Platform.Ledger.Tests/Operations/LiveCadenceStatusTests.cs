using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// A live game's rhythm in the worker's <c>game-status</c> (docs/VAN-HANH.md, the deploy's game probe): over the newest 200 of its rounds
/// in game.live_bet_round — not one before them — the 95th percentile of how long a round waits closed for the Dealer's result, and settled
/// for the next round to open; a voided round has neither wait. A game whose rounds are not the live ones has no rhythm.
/// </summary>
public sealed class LiveCadenceStatusTests(PostgresFixture fixture)
{
    private const short Live = 305;

    private const short TaiXiu = 100;

    private static readonly DateTimeOffset Start = new(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_live_games_status_says_how_long_its_newest_rounds_wait_closed_and_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var rows = new StringBuilder();
        var closed = new List<double>();
        var settled = new List<double>();
        var opens = Start;
        long session = 0;

        // 20 rounds that waited 5,000 s each way: older than the newest 200, so no part of the rhythm.
        for (var i = 0; i < 20; i++)
        {
            opens = Settled(rows, ref session, opens, 5_000, 5_000);
        }

        // The newest 200: 198 settled rounds with their own waits, a voided one among them, and the newest, open.
        for (var i = 0; i < 198; i++)
        {
            var closedWait = 10 + (i % 30);
            var settledWait = 2 + (i % 12);
            closed.Add(closedWait);
            settled.Add(settledWait);
            opens = Settled(rows, ref session, opens, closedWait, settledWait);
            if (i == 99)
            {
                // Voided: closed, then refunded ten minutes on — no Dealer's result to have waited for, no settling to wait after.
                rows.Append(CultureInfo.InvariantCulture, $"({Live}, {++session}, 4, '{At(opens)}', '{At(opens.AddSeconds(30))}', '{At(opens.AddSeconds(32))}', '{At(opens.AddSeconds(30))}', NULL, '{At(opens.AddSeconds(630))}', 1, NULL, NULL),\n");
                opens = opens.AddSeconds(633);
            }
        }

        rows.Append(CultureInfo.InvariantCulture, $"({Live}, {++session}, 1, '{At(opens)}', '{At(opens.AddSeconds(30))}', '{At(opens.AddSeconds(32))}', NULL, NULL, NULL, NULL, NULL, NULL)");
        await InsertAsync(db, rows.ToString());
        var store = new GameSwitchStore(db.App);

        var live = (await store.ReadStatusAsync(Live, Ct))!.Cadence;
        var taiXiu = (await store.ReadStatusAsync(TaiXiu, Ct))!.Cadence;

        Assert.NotNull(live);
        Assert.Equal(198, live.Rounds);
        Assert.Equal(P95(closed), live.ClosedSeconds!.Value, 6);
        Assert.Equal(P95(settled), live.SettledSeconds!.Value, 6);
        Assert.Null(taiXiu);

        // The worker's line carries it as the probe reads it, a tenth of a second at most — and nothing for a game that is not live.
        var line = await StatusLineAsync(store, Live);
        Assert.Equal(198, line["cadence"]!["rounds"]!.GetValue<int>());
        Assert.Equal(Math.Round(P95(closed), 1), line["cadence"]!["closed_seconds"]!.GetValue<double>());
        Assert.Equal(Math.Round(P95(settled), 1), line["cadence"]!["settled_seconds"]!.GetValue<double>());
        Assert.Null((await StatusLineAsync(store, TaiXiu))["cadence"]);
    }

    /// <summary>A settled round opening at <paramref name="opens"/>; the instant the next one opens.</summary>
    private static DateTimeOffset Settled(StringBuilder rows, ref long session, DateTimeOffset opens, double closedWait, double settledWait)
    {
        var closes = opens.AddSeconds(30);
        var settles = closes.AddSeconds(closedWait);
        rows.Append(CultureInfo.InvariantCulture, $"({Live}, {++session}, 3, '{At(opens)}', '{At(closes)}', '{At(closes.AddSeconds(2))}', '{At(closes)}', '{At(settles)}', NULL, NULL, 'r', 0),\n");
        return settles.AddSeconds(settledWait);
    }

    /// <summary>The rows as the owner, without the foreign key to the Dealer's mirror (session_replication_role): the waits are what is read.</summary>
    private static async Task InsertAsync(TestDatabase db, string rows)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.live_bet_round (game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, voided_at,
                                             void_reason, result_raw, rake_bp)
            VALUES {rows}
            """, connection, transaction))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static async Task<JsonNode> StatusLineAsync(GameSwitchStore store, short game)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(store, [game.ToString(CultureInfo.InvariantCulture)], output, TextWriter.Null, Ct));
        return JsonNode.Parse(output.ToString())!;
    }

    /// <summary>PostgreSQL's percentile_cont(0.95): linear between the two values around 0.95 × (n − 1).</summary>
    private static double P95(List<double> values)
    {
        var sorted = values.Order().ToArray();
        var position = 0.95 * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    private static string At(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
