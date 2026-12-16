using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Keno 2415 set result (chỉnh cầu): the twenty balls the table's next close lays, rising; the close draws the order they fall in.</summary>
public sealed record KenoTwentyOfEightyResultOverrideRow(short TableId, IReadOnlyList<int> Balls, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>
/// What twenty balls would do to the newest round's money, by the version's own rules: their total, how many are of 1..40, the gates they make win
/// (the client's <c>bet_type</c> names), what the round took and would give back, and what the house would keep.
/// </summary>
public sealed record KenoTwentyOfEightyPreview(
    IReadOnlyList<int> Balls, int Total, int LowCount, IReadOnlyList<string> Wins, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Keno 2415, connected as backoffice_app. The game host lays the table's pending twenty at the CLOSE of its
/// next round (KenoTwentyOfEightyRoundStore.CloseAsync, before auto-lose). A SET replaces any pending one; it is refused while public sign-up is open (the lab
/// gate, docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal and clear writes an audit.event row in the same transaction. What
/// twenty balls would do is worked out here by <see cref="TwentyOfEightyRules.Settle"/> on the board's money — never by a copy of the rules. Nothing of
/// Keno 415's is used. The table is the version's one so far (<see cref="TwentyOfEightyGame.TableId"/>).
/// </summary>
public sealed class KenoTwentyOfEightyResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = TwentyOfEightyGame.GameId;

    private const string PendingSql =
        "SELECT table_id, balls, created_by, created_at, note FROM game.keno_twenty_of_eighty_result_override WHERE game_id = $1 AND table_id = $2 AND status = 1";

    /// <summary>The most one bet takes, in coins: the board's gates are cut in bets no larger to be settled by the rules.</summary>
    private const long MostBet = TwentyOfEightyRules.MostStakeUnits * TwentyOfEightyRules.CoinsPerUnit;

    /// <summary>
    /// The chỉnh cầu page's board (game.keno_twenty_of_eighty_admin_table, V691): the newest round — its balls only once closed —, its money per gate,
    /// its real bettors, the last settled rounds, the pending set result; with what only the rules know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(CancellationToken cancellationToken)
    {
        var board = await BoardAsync(cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What <paramref name="balls"/> would do to the newest round's money, as its settlement would.</summary>
    public async Task<KenoTwentyOfEightyPreview> PreviewAsync(IReadOnlyList<int> balls, CancellationToken cancellationToken)
    {
        var draw = TwentyOfEightyDraw.FromOrder(Twenty(balls));
        var board = await BoardAsync(cancellationToken).ConfigureAwait(false);
        return PreviewOf(draw, MoneyOf(board));
    }

    /// <summary>
    /// The draw the house keeps the most on of <see cref="TwentyOfEightyAutoLose.Candidates"/> fair draws over the newest round's money, as auto-lose
    /// chooses (<see cref="TwentyOfEightyAutoLose.Worst"/>): the page's "Nhà lời nhất".
    /// </summary>
    public async Task<KenoTwentyOfEightyPreview> BestForTheHouseAsync(ITwentyOfEightyRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(random);
        var board = await BoardAsync(cancellationToken).ConfigureAwait(false);
        var bets = MoneyOf(board);
        return PreviewOf(TwentyOfEightyAutoLose.Worst(bets, TwentyOfEightyAutoLose.Candidates, random), bets);
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: each gate's client name and the rate the paytable
    /// takes it at now; what a closed round's balls make win and leave the house; each settled round's total, low count and winning gates.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var type = (TwentyOfEightyBetType)(short)gate["gate"]!;
            gate["wire"] = TwentyOfEightyBetTypes.WireName(type);
            gate["paytable"] = TwentyOfEightyPaytable.RateHundredths(type);
        }

        foreach (var bettor in board["bettors"]!.AsArray().Select(bettor => bettor!.AsObject()))
        {
            foreach (var gate in bettor["gates"]!.AsArray().Select(gate => gate!.AsObject()))
            {
                gate["wire"] = TwentyOfEightyBetTypes.WireName((TwentyOfEightyBetType)(short)gate["gate"]!);
            }
        }

        if (board["round"] is JsonObject round && round["balls"] is JsonArray drawn)
        {
            var preview = PreviewOf(TwentyOfEightyDraw.FromOrder(drawn.Select(ball => (int)ball!)), MoneyOf(board));
            round["total"] = preview.Total;
            round["lowCount"] = preview.LowCount;
            round["wins"] = Names(preview.Wins);
            round["houseNet"] = preview.HouseNet;
        }

        foreach (var line in board["history"]!.AsArray().Select(line => line!.AsObject()))
        {
            var outcome = TwentyOfEightyOutcome.Of(TwentyOfEightyDraw.FromOrder(line["balls"]!.AsArray().Select(ball => (int)ball!)));
            line["total"] = outcome.Total;
            line["lowCount"] = outcome.LowCount;
            line["wins"] = Names(outcome.Winners.Select(TwentyOfEightyBetTypes.WireName).ToList());
        }
    }

    public async Task<KenoTwentyOfEightyResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddTable(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the twenty balls the table's next close lays; the pending set as written. Null: refused while public sign-up is open (the lab
    /// gate) — audited, nothing set.
    /// </summary>
    public async Task<KenoTwentyOfEightyResultOverrideRow?> SetAsync(
        IReadOnlyList<int> balls, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var rising = Twenty(balls);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"table\":{TwentyOfEightyGame.TableId},\"balls\":[{string.Join(',', rising)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "keno.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.keno_twenty_of_eighty_result_override (game_id, table_id, balls, created_by, note) VALUES ($1, $2, $3, $4, $5)",
            connection,
            transaction))
        {
            AddTable(insert);
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rising.Select(ball => (short)ball).ToArray() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "keno.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        KenoTwentyOfEightyResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            AddTable(read);
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return pending ?? throw new InvalidOperationException("The set result just written is not pending.");
    }

    /// <summary>Cancels the table's pending set; whether there was one (audited only then).</summary>
    public async Task<bool> ClearAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "keno.result.clear", Target,
                string.Create(CultureInfo.InvariantCulture, $"{{\"table\":{TwentyOfEightyGame.TableId}}}"), ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="balls"/> are twenty different balls of 1..80.</summary>
    public static bool IsTwenty(IReadOnlyList<int> balls) => TwentyOfEightyDraw.TryFromOrder(balls, out _);

    /// <summary>Twenty different balls of 1..80, rising; anything else is the caller's mistake.</summary>
    internal static IReadOnlyList<int> Twenty(IReadOnlyList<int> balls)
    {
        ArgumentNullException.ThrowIfNull(balls);
        if (!IsTwenty(balls))
        {
            throw new ArgumentOutOfRangeException(nameof(balls), "A Keno 2415 result is twenty different balls of 1 to 80.");
        }

        return [.. balls.Order()];
    }

    /// <summary>The audit rows' target: the game, as every Keno set names it (keno.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    private static KenoTwentyOfEightyPreview PreviewOf(TwentyOfEightyDraw draw, IReadOnlyList<TwentyOfEightyPlacedBet> bets)
    {
        var outcome = TwentyOfEightyOutcome.Of(draw);
        var settlement = TwentyOfEightyRules.Settle(draw, bets);
        return new KenoTwentyOfEightyPreview(
            draw.Order,
            draw.Total,
            draw.LowCount,
            [.. outcome.Winners.Select(TwentyOfEightyBetTypes.WireName)],
            settlement.Staked,
            settlement.Paid,
            settlement.HouseNet);
    }

    /// <summary>
    /// The newest round's money as the board has it: each gate's stake at each rate it was taken at, cut in bets of at most what one bet takes (a
    /// return is the stake times the rate, nothing rounded, so the cut changes no sum).
    /// </summary>
    private static List<TwentyOfEightyPlacedBet> MoneyOf(JsonObject board)
    {
        var bets = new List<TwentyOfEightyPlacedBet>();
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var type = (TwentyOfEightyBetType)(short)gate["gate"]!;
            var rate = (int)gate["rate"]!;
            for (var left = (long)gate["stake"]!; left > 0; left -= MostBet)
            {
                bets.Add(new TwentyOfEightyPlacedBet(0, type, Math.Min(left, MostBet), rate));
            }
        }

        return bets;
    }

    private static JsonArray Names(IReadOnlyList<string> names) => new([.. names.Select(name => (JsonNode)name)]);

    private async Task<JsonObject> BoardAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.keno_twenty_of_eighty_admin_table($1, $2)::text", connection);
        AddTable(command);
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.keno_twenty_of_eighty_result_override SET status = 3 WHERE game_id = $1 AND table_id = $2 AND status = 1", connection, transaction);
        AddTable(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<KenoTwentyOfEightyResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new KenoTwentyOfEightyResultOverrideRow(
            reader.GetInt16(0),
            [.. reader.GetFieldValue<short[]>(1).Select(ball => (int)ball)],
            reader.GetString(2),
            reader.GetFieldValue<DateTimeOffset>(3),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4));
    }

    /// <summary>$1 the game, $2 its table.</summary>
    private static void AddTable(NpgsqlCommand command)
    {
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = TwentyOfEightyGame.TableId });
    }
}
