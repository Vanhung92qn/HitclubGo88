using System.Globalization;
using System.Text.Json.Nodes;
using Npgsql;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// Aviator's deadline in the worker's <c>game-status</c> (docs/VAN-HANH.md, the deploy's game probe): a flight is "closed" for as long as the
/// bird flies, past the probe's floor of 30 s by design, so its round says until when its own schedule lets it stand — its ends_at, the end of
/// a full flight, fixed at the open (V200). Only while it is closed: settled, the next round is due within the floor. No other table says one:
/// a live game's closed round waits for its Dealer, held to its rhythm.
/// </summary>
public sealed class AviatorGameStatusTests(PostgresFixture fixture)
{
    private const short Live = 321;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_flight_says_its_ends_at_as_its_deadline_and_neither_its_betting_nor_its_settlement_says_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: AviatorWorld.GameId);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var store = new GameSwitchStore(db.App);
        var round = await world.OpenAsync(lease, Ct);

        // Taking bets: no deadline — an open round is never stale.
        var betting = (await store.ReadStatusAsync(AviatorWorld.GameId, Ct))!.Round!;
        Assert.Equal((round.Gn, (short)1), (betting.Sid, betting.Status));
        Assert.Null(betting.DeadlineInSeconds);

        // Flying: closed, and its deadline is its ends_at, as the database's clock has it.
        await world.LiftAsync(lease, round.Id, crashRate: 5_000, flownMs: 40_000, cancellationToken: Ct);
        var flying = (await store.ReadStatusAsync(AviatorWorld.GameId, Ct))!.Round!;
        var endsIn = await db.ScalarAsync<double>($"SELECT extract(epoch FROM ends_at - clock_timestamp())::float8 FROM game.aviator_round WHERE id = {round.Id}");
        Assert.Equal((round.Gn, (short)2), (flying.Sid, flying.Status));
        Assert.InRange(flying.AgeSeconds, 39, 45);
        Assert.NotNull(flying.DeadlineInSeconds);
        Assert.InRange(flying.DeadlineInSeconds.Value, endsIn - 2, endsIn + 2);
        Assert.True(flying.DeadlineInSeconds > 30, $"a flight 40 s in still has more than the probe's floor ahead of it (deadline {flying.DeadlineInSeconds} s)");

        // The worker's line carries it as the probe reads it, to a tenth of a second.
        var line = await StatusLineAsync(store, AviatorWorld.GameId);
        Assert.Equal("closed", (string)line["round"]!["status"]!);
        Assert.InRange(line["round"]!["deadline_in_seconds"]!.GetValue<double>(), endsIn - 2, endsIn + 2);

        // Settled: the next round is due within the floor; no deadline.
        await world.CrashAsync(lease, round.Id, Ct);
        var settled = (await store.ReadStatusAsync(AviatorWorld.GameId, Ct))!.Round!;
        Assert.Equal((short)3, settled.Status);
        Assert.Null(settled.DeadlineInSeconds);
        Assert.Null((await StatusLineAsync(store, AviatorWorld.GameId))["round"]!["deadline_in_seconds"]);
    }

    [Fact]
    public async Task A_closed_round_of_another_table_says_no_deadline_even_where_its_next_is_far()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new GameSwitchStore(db.App);
        // A live round closed 10 s ago, waiting for its Dealer: its next may open ten minutes on, and it is held to its rhythm, not that.
        await InsertLiveAsync(db, "(321, 1, 2, now() - interval '40 seconds', now() - interval '10 seconds', now() - interval '8 seconds', now() - interval '10 seconds', NULL, NULL, NULL, NULL, NULL)");

        var live = (await store.ReadStatusAsync(Live, Ct))!.Round!;
        Assert.Equal((short)2, live.Status);
        Assert.True(live.NextMayOpenInSeconds > 500);
        Assert.Null(live.DeadlineInSeconds);
        var line = await StatusLineAsync(store, Live);
        Assert.True(line["round"]!.AsObject().ContainsKey("deadline_in_seconds"));
        Assert.Null(line["round"]!["deadline_in_seconds"]);
    }

    private static async Task<JsonNode> StatusLineAsync(GameSwitchStore store, short game)
    {
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        Assert.Equal(GameCommands.Done, await GameCommands.StatusAsync(store, [game.ToString(CultureInfo.InvariantCulture)], output, TextWriter.Null, Ct));
        return JsonNode.Parse(output.ToString())!;
    }

    /// <summary>The rows as the owner, without the foreign key to the Dealer's mirror (session_replication_role): the round is what is read.</summary>
    private static async Task InsertLiveAsync(TestDatabase db, string rows)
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
}
