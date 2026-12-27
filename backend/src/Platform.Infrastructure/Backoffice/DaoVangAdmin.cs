using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.DaoVang;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What setting an order came to.</summary>
public enum DaoVangOrderResult
{
    Ok,

    /// <summary>Public sign-up is open: the levers are off (the lab gate).</summary>
    Disabled,

    /// <summary>No such player.</summary>
    NoPlayer,
}

/// <summary>What a set came to: the order written, when one was.</summary>
public sealed record DaoVangOrderOutcome(DaoVangOrderResult Result, long? Id = null);

/// <summary>
/// The admin panel's Đào Vàng page, "Chỉnh cầu → Đào Vàng" (607; docs/cong/go88/HOP-DONG-DAO-VANG.md §11), connected as
/// backoffice_app. Đào Vàng has no round: a session is one player's alone, so the lever is one player's too — an ORDER waiting for
/// their next session ("give them k rocks of gold, then the bomb", or "let them clear the whole board"), taken by the first session
/// that fits it. Refused while public sign-up is open (the lab gate); cancelling is a brake and is never refused
/// (CLAUDE.md rule 16). Every set, refusal and cancel writes an audit.event row in the same transaction.
/// </summary>
/// <remarks>
/// The board and one session's detail are V882's read-only windows, with the paytable's factors added here — by the game's own
/// rules (one copy of them, <see cref="Paytable"/>), never by a second copy in SQL.
/// </remarks>
public sealed class DaoVangAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    public const short GameId = DaoVangGame.GameId;

    public const int MaxNoteLength = 500;

    /// <summary>The day's board (V882's game.daovang_admin_board), with what each session's gold is worth added.</summary>
    public async Task<string> BoardAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.daovang_admin_board($1)::text", connection);
        command.Parameters.Add(Date(day));
        var text = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("game.daovang_admin_board answered NULL.");
        var board = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.daovang_admin_board answered no object.");

        foreach (var node in board["sessions"]?.AsArray() ?? [])
        {
            Describe(node!.AsObject());
        }

        foreach (var node in board["open"]?.AsArray() ?? [])
        {
            Describe(node!.AsObject());
        }

        return board.ToJsonString();
    }

    /// <summary>
    /// One session whole (V882's game.daovang_admin_session), with the factor it ended at and the factor each rock of gold stood
    /// at, so the page can walk the dig. Null when there is no such session.
    /// </summary>
    public async Task<string?> SessionAsync(long id, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.daovang_admin_session($1)::text", connection);
        command.Parameters.Add(Bigint(id));
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not string text)
        {
            return null;
        }

        var session = JsonNode.Parse(text)?.AsObject() ?? throw new InvalidOperationException("game.daovang_admin_session answered no object.");
        Describe(session);
        if (session["mines"] is JsonValue mined && session["stake"] is JsonValue staked)
        {
            var mines = (int)mined;
            var stake = (long)staked;
            var steps = new JsonArray();
            for (var gold = 1; gold <= Board.GoldOf(mines); gold++)
            {
                steps.Add(new JsonObject
                {
                    ["gold"] = gold,
                    ["factor"] = Factor(mines, gold),
                    ["paid"] = Paytable.Paid(stake, mines, gold),
                });
            }

            session["ladder"] = steps;
        }

        return session.ToJsonString();
    }

    /// <summary>
    /// Sets the order waiting for a player, replacing the one that waits. <paramref name="mines"/> and <paramref name="stake"/>
    /// null: whatever the player picks. <paramref name="gold"/> null: the whole board — the bomb is never reached. Refused while
    /// sign-up is open; a player the panel does not know is <see cref="DaoVangOrderResult.NoPlayer"/>.
    /// </summary>
    public async Task<DaoVangOrderOutcome> SetAsync(
        long playerId,
        int? mines,
        long? stake,
        int? gold,
        long actorUserId,
        string actorUsername,
        string? note,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        var detail = Detail(playerId, mines, stake, gold);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "daovang.order.set.refused", $"game:{GameId}",
                $"{{{detail},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new DaoVangOrderOutcome(DaoVangOrderResult.Disabled);
        }

        // One order waits per player (uq_daovang_force_pending): the standing one steps aside for the new one, here, in one
        // transaction, so the player is never left with two or with none.
        await using (var cancel = new NpgsqlCommand(
            "UPDATE game.daovang_force SET status = 3 WHERE player_id = $1 AND status = 1", connection, transaction))
        {
            cancel.Parameters.Add(Bigint(playerId));
            await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        long id;
        try
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO game.daovang_force (game_id, player_id, mines, stake, gold, created_by, note)
                VALUES ($1, $2, $3, $4, $5, $6, $7)
                RETURNING id
                """,
                connection,
                transaction);
            insert.Parameters.Add(Smallint(GameId));
            insert.Parameters.Add(Bigint(playerId));
            insert.Parameters.Add(NullableSmallint(mines is { } count ? (short)count : null));
            insert.Parameters.Add(NullableBigint(stake));
            insert.Parameters.Add(NullableSmallint(gold is { } rocks ? (short)rocks : null));
            insert.Parameters.Add(Text(by));
            insert.Parameters.Add(NullableText(note));
            id = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new DaoVangOrderOutcome(DaoVangOrderResult.NoPlayer);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "daovang.order.set", $"game:{GameId}",
            $"{{{detail},\"id\":{id.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new DaoVangOrderOutcome(DaoVangOrderResult.Ok, id);
    }

    /// <summary>Cancels the order waiting for a player, if any: a brake, allowed whether sign-up is open or not.</summary>
    public async Task<bool> ClearAsync(long playerId, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var command = new NpgsqlCommand(
            "UPDATE game.daovang_force SET status = 3 WHERE player_id = $1 AND status = 1", connection, transaction))
        {
            command.Parameters.Add(Bigint(playerId));
            cancelled = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "daovang.order.clear", $"game:{GameId}",
                $"{{\"player\":{playerId.ToString(CultureInfo.InvariantCulture)}}}", ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>Whether an order the page asks for is one the game can hold: the board's own bounds (<see cref="Board"/>, <see cref="BetAdmission"/>).</summary>
    public static bool IsSettable(int? mines, long? stake, int? gold) =>
        (mines is null || Board.IsMineCount(mines.Value))
        && (stake is null || stake is >= BetAdmission.LeastStake and <= BetAdmission.MostStake)
        && (gold is null || (gold >= 0 && gold <= Board.GoldOf(mines ?? Board.LeastMines)));

    /// <summary>What the gold of a session is worth: the paytable's factor, and nothing at all before the first rock of gold.</summary>
    private static void Describe(JsonObject row)
    {
        if (row["mines"] is not JsonValue mined || row["gold"] is not JsonValue found)
        {
            return;
        }

        row["factor"] = Factor((int)mined, (int)found);
    }

    /// <summary>A factor as the client prints it: hundredths, two decimals. Nothing broken yet is 0.</summary>
    private static decimal Factor(int mines, int gold) =>
        gold >= 1 ? Paytable.FactorOf(mines, gold) / (decimal)Paytable.FactorScale : 0m;

    private static string Detail(long playerId, int? mines, long? stake, int? gold) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\"player\":{playerId},\"mines\":{Number(mines)},\"stake\":{Number(stake)},\"gold\":{Number(gold)}");

    private static string Number(long? value) => value is { } known ? known.ToString(CultureInfo.InvariantCulture) : "null";

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Date(DateOnly value) => new() { NpgsqlDbType = NpgsqlDbType.Date, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter NullableText(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter NullableSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter NullableBigint(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } known ? known : DBNull.Value };
}
