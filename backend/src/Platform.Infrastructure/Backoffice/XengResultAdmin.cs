using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.Xeng;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// A pending Xèng admin set-result (chỉnh cầu): what the next close lays — a score, a stop's picture, LUCKY's pictures in the order they light; what it leaves out
/// is drawn as a fair round draws it (<see cref="ResultOrder"/>).
/// </summary>
public sealed record XengResultOverrideRow(
    short GameId, int? Score, int? StopSymbol, IReadOnlyList<int> LuckySymbols, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

public enum XengResultSetResult
{
    Ok,
    Disabled,
}

public sealed record XengResultSetOutcome(XengResultSetResult Result, XengResultOverrideRow? Pending);

/// <summary>
/// The admin panel's set-result (chỉnh cầu, P8) for Xèng, connected as backoffice_app. The game host lays the pending order at the CLOSE of the next round
/// (XengRoundStore.CloseAsync, with precedence over auto-lose). A SET replaces any pending one; it is refused while public sign-up is open (the lab gate). Clearing
/// cancels a pending one. Every set, refusal and clear writes an audit.event row in the same transaction. Mirrors <see cref="RouletteResultAdmin"/>.
/// </summary>
public sealed class XengResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    private const string PendingSql =
        "SELECT game_id, score, stop_symbol, lucky_symbols, created_by, created_at, note FROM game.xeng_result_override WHERE game_id = $1 AND status = 1";

    private static readonly ScoreSide[] Sides = [ScoreSide.Small, ScoreSide.Tie, ScoreSide.Big];

    /// <summary>
    /// Whether the admin may order this: what the close can lay (<see cref="ResultOrder.Of"/>: a score 1–13, a picture of the ring, LUCKY's 2 or 3 different
    /// ordinary pictures) and names something — an order of nothing is a fair round, not an order.
    /// </summary>
    public static bool IsOrder(int? score, int? stopSymbol, IReadOnlyList<int>? luckySymbols)
    {
        if (score is null && stopSymbol is null)
        {
            return false;
        }

        try
        {
            ResultOrder.Of(score, (SymbolKind?)stopSymbol, luckySymbols?.Select(pick => (SymbolKind)pick).ToList());
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// The chỉnh cầu page's board (game.xeng_admin_table, V252): the newest round — its result only once closed —, its gates and real bettors, the last settled
    /// rounds, the pending set result; with what only the game's rules know (<see cref="Decorate"/>).
    /// </summary>
    public async Task<string> TableAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xeng_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(gameId));
        var board = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The board function returned nothing.");
        var decorated = JsonNode.Parse(board)!.AsObject();
        Decorate(decorated);
        return decorated.ToJsonString();
    }

    /// <summary>
    /// What the page shows beyond the rows, from the game's own rules so that it cannot differ from them: each gate's name; for each of the ring's 19 pictures what
    /// a stop on it would leave the house on the real money on the table, with a score on each side (Xỉu, 7, Tài) — the settlement's own arithmetic
    /// (<see cref="Paytable.ReturnOf(Gate, RoundResult)"/>, as auto-lose weighs it). LUCKY's line is the best of its pictures for the house, with them: LUCKY pays at
    /// least what one of its pictures alone pays, so the most the house keeps is always on a plain picture's line, and <c>bestNet</c> is the most over every class.
    /// </summary>
    internal static void Decorate(JsonObject board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var staked = new long[Gates.Count + 1];
        long total = 0;
        foreach (var gate in board["gates"]!.AsArray().Select(gate => gate!.AsObject()))
        {
            var id = (short)(int)gate["gate"]!;
            var stake = (long)gate["stake"]!;
            gate["name"] = HistoryWords.XengGate(id);
            staked[id] = checked(staked[id] + stake);
            total = checked(total + stake);
        }

        var best = long.MinValue;
        var luckyBest = Sides.ToDictionary(side => side, _ => (Net: long.MinValue, Picks: (IReadOnlyList<SymbolKind>)[]));
        var plain = new Dictionary<(SymbolKind Stop, ScoreSide Side), long>();
        var first = new FirstChoice();
        foreach (var outcome in OutcomeClass.All)
        {
            var result = outcome.Realize(first);
            long returned = 0;
            foreach (var gate in Gates.All)
            {
                returned = checked(returned + (staked[(int)gate] * Paytable.ReturnOf(gate, result)));
            }

            var net = total - returned;
            best = Math.Max(best, net);
            if (outcome.Stop != SymbolKind.Lucky)
            {
                plain[(outcome.Stop, outcome.Side)] = net;
            }
            else if (net > luckyBest[outcome.Side].Net)
            {
                luckyBest[outcome.Side] = (net, outcome.Picks);
            }
        }

        var pictures = new JsonArray();
        foreach (var kind in Enum.GetValues<SymbolKind>())
        {
            var line = new JsonObject
            {
                ["kind"] = (int)kind,
                ["name"] = HistoryWords.XengPicture(kind),
                ["houseNet"] = new JsonArray([.. Sides.Select(side => (JsonNode)(kind == SymbolKind.Lucky ? luckyBest[side].Net : plain[(kind, side)]))]),
            };
            if (kind == SymbolKind.Lucky)
            {
                line["picks"] = new JsonArray([.. Sides.Select(side => (JsonNode)new JsonArray([.. luckyBest[side].Picks.Select(pick => (JsonNode)(int)pick)]))]);
            }

            pictures.Add(line);
        }

        board["pictures"] = pictures;
        board["bestNet"] = best;
        // The ring's 24 cells by their picture, and the 10 boxes with the multiple each prints: as the client draws them (Ring.Kinds, Paytable.BoxReturnOf).
        board["ring"] = new JsonArray([.. Ring.Kinds.Select(kind => (JsonNode)(int)kind)]);
        board["boxes"] = new JsonArray([.. Gates.All.Select(gate => (JsonNode)new JsonObject
        {
            ["gate"] = (int)gate,
            ["name"] = HistoryWords.XengGate((short)gate),
            ["rate"] = Paytable.BoxReturnOf(gate),
        })]);
    }

    public async Task<XengResultOverrideRow?> PendingAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(PendingSql, connection);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRowAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets (or replaces) what the game's next close lays. Refused while sign-up is open; an order the close could not lay throws (<see cref="IsOrder"/>).</summary>
    public async Task<XengResultSetOutcome> SetAsync(
        short gameId,
        int? score,
        int? stopSymbol,
        IReadOnlyList<int> luckySymbols,
        long actorUserId,
        string actorUsername,
        string? note,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(luckySymbols);
        if (!IsOrder(score, stopSymbol, luckySymbols))
        {
            throw new ArgumentException(
                "Not an order the close can lay: a score 1–13 and/or a picture 1–19, LUCKY's 2 or 3 different ordinary pictures with LUCKY alone.", nameof(stopSymbol));
        }

        var by = $"admin:{actorUsername}";
        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"\"score\":{Json(score)},\"stop\":{Json(stopSymbol)},\"lucky\":[{string.Join(',', luckySymbols)}]");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xeng.result.set.refused", $"game:{gameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XengResultSetOutcome(XengResultSetResult.Disabled, null);
        }

        await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, lucky_symbols, created_by, note) VALUES ($1, $2, $3, $4, $5, $6)",
            connection,
            transaction))
        {
            insert.Parameters.Add(Smallint(gameId));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = score is { } s ? (short)s : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = stopSymbol is { } k ? (short)k : DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint,
                Value = luckySymbols.Select(pick => (short)pick).ToArray(),
            });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "xeng.result.set", $"game:{gameId}", $"{{{detail}}}", ip, cancellationToken).ConfigureAwait(false);

        XengResultOverrideRow? pending;
        await using (var read = new NpgsqlCommand(PendingSql, connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            pending = await ReadRowAsync(read, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XengResultSetOutcome(XengResultSetResult.Ok, pending);
    }

    public async Task<bool> ClearAsync(short gameId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var cancelled = await CancelPendingAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "xeng.result.clear", $"game:{gameId}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    private static async Task<int> CancelPendingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "UPDATE game.xeng_result_override SET status = 3 WHERE game_id = $1 AND status = 1", connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<XengResultOverrideRow?> ReadRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new XengResultOverrideRow(
            reader.GetInt16(0),
            await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(1),
            await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(2),
            [.. reader.GetFieldValue<short[]>(3).Select(pick => (int)pick)],
            reader.GetString(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            await reader.IsDBNullAsync(6, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(6));
    }

    private static string Json(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "null";

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    /// <summary>Realizes a class with its first choices: what the house keeps depends on the class, not on which cell of a picture.</summary>
    private sealed class FirstChoice : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}
