using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.TamHoa;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Tam Hoa set result (chỉnh cầu): the gate, 1..3, the wheel stops on at the game's next close.</summary>
public sealed record TamHoaResultOverrideRow(int Result, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>What a gate shown would do to the newest round's real money, by the game's own rules (<see cref="RoundRules.Settle"/>).</summary>
public sealed record TamHoaPreview(int Result, long Staked, long Returned, long HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Tam Hoa 602, connected as backoffice_app — a copy of Bát Môn's (BatMonResultAdmin). The
/// game host lays the pending result at the CLOSE of the game's next round, before a pop or auto-lose (TamHoaRoundStore.CloseAsync; contract
/// §8.3), and marks the round "admin set". A SET replaces any pending one; it is refused while public sign-up is open (the lab gate,
/// docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal and clear writes an audit.event row in the same
/// transaction. What a gate would do is worked out here by the game's rules on the board's money — never by a copy of them. The board is read
/// through game.tamhoa_admin_table (V792): this role reads no round or bet table itself, and the board's own role none of a round's draw or key.
/// </summary>
public sealed class TamHoaResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = TamHoaGame.GameId;

    private const string PendingSql = "SELECT result, created_by, created_at, note FROM game.tamhoa_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board: the round numbered <paramref name="counter"/>, or the newest when null — its result only once closed —, its
    /// money per gate, its real bettors, the last settled rounds, the pending set result, the jackpot; with what only the rules know
    /// (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(long? counter, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(counter, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What the gate <paramref name="result"/> shown would do to the newest round's money.</summary>
    public async Task<TamHoaPreview> PreviewAsync(int result, CancellationToken cancellationToken)
    {
        var gate = Gate(result);
        var board = await BoardAsync(null, cancellationToken).ConfigureAwait(false);
        var settlement = RoundRules.Settle(gate, MoneyOf(board));
        return new TamHoaPreview(gate, settlement.Staked, settlement.Paid, settlement.HouseNet);
    }

    /// <summary>What the page shows beyond the rows, from the rules so that it cannot differ from them: what the round's result leaves the house.</summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board["round"] is JsonObject round && round["result"] is JsonValue result)
        {
            var settlement = RoundRules.Settle((int)result, MoneyOf(board));
            round["staked"] = settlement.Staked;
            round["paid"] = settlement.Paid;
            round["houseNet"] = settlement.HouseNet;
        }
    }

    public async Task<TamHoaResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddGame(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the gate the game's next close lays; the pending set as written. Null: refused while public sign-up is open (the lab
    /// gate) — audited, nothing set.
    /// </summary>
    public async Task<TamHoaResultOverrideRow?> SetAsync(
        int result, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var gate = Gate(result);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"result\":{gate}");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "tamhoa.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.tamhoa_result_override (game_id, result, created_by, note) VALUES ($1, $2, $3, $4)", connection, transaction))
        {
            AddGame(insert);
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "tamhoa.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        TamHoaResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            AddGame(read);
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return pending ?? throw new InvalidOperationException("The set result just written is not pending.");
    }

    /// <summary>Cancels the game's pending set; whether there was one (audited only then).</summary>
    public async Task<bool> ClearAsync(long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "tamhoa.result.clear", Target, "{}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="result"/> is a gate, 1 Ngô · 2 Thục · 3 Ngụy.</summary>
    public static bool IsSettable(int? result) => result is { } gate && Wheel.IsGate(gate);

    /// <summary>A gate; anything else is the caller's mistake.</summary>
    internal static int Gate(int result) => IsSettable(result)
        ? result
        : throw new ArgumentOutOfRangeException(nameof(result), result, "A Tam Hoa result is a gate of 1 to 3.");

    /// <summary>The audit rows' target: the game, as every Tam Hoa set names it (tamhoa.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    /// <summary>
    /// The board's round's real money: each gate's stake, cut in bets of at most what one gate takes (a return is the stake times 2.94 —
    /// whole thousands only, so nothing is rounded and the cut changes no sum).
    /// </summary>
    private static List<PlacedBet> MoneyOf(JsonObject board)
    {
        var bets = new List<PlacedBet>();
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var on = (int)gate["gate"]!;
            for (var left = (long)gate["stake"]!; left > 0; left -= BetAdmission.MostPerGate)
            {
                bets.Add(new PlacedBet(0, on, Math.Min(left, BetAdmission.MostPerGate)));
            }
        }

        return bets;
    }

    private async Task<JsonObject> BoardAsync(long? counter, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.tamhoa_admin_table($1, $2)::text", connection);
        AddGame(command);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)counter ?? DBNull.Value });
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.tamhoa_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        AddGame(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<TamHoaResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new TamHoaResultOverrideRow(
            reader.GetInt16(0),
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3));
    }

    /// <summary>$1 the game.</summary>
    private static void AddGame(NpgsqlCommand command) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
}
