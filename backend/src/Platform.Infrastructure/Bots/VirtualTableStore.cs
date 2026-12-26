using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Bots;

/// <summary>What a room's virtual table shows on one gate: its money in all, and how many guests with a name hold some of it.</summary>
public sealed record VirtualGateShown(int Gate, long Stake, int People);

/// <summary>What a room's virtual table shows now: the round, the guests in the room, their money by gate (the gates with some alone).</summary>
public sealed record VirtualTableShown(long RoundId, int People, IReadOnlyList<VirtualGateShown> Gates);

/// <summary>A room of a game with what its virtual table shows. A room is the game's own key: '' for a game of one room.</summary>
public readonly record struct VirtualRoomShown(short GameId, string Room, VirtualTableShown Shown);

/// <summary>What each room's virtual table shows (game.virtual_table_shown, V975): one row a room, for the admin pages. Shown, never money.</summary>
public interface IVirtualTableStore
{
    /// <summary>Writes every room of <paramref name="rooms"/> over, in one statement; a row of a newer round stays as it is.</summary>
    Task WriteAsync(IReadOnlyList<VirtualRoomShown> rooms, CancellationToken cancellationToken);
}

/// <summary>The rooms' rows in PostgreSQL.</summary>
public sealed class VirtualTableStore(NpgsqlDataSource dataSource) : IVirtualTableStore
{
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    public async Task WriteAsync(IReadOnlyList<VirtualRoomShown> rooms, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        if (rooms.Count == 0)
        {
            return;
        }

        // Rows in one order: two hosts writing the same rooms at once never wait on each other in a circle.
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO game.virtual_table_shown AS v (game_id, room, round_id, people, gates, told_at)
            SELECT s.game_id, s.room, s.round_id, s.people, s.gates::jsonb, now()
              FROM unnest($1::smallint[], $2::text[], $3::bigint[], $4::integer[], $5::text[]) AS s (game_id, room, round_id, people, gates)
             ORDER BY s.game_id, s.room
            ON CONFLICT (game_id, room) DO UPDATE
               SET round_id = EXCLUDED.round_id, people = EXCLUDED.people, gates = EXCLUDED.gates, told_at = EXCLUDED.told_at
             WHERE v.round_id <= EXCLUDED.round_id
            """,
            Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = rooms.Select(room => room.GameId).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = rooms.Select(room => room.Room).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rooms.Select(room => room.Shown.RoundId).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = rooms.Select(room => room.Shown.People).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = rooms.Select(room => GatesJson(room.Shown.Gates)).ToArray() });
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string GatesJson(IReadOnlyList<VirtualGateShown> gates) =>
        JsonSerializer.Serialize(gates.Select(gate => new Dictionary<string, long> { ["gate"] = gate.Gate, ["stake"] = gate.Stake, ["people"] = gate.People }));
}
