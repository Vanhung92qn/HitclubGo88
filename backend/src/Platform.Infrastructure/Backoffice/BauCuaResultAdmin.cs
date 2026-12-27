using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.BauCua.Bonus;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A bonus cell a set lights (Bầu Cua Bonus, V956): the gate, how many of the round's dice it names (1..3), and what it pays in profit —
/// null for "drawn from the version's table at the close", as an unset round's cell is.
/// </summary>
public readonly record struct BauCuaOverrideCell(int Gate, int Dice, int? Payout);

/// <summary>A pending Bầu Cua admin set-result override (chỉnh cầu): three animals (eid 0..5), and the bonus cells it lights, if any.</summary>
public sealed record BauCuaResultOverrideRow(
    short GameId, int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note, IReadOnlyList<BauCuaOverrideCell> Cells);

public enum BauCuaResultSetResult
{
    Ok,
    Disabled,
}

public sealed record BauCuaResultSetOutcome(BauCuaResultSetResult Result, BauCuaResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Bầu Cua, connected as backoffice_app. The game host applies a pending
/// override at the CLOSE of the next round (BauCuaRoundStore.CloseAsync, with precedence over auto-lose). A SET replaces any
/// pending override; it is refused while public sign-up is open (the lab gate). Clearing cancels a pending override. Every
/// set, refusal and clear writes an audit.event row in the same transaction. Mirrors <see cref="GameResultAdmin"/>.
/// </summary>
public sealed class BauCuaResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, die1, die2, die3, created_by, created_at, note, bonus_gates, bonus_dice, bonus_payouts FROM game.baucua_result_override";

    /// <summary>
    /// The board the chỉnh-cầu page shows, as one JSON document built by the read-only V982 gate; its jackpot says whether it runs
    /// (<c>on</c>: JackpotSwitch, the setting the jackpot ask reads), so the page offers no ask the ask would refuse.
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_table($1)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (text is null || JsonNode.Parse(text) is not JsonObject board)
        {
            return text ?? "null";
        }

        if (board["jackpot"] is JsonObject jackpot)
        {
            jackpot["on"] = JackpotSwitch.Read(configuration, gameId).On;
        }

        // The version's bonus table (Bầu Cua Bonus, contract §2): the lines a cell is drawn from, so the page offers the multipliers
        // the game has and says what a blank one will be drawn from. A version without cells has no such key.
        if (gameId == BauCuaBonusGame.GameId)
        {
            var table = BauCuaBonusGame.Table;
            board["bonus"] = new JsonObject
            {
                ["cellsPerRound"] = table.CellsPerRound,
                ["totalWeight"] = table.TotalWeight,
                ["rows"] = new JsonArray([.. table.Rows.Select(row =>
                    (JsonNode)new JsonObject { ["dice"] = row.Dice, ["payout"] = row.Payout, ["weight"] = row.Weight })]),
            };
        }

        await AddLuckyNumbersAsync(connection, gameId, [board["round"], .. board["history"]?.AsArray() ?? []], cancellationToken).ConfigureAwait(false);
        return board.ToJsonString();
    }

    /// <summary>
    /// The lucky number of each round the board names (Bầu Cua Mini 4012, V913): <c>jpTicket</c> on the round's own object. The
    /// version that draws none (every other one) gets nothing — the function answers an empty map and no key is written. The
    /// operator reads the same number the players' "kết quả gần đây" popup prints, which the paid ticket block ends at.
    /// </summary>
    private static async Task AddLuckyNumbersAsync(
        NpgsqlConnection connection, short gameId, IReadOnlyList<JsonNode?> rounds, CancellationToken cancellationToken)
    {
        var byGn = new Dictionary<long, List<JsonObject>>();
        foreach (var round in rounds)
        {
            if (round is JsonObject row && row["gn"]?.GetValue<long>() is { } gn)
            {
                if (!byGn.TryGetValue(gn, out var found))
                {
                    byGn[gn] = found = [];
                }

                found.Add(row);
            }
        }

        if (byGn.Count == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_tickets($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = byGn.Keys.ToArray() });
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string text
            || JsonNode.Parse(text) is not JsonObject tickets)
        {
            return;
        }

        foreach (var (gn, ticket) in tickets)
        {
            if (long.TryParse(gn, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                && byGn.TryGetValue(number, out var rows)
                && ticket?.GetValue<int>() is { } value)
            {
                foreach (var row in rows)
                {
                    row["jpTicket"] = value;
                }
            }
        }
    }

    /// <summary>The rounds that ended since <paramref name="since"/> — the business day's start —, their money by gate and by player (V982).</summary>
    public async Task<string> DayAsync(short gameId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.baucua_admin_day($1, $2)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Round <paramref name="gn"/> as the page opens it (V982): its bettors, its pop, who set it; null when there is none.</summary>
    public async Task<string?> RoundAsync(short gameId, long gn, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        string? text;
        await using (var command = new NpgsqlCommand("SELECT game.baucua_admin_round($1, $2)::text", connection))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = gn });
            text = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }

        if (text is null || JsonNode.Parse(text) is not JsonObject round)
        {
            return text;
        }

        await AddLuckyNumbersAsync(connection, gameId, [round], cancellationToken).ConfigureAwait(false);
        return round.ToJsonString();
    }

    public async Task<BauCuaResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand($"{PendingSql} WHERE game_id = $1 AND status = 1", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the three animals the game's next close is forced to, and the bonus cells it lights with them (none for a
    /// version without cells). Refused while sign-up is open.
    /// </summary>
    public async Task<BauCuaResultSetOutcome> SetAsync(
        short gameId,
        int die1,
        int die2,
        int die3,
        IReadOnlyList<BauCuaOverrideCell> cells,
        long actorUserId,
        string actorUsername,
        string? note,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var by = $"admin:{actorUsername}";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "baucua.result.set.refused", $"game:{gameId}",
                $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3}{CellsAudit(cells)},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new BauCuaResultSetOutcome(BauCuaResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, note, bonus_gates, bonus_dice, bonus_payouts)"
            + " VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)",
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die1 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die2 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)die3 });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
                Value = cells.Count == 0 ? DBNull.Value : cells.Select(cell => (short)cell.Gate).ToArray(),
            });
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
                Value = cells.Count == 0 ? DBNull.Value : cells.Select(cell => (short)cell.Dice).ToArray(),
            });
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer,
                Value = cells.Count == 0 ? DBNull.Value : cells.Select(cell => cell.Payout).ToArray(),
            });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "baucua.result.set", $"game:{gameId}",
            $"{{\"die1\":{die1},\"die2\":{die2},\"die3\":{die3}{CellsAudit(cells)}}}", ip, cancellationToken).ConfigureAwait(false);

        BauCuaResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand($"{PendingSql} WHERE game_id = $1 AND status = 1", connection, transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new BauCuaResultSetOutcome(BauCuaResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "baucua.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.baucua_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BauCuaResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var cells = new List<BauCuaOverrideCell>();
        if (!await reader.IsDBNullAsync(7, cancellationToken).ConfigureAwait(false))
        {
            var gates = await reader.GetFieldValueAsync<short[]>(7, cancellationToken).ConfigureAwait(false);
            var dice = await reader.GetFieldValueAsync<short[]>(8, cancellationToken).ConfigureAwait(false);
            var payouts = await reader.GetFieldValueAsync<int?[]>(9, cancellationToken).ConfigureAwait(false);
            cells.AddRange(gates.Select((gate, at) => new BauCuaOverrideCell(gate, dice[at], payouts[at])));
        }

        return new BauCuaResultOverrideRow(
            reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3),
            reader.GetString(4), reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6),
            cells);
    }

    /// <summary>The cells of a set as its audit row tells them; empty text when it lights none.</summary>
    private static string CellsAudit(IReadOnlyList<BauCuaOverrideCell> cells) =>
        cells.Count == 0
            ? string.Empty
            : $",\"cells\":[{string.Join(',', cells.Select(cell => $"{{\"gate\":{cell.Gate},\"dice\":{cell.Dice},\"payout\":{(cell.Payout is { } pay ? pay.ToString(CultureInfo.InvariantCulture) : "null")}}}"))}]";
}
