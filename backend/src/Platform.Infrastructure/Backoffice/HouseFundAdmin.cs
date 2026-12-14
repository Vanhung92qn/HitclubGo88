using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What asking a house fund move came to.</summary>
public enum HouseFundMoveRequestResult
{
    /// <summary>Written now, waiting for the worker; audited in the same transaction.</summary>
    Requested = 1,

    /// <summary>The same request sent again (same key, same game, amount, note and admin): the move it wrote, nothing written now.</summary>
    Replayed = 2,

    /// <summary>The game has no house fund: nothing written.</summary>
    NotFound = 3,

    /// <summary>The key names another move (CLAUDE.md rule 3): nothing written.</summary>
    Conflict = 4,
}

/// <summary>A move asked: its id, unless nothing was written for it.</summary>
public sealed record HouseFundMoveRequested(HouseFundMoveRequestResult Result, long? MoveId);

/// <summary>
/// The admin's house fund levers (V582; Tài Xỉu MD5 step M4): the page's window onto a fund (<c>game.house_fund_admin</c>) and a move
/// ASKED of the worker. The admin writes a waiting move and nothing else of one (V582's grants): the coins move only when the worker
/// carries it out (<c>HouseFundStore.MoveAsync</c>, under the locks of both accounts, which decides whether a move out may take its
/// amount). Which portal pages a fund is the endpoint's (PortalGames), never this class's.
/// </summary>
public sealed class HouseFundAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The most characters of a move's note (ck_house_fund_move_note).</summary>
    public const int MaxNoteLength = 500;

    /// <summary>The audit action of a move asked.</summary>
    public const string RequestAction = "game.fund.move.request";

    /// <summary>The fund board of <paramref name="gameId"/> as JSON, or null when the game has no fund.</summary>
    public async Task<string?> BoardAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.house_fund_admin($1)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>
    /// Asks the worker to move <paramref name="amount"/> between the house's capital and the fund of <paramref name="gameId"/> (+ fills
    /// it, − empties it), under the admin's own <paramref name="requestId"/>: the move and its audit row in ONE transaction. The same
    /// request sent again comes back <see cref="HouseFundMoveRequestResult.Replayed"/> with its move; the key with another move is a
    /// <see cref="HouseFundMoveRequestResult.Conflict"/>, never a second move nor the first one's answer.
    /// </summary>
    public async Task<HouseFundMoveRequested> RequestAsync(
        Guid requestId,
        short gameId,
        long amount,
        string note,
        long actorUserId,
        string actorUsername,
        IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(note);
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("A move is asked under a key of its own.", nameof(requestId));
        }

        if (amount == 0 || amount is > MoneyLimits.MaxAbsoluteAmount or < -MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A move is 1 to 9.007.199.254.740.991 coins either way.");
        }

        if (note.Trim().Length is 0 || note.Length > MaxNoteLength)
        {
            throw new ArgumentException("A note has 1 to 500 characters.", nameof(note));
        }

        var requestedBy = "admin:" + actorUsername;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        long? written;
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (request_id) DO NOTHING
            RETURNING id
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = requestedBy });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = note });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            try
            {
                written = await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
            {
                // game.house_fund_move_game_id_fkey: no fund for the game.
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new HouseFundMoveRequested(HouseFundMoveRequestResult.NotFound, null);
            }
        }

        if (written is not { } moveId)
        {
            // The key is taken (by a request committed before this statement, or waited for by it): the same request again, or another.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return await SameRequestAsync(requestId, gameId, amount, note, requestedBy, cancellationToken).ConfigureAwait(false);
        }

        var detail = JsonSerializer.Serialize(new { moveId, requestId, gameId, amount, note });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, RequestAction, "game:" + gameId, detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new HouseFundMoveRequested(HouseFundMoveRequestResult.Requested, moveId);
    }

    // The move that holds the key: the same request's when all it asked is the same (rule 3), a conflict otherwise. Never a default: a
    // key taken by no row it can read is a fault, not an answer (rule 20).
    private async Task<HouseFundMoveRequested> SameRequestAsync(
        Guid requestId, short gameId, long amount, string note, string requestedBy, CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand(
            "SELECT m.id, m.game_id, m.amount, m.note, m.requested_by FROM game.house_fund_move AS m WHERE m.request_id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"House fund move request {requestId}: its key is taken and no move holds it.");
        }

        var same = reader.GetInt16(1) == gameId
            && reader.GetInt64(2) == amount
            && string.Equals(reader.GetString(3), note, StringComparison.Ordinal)
            && string.Equals(reader.GetString(4), requestedBy, StringComparison.Ordinal);
        return same
            ? new HouseFundMoveRequested(HouseFundMoveRequestResult.Replayed, reader.GetInt64(0))
            : new HouseFundMoveRequested(HouseFundMoveRequestResult.Conflict, null);
    }
}
