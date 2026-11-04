using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Roulette;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Roulette admin set-result (chỉnh cầu): the number the next close lays.</summary>
public sealed record RouletteResultOverrideRow(short GameId, int Number, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum RouletteResultSetResult
{
    Ok,
    Disabled,
}

public sealed record RouletteResultSetOutcome(RouletteResultSetResult Result, RouletteResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Roulette, connected as backoffice_app. The game host lays the pending number at the CLOSE of the next round
/// (RouletteRoundStore.CloseAsync, with precedence over auto-lose). A SET replaces any pending one; it is refused while public sign-up is open (the lab gate). Clearing cancels a pending
/// one. Every set, refusal and clear writes an audit.event row in the same transaction. Mirrors <see cref="BaccaratResultAdmin"/>.
/// </summary>
public sealed class RouletteResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, number, created_by, created_at, note FROM game.roulette_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board (game.roulette_admin_table, V192): the newest round — its number only once closed —, its gates and real bettors, the last settled numbers, the pending
    /// set result; with what only the game's rules know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.roulette_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        var decorated = JsonNode.Parse(board)!.AsObject();
        Decorate(decorated);
        return decorated.ToJsonString();
    }

    /// <summary>
    /// What the page shows beyond the rows, from the game's own rules so that it cannot differ from them: each gate's name, what each of the 37 numbers would leave the house on the real
    /// money on the table (<see cref="RoundOutcome.HouseNet"/>, as auto-lose chooses by it), and the hot and cold numbers as the client lights them.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var gates = board["gates"]!.AsArray();
        var bets = new List<PlacedBet>(gates.Count);
        foreach (var gate in gates.Select(gate => gate!.AsObject()))
        {
            var id = (int)gate["gate"]!;
            var stake = (long)gate["stake"]!;
            gate["name"] = HistoryWords.RouletteGate((short)id);
            if (stake > 0)
            {
                bets.Add(new PlacedBet(bets.Count + 1, 0, id, stake));
            }
        }

        var numbers = new JsonArray();
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            numbers.Add(new JsonObject
            {
                ["number"] = number,
                ["color"] = Wheel.ColorOf(number).ToString().ToLowerInvariant(),
                ["houseNet"] = RoundRules.Settle(bets, number).HouseNet,
            });
        }

        board["numbers"] = numbers;
        var results = board["history"]!.AsArray().Select(line => (int)line!["number"]!).ToList();
        var block = results.Count == 0 ? null : RoundStatistics.Of(results, RoundStatistics.Sizes[0]);
        board["hot"] = new JsonArray([.. (block?.Hot ?? []).Select(number => (JsonNode)number)]);
        board["cold"] = new JsonArray([.. (block?.Cold ?? []).Select(number => (JsonNode)number)]);
    }

    public async Task<RouletteResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) the number the game's next close lays. Refused while sign-up is open.</summary>
    public async Task<RouletteResultSetOutcome> SetAsync(
        short gameId, int number, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (!Wheel.IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number of the wheel is 0 to 36.");
        }

        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"number\":{number}");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "roulette.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new RouletteResultSetOutcome(RouletteResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.roulette_result_override (game_id, number, created_by, note) VALUES ($1, $2, $3, $4)",
            connection,
            transaction))
        {
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(Smallint((short)number));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "roulette.result.set", $"game:{gameId}", $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        RouletteResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new RouletteResultSetOutcome(RouletteResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "roulette.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.roulette_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<RouletteResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new RouletteResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
            await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(4));
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
