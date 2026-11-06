using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum XiDachResultSetResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such table of the game.</summary>
    NoTable,
}

/// <summary>What a set came to: the set result written, when one was.</summary>
public sealed record XiDachResultSetOutcome(XiDachResultSetResult Result, long? Id = null);

/// <summary>
/// The admin panel's set result (chỉnh cầu, P8) for Xì Hoàng Gia (gid 422; docs/THIET-KE-XI-HOANG-GIA.md §18), connected as backoffice_app.
/// A set result is one table's: the dealer's hand at the end of its turn and its pair (<see cref="DealerTarget"/>, the owner's Q22), taken by
/// the table's next deal with a main stake — game.admin_set_xidach_result (V262) writes it, replacing the table's pending one. Its target is
/// checked by the game's own rules before anything is written. Refused while public sign-up is open (the lab gate). Clearing cancels a table's
/// pending one. Every set, refusal and clear writes an audit.event row in the same transaction. The board is V263's game.xidach_admin_table,
/// with each hand's and the dealer's count and kind added by the rules.
/// </summary>
public sealed class XiDachResultAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>The client's gid: Xì Hoàng Gia, the family's one version.</summary>
    public const short GameId = 422;

    /// <summary>
    /// The board (docs/THIET-KE-XI-HOANG-GIA.md §18.6): V263's game.xidach_admin_table, and, worked out here by the game's own rules (one
    /// copy of them): the count and kind of every hand and of the dealer's cards; for each settled round, what the house kept.
    /// </summary>
    public async Task<string> TableAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.xidach_admin_table($1)::text", connection);
        command.Parameters.Add(Smallint(GameId));
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.xidach_admin_table answered NULL.");
        var board = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.xidach_admin_table answered no object.");

        foreach (var table in board["tables"]?.AsArray() ?? [])
        {
            if (table!["round"] is not JsonObject round)
            {
                continue;
            }

            Describe(round, "dealer", Hand.DealerAge, "dealerTotal", "dealerLabel");
            foreach (var hand in round["hands"]?.AsArray() ?? [])
            {
                Describe(hand!.AsObject(), "cards", Hand.PlayerAge, "total", "label");
            }
        }

        foreach (var settled in board["history"]?.AsArray() ?? [])
        {
            var row = settled!.AsObject();
            Describe(row, "dealer", Hand.DealerAge, "dealerTotal", "dealerLabel");
            row["houseNet"] = (long)row["staked"]! + (long)row["extraPaid"]! - (long)row["returned"]!;
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// Sets (or replaces) a table's set result. Refused while sign-up is open (<see cref="XiDachResultSetResult.Disabled"/>) and for a table
    /// that is not the game's (<see cref="XiDachResultSetResult.NoTable"/>).
    /// </summary>
    public async Task<XiDachResultSetOutcome> SetAsync(
        long tableId, DealerTarget target, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var by = $"admin:{actorUsername}";
        var detail = Detail(tableId, target);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XiDachResultSetOutcome(XiDachResultSetResult.Disabled);
        }

        JsonElement answer;
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_xidach_result($1, $2, $3, $4, $5, $6, $7)::text", connection, transaction))
        {
            set.Parameters.Add(Smallint(GameId));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            set.Parameters.Add(Smallint((short)target.Kind));
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = target.Points is { } points ? (short)points : DBNull.Value });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = target.Pair });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var text = (string?)await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("game.admin_set_xidach_result answered NULL.");
            using var document = JsonDocument.Parse(text);
            answer = document.RootElement.Clone();
        }

        if (answer.TryGetProperty("refused", out _))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"table\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new XiDachResultSetOutcome(XiDachResultSetResult.NoTable);
        }

        var id = answer.GetProperty("id").GetInt64();
        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "xidach.result.set", $"game:{GameId}",
            $"{{{detail},\"id\":{id.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new XiDachResultSetOutcome(XiDachResultSetResult.Ok, id);
    }

    /// <summary>Cancels a table's pending set result, if any: a brake, allowed whether sign-up is open or not.</summary>
    public async Task<bool> ClearAsync(long tableId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.xidach_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE table_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = tableId });
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "xidach.result.clear", $"game:{GameId}",
                $"{{\"table\":{tableId.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>
    /// What the rules make of the cards at <paramref name="row"/>[<paramref name="key"/>] — 2 to 5 card indexes, or none yet: their count
    /// (at <paramref name="totalKey"/>) and what the client would call them (at <paramref name="labelKey"/>: Xì Bàng, Xì Dách, Ngũ Linh,
    /// Quắc, Non n, n điểm — under <paramref name="age"/> a plain hand is "non").
    /// </summary>
    private static void Describe(JsonObject row, string key, int age, string totalKey, string labelKey)
    {
        if (row[key] is not JsonArray indexes || indexes.Count < 2)
        {
            return;
        }

        var hand = Hand.Of([.. indexes.Select(index => new Card((int)index!))]);
        row[totalKey] = hand.Total;
        row[labelKey] = hand.Kind switch
        {
            HandKind.DoubleAces => "Xì Bàng",
            HandKind.Blackjack => "Xì Dách",
            HandKind.FiveCards => "Ngũ Linh",
            HandKind.Busted or HandKind.OverPoint => "Quắc",
            _ when hand.IsUnderage(age) => string.Create(CultureInfo.InvariantCulture, $"Non {hand.Total}"),
            _ => string.Create(CultureInfo.InvariantCulture, $"{hand.Total} điểm"),
        };
    }

    private static string Detail(long tableId, DealerTarget target) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"table\":{tableId},\"kind\":{(int)target.Kind},\"points\":{(target.Points is { } points ? points.ToString(CultureInfo.InvariantCulture) : "null")},\"pair\":{(target.Pair ? "true" : "false")}");

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
