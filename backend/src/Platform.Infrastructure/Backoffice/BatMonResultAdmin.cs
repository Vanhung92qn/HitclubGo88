using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.BatMon;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A pending Bát Môn set result (chỉnh cầu): the gate each wheel stops on at the game's next close, in wheel order.</summary>
public sealed record BatMonResultOverrideRow(IReadOnlyList<int> Gates, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>
/// What four gates would do to the newest round's money, by the game's own rules (<see cref="RoundRules.Settle"/>). The X2 cells are drawn
/// at the close whatever is set (docs/cong/go88/HOP-DONG-BAT-MON.md §8.3), so the return lies between <paramref name="LeastReturned"/> — no
/// wheel's X2 cell under its ball — and <paramref name="MostReturned"/> — every one of them —; <paramref name="Returned"/> is the return
/// under the round's own X2 cells once they are drawn (a closed or settled round), null before.
/// </summary>
public sealed record BatMonPreview(
    IReadOnlyList<int> Gates, long Staked, long LeastReturned, long MostReturned, long? Returned, long LeastHouseNet, long MostHouseNet, long? HouseNet);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Bát Môn 601, connected as backoffice_app. The game host lays the pending result at the
/// CLOSE of the game's next round, after drawing its X2 cells and before a pop or auto-lose (BatMonRoundStore.CloseAsync; contract §8.3). A
/// SET replaces any pending one and never lays the jackpot's pattern — four wheels on one gate, which only a pop lays —; it is refused while
/// public sign-up is open (the lab gate, docs/TINH-NANG-CHO-PHEP.md). Clearing cancels a pending one. Every set, refusal and clear writes an
/// audit.event row in the same transaction. What four gates would do is worked out here by the game's rules on the board's money — never by
/// a copy of them. The board is read through game.batmon_admin_table (V752): this role reads no round or bet table itself.
/// </summary>
public sealed class BatMonResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = BatMonGame.GameId;

    private const string PendingSql = "SELECT result, created_by, created_at, note FROM game.batmon_result_override WHERE game_id = $1 AND status = 1";

    /// <summary>
    /// The chỉnh cầu page's board: the round numbered <paramref name="counter"/>, or the newest when null — its cells only once closed —, its
    /// money per gate, its real bettors, the last settled rounds, the pending set result, the jackpot; with what only the rules know
    /// (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(long? counter, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(counter, cancellationToken).ConfigureAwait(false);
        Decorate(board);
        return board.ToJsonString();
    }

    /// <summary>What <paramref name="gates"/> — a gate per wheel — would do to the newest round's money.</summary>
    public async Task<BatMonPreview> PreviewAsync(IReadOnlyList<int> gates, CancellationToken cancellationToken)
    {
        var outcome = Outcome.Of(Gates(gates));
        var board = await BoardAsync(null, cancellationToken).ConfigureAwait(false);
        var drawn = board["round"] is JsonObject round && round["bonus"] is JsonArray bonus ? BonusCells.OfCells(Ints(bonus)) : null;
        return PreviewOf(outcome, drawn, MoneyOf(board));
    }

    /// <summary>
    /// What the page shows beyond the rows, from the rules so that it cannot differ from them: each cell's gate and which balls stopped on
    /// their X2 cell, for the round (with what it leaves the house), every settled round and the pending result; and for each gate what the
    /// house keeps if it comes (<see cref="HouseIf"/>).
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board["round"] is JsonObject round && round["cells"] is JsonArray cells && round["bonus"] is JsonArray bonus)
        {
            var outcome = Outcome.OfCells(Ints(cells));
            var drawn = BonusCells.OfCells(Ints(bonus));
            round["gates"] = Array(outcome.Gates);
            round["bonusGates"] = Array(drawn.Gates);
            round["hits"] = Array(drawn.PositionsHit(outcome));
            var settlement = RoundRules.Settle(outcome, drawn, MoneyOf(board));
            round["staked"] = settlement.Staked;
            // A settled round is told by what it paid: the table it was paid by may be an older one (game.batmon_round.rules_version).
            var paid = (int)round["status"]! == (int)BatMonRoundStatus.Settled
                ? board["bettors"]!.AsArray().Sum(bettor => (long?)bettor!["returned"] ?? 0)
                : settlement.Paid;
            round["paid"] = paid;
            round["houseNet"] = settlement.Staked - paid;
        }

        board["houseIf"] = HouseIf(board);

        foreach (var line in board["history"]!.AsArray().Select(line => line!.AsObject()))
        {
            var outcome = Outcome.OfCells(Ints(line["cells"]!.AsArray()));
            var drawn = BonusCells.OfCells(Ints(line["bonus"]!.AsArray()));
            line["gates"] = Array(outcome.Gates);
            line["bonusGates"] = Array(drawn.Gates);
            line["hits"] = Array(drawn.PositionsHit(outcome));
        }

        if (board["pending"] is JsonObject pending)
        {
            pending["gates"] = Array(Outcome.OfCells(Ints(pending["cells"]!.AsArray())).Gates);
        }
    }

    public async Task<BatMonResultOverrideRow?> PendingAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        AddGame(command);
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets (or replaces) the gates the game's next close lays, a gate per wheel; the pending set as written. Null: refused while public
    /// sign-up is open (the lab gate) — audited, nothing set.
    /// </summary>
    public async Task<BatMonResultOverrideRow?> SetAsync(
        IReadOnlyList<int> gates, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var four = Gates(gates);
        var by = $"admin:{actorUsername}";
        var detail = string.Create(CultureInfo.InvariantCulture, $"\"gates\":[{string.Join(',', four)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "batmon.result.set.refused", Target, $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        await CancelPendingAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.batmon_result_override (game_id, result, created_by, note) VALUES ($1, $2, $3, $4)", connection, transaction))
        {
            AddGame(insert);
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
                Value = Wheels.CellsOfGates(four).Select(cell => (short)cell).ToArray(),
            });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "batmon.result.set", Target, $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        BatMonResultOverrideRow? pending;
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
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "batmon.result.clear", Target, "{}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether <paramref name="gates"/> are a gate 0..7 for each of the four wheels, not all on one gate (the jackpot's pattern).</summary>
    public static bool IsSettable(IReadOnlyList<int>? gates) =>
        gates is { Count: Wheels.Count } && gates.All(Wheels.IsGate) && !Outcome.Of(gates).IsJackpotPattern;

    /// <summary>A gate per wheel, not the jackpot's pattern; anything else is the caller's mistake.</summary>
    internal static IReadOnlyList<int> Gates(IReadOnlyList<int> gates)
    {
        ArgumentNullException.ThrowIfNull(gates);
        if (!IsSettable(gates))
        {
            throw new ArgumentOutOfRangeException(nameof(gates), "A Bát Môn result is a gate of 0 to 7 for each of the four wheels, not all four on one gate.");
        }

        return [.. gates];
    }

    /// <summary>The audit rows' target: the game, as every Bát Môn set names it (batmon.result.*).</summary>
    private static string Target => string.Create(CultureInfo.InvariantCulture, $"game:{GameId}");

    private static BatMonPreview PreviewOf(Outcome outcome, BonusCells? drawn, IReadOnlyList<PlacedBet> bets)
    {
        // No wheel's X2 cell under its ball: each X2 on the next gate round its wheel. Every one: each X2 on its wheel's gate.
        var least = RoundRules.Settle(outcome, BonusCells.Of([.. outcome.Gates.Select(gate => (gate + 1) % Wheels.Gates)]), bets);
        var most = RoundRules.Settle(outcome, BonusCells.Of(outcome.Gates), bets);
        var exact = drawn is null ? null : RoundRules.Settle(outcome, drawn, bets);
        return new BatMonPreview(
            outcome.Gates, least.Staked, least.Paid, most.Paid, exact?.Paid, least.HouseNet, most.HouseNet, exact?.HouseNet);
    }

    /// <summary>
    /// The board's round's real money: each gate's stake, cut in bets of at most what one bet takes (a return is the stake times a whole
    /// multiplier, nothing rounded, so the cut changes no sum).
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

    /// <summary>
    /// For each gate, what the round's real money leaves the house if one ball stops on it, off its X2 cell, and the three others where nobody
    /// bet: the plain measure of a gate's weight before the draw. A preview of four gates says the rest.
    /// </summary>
    private static JsonArray HouseIf(JsonObject board)
    {
        var stakes = new long[Wheels.Gates];
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            stakes[(int)gate["gate"]!] = (long)gate["stake"]!;
        }

        var staked = stakes.Sum();
        return new([.. stakes.Select((stake, gate) =>
        {
            var next = (gate + 1) % Wheels.Gates;
            var outcome = Outcome.Of([gate, next, next, next]);
            var off = BonusCells.Of([next, gate, gate, gate]);
            return (JsonNode)checked(staked - (stake * Paytable.Multiplier(gate, outcome, off)));
        })]);
    }

    private static int[] Ints(JsonArray array) => [.. array.Select(item => (int)item!)];

    private static JsonArray Array(IEnumerable<int> values) => new([.. values.Select(value => (JsonNode)value)]);

    private async Task<JsonObject> BoardAsync(long? counter, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.batmon_admin_table($1, $2)::text", connection);
        AddGame(command);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)counter ?? DBNull.Value });
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        return JsonNode.Parse(board)!.AsObject();
    }

    private static async Task<int> CancelPendingAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.batmon_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        AddGame(command);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<BatMonResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new BatMonResultOverrideRow(
            Outcome.OfCells([.. reader.GetFieldValue<short[]>(0).Select(cell => (int)cell)]).Gates,
            reader.GetString(1),
            reader.GetFieldValue<DateTimeOffset>(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3));
    }

    /// <summary>$1 the game.</summary>
    private static void AddGame(NpgsqlCommand command) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
}
