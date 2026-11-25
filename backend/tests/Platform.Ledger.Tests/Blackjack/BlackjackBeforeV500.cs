using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Games.Blackjack;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Blackjack;

/// <summary>
/// How a host of the code before V500 opens a round: BlackjackRoundStore.OpenAsync as it stood at 1f0293c2, word for word — the room
/// locked, the round inserted under the lease, the opening told — and nothing names the round in its room (<c>latest_round_id</c>).
/// During a deploy such a host drives on after the migration has run, until it gives the lease up (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12).
/// </summary>
internal static class BlackjackBeforeV500
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The old open, in one transaction of its own: whether the round went in.</summary>
    public static async Task<bool> OpenAsync(TestDatabase db, BlackjackLease lease, short room, CancellationToken cancellationToken)
    {
        await using var connection = await db.App.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var opened = await OpenAsync(connection, transaction, lease, room, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return opened;
    }

    /// <summary>The old open's statements on a transaction the caller holds, and commits when it chooses.</summary>
    public static async Task<bool> OpenAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, BlackjackLease lease, short room, CancellationToken cancellationToken)
    {
        await using (var locked = new NpgsqlCommand("SELECT seq FROM game.blackjack_room WHERE game_id = $1 AND room = $2 FOR UPDATE", connection, transaction))
        {
            locked.Parameters.Add(Smallint(BlackjackWorld.GameId));
            locked.Parameters.Add(Smallint(room));
            Assert.IsType<long>(await locked.ExecuteScalarAsync(cancellationToken));
        }

        await using (var insert = new NpgsqlCommand(
            $"""
            INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at)
            SELECT $3, $4, coalesce((SELECT max(p.gn) FROM game.blackjack_round AS p WHERE p.game_id = $3), 0) + 1, rm.stake,
                   clock_timestamp() + $5 * interval '1 millisecond', clock_timestamp() + $5 * interval '1 millisecond'
              FROM game.blackjack_room AS rm
             WHERE rm.game_id = $3 AND rm.room = $4
               AND EXISTS (SELECT 1 FROM game.lease AS held
                            WHERE held.game_id = {BlackjackWorld.GameId} AND held.holder_id = $1 AND held.epoch = $2 AND held.expires_at > clock_timestamp())
               AND {GameSwitchStore.IsOpen("$3")}
               AND ($4 = {BlackjackRoundStore.AlwaysPlaying}
                    OR EXISTS (SELECT 1 FROM game.blackjack_seat AS s
                                WHERE s.game_id = $3 AND s.room = $4 AND s.left_at IS NULL
                                  AND s.last_seen_at > clock_timestamp() - $6 * interval '1 millisecond'))
               AND NOT EXISTS (SELECT 1 FROM game.blackjack_round AS o
                                WHERE o.game_id = $3 AND o.room = $4
                                  AND (o.status NOT IN ({(short)BlackjackRoundStatus.Settled}, {(short)BlackjackRoundStatus.Voided}) OR o.ends_at > clock_timestamp()))
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = lease.HolderId });
            insert.Parameters.Add(Bigint(lease.Epoch));
            insert.Parameters.Add(Smallint(BlackjackWorld.GameId));
            insert.Parameters.Add(Smallint(room));
            insert.Parameters.Add(Bigint(checked((long)BlackjackClock.Betting.TotalMilliseconds)));
            insert.Parameters.Add(Bigint(checked((long)BlackjackRoundStore.SeatKept.TotalMilliseconds)));
            if (await insert.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                return false;
            }
        }

        await using (var told = new NpgsqlCommand(
            """
            WITH next AS (UPDATE game.blackjack_room SET seq = seq + 1 WHERE game_id = $1 AND room = $2 RETURNING seq)
            INSERT INTO game.blackjack_event (game_id, room, seq, body) SELECT $1, $2, next.seq, $3 FROM next
            """,
            connection,
            transaction))
        {
            told.Parameters.Add(Smallint(BlackjackWorld.GameId));
            told.Parameters.Add(Smallint(room));
            told.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Jsonb,
                Value = JsonSerializer.Serialize(
                    new BlackjackTold(BlackjackToldKind.BettingOpened) { Milliseconds = checked((long)BlackjackClock.Betting.TotalMilliseconds) }, Json),
            });
            Assert.Equal(1, await told.ExecuteNonQueryAsync(cancellationToken));
        }

        return true;
    }

    /// <summary>The round the room names (<c>latest_round_id</c>), read as the owner.</summary>
    public static async Task<long?> LatestAsync(TestDatabase db, short room, CancellationToken cancellationToken)
    {
        await using var command = db.Admin.CreateCommand($"SELECT latest_round_id FROM game.blackjack_room WHERE game_id = {BlackjackWorld.GameId} AND room = {room}");
        return await command.ExecuteScalarAsync(cancellationToken) is long id ? id : null;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}
