using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Bots;

/// <summary>
/// One line of a chat room as the room's tail keeps it (docs/THIET-KE-QUAN-LY-BOT.md §7.2): who said it where — its
/// <see cref="Origin"/>, the host and that host's running number, so the same line written twice is kept once — when, and what the
/// game shows (its own JSON).
/// </summary>
public sealed record ChatTailLine(string Origin, DateTimeOffset At, JsonNode Body);

/// <summary>The last lines of the bot chat rooms (V443): one row a room, merged by every host that talks there.</summary>
public interface IChatTailStore
{
    /// <summary>The room's kept lines, oldest first; none for a room never written.</summary>
    Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken);

    /// <summary>
    /// Merges <paramref name="lines"/> into the room's kept lines: every line once (by <see cref="ChatTailLine.Origin"/>), by time,
    /// the newest <paramref name="keep"/> kept. Under the row's lock, so two hosts merging at once both land.
    /// </summary>
    Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken);
}

/// <summary>The rooms' tails in PostgreSQL.</summary>
public sealed class ChatTailStore(NpgsqlDataSource dataSource) : IChatTailStore
{
    /// <summary>The most a room keeps (the table's check).</summary>
    public const int MostKept = 100;

    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyList<ChatTailLine>> ReadAsync(short gameId, string room, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        await using var command = dataSource.CreateCommand("SELECT t.lines FROM game.bot_chat_tail AS t WHERE t.game_id = $1 AND t.room = $2", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = room });
        var json = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        return json is null ? [] : Parse(json);
    }

    public async Task MergeAsync(short gameId, string room, IReadOnlyList<ChatTailLine> lines, int keep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keep);
        keep = Math.Min(keep, MostKept);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // The room's row, made empty if new, then held: the next merge of the room — another host's — waits for this one.
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.bot_chat_tail (game_id, room, lines, written_at) VALUES ($1, $2, '[]'::jsonb, now()) ON CONFLICT (game_id, room) DO NOTHING",
            connection, transaction) { CommandTimeout = (int)Quick.TotalSeconds })
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = room });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        string kept;
        await using (var select = new NpgsqlCommand(
            "SELECT t.lines FROM game.bot_chat_tail AS t WHERE t.game_id = $1 AND t.room = $2 FOR UPDATE", connection, transaction)
            { CommandTimeout = (int)Quick.TotalSeconds })
        {
            select.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            select.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = room });
            kept = (string)(await select.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var merged = Merge(Parse(kept), lines, keep);
        await using (var update = new NpgsqlCommand(
            "UPDATE game.bot_chat_tail SET lines = $3, written_at = now() WHERE game_id = $1 AND room = $2", connection, transaction)
            { CommandTimeout = (int)Quick.TotalSeconds })
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = room });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = Write(merged) });
            await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Every line once (by origin, the newest copy), by time then origin, the newest <paramref name="keep"/>.</summary>
    public static List<ChatTailLine> Merge(IEnumerable<ChatTailLine> kept, IEnumerable<ChatTailLine> lines, int keep)
    {
        var byOrigin = new Dictionary<string, ChatTailLine>(StringComparer.Ordinal);
        foreach (var line in kept.Concat(lines))
        {
            byOrigin[line.Origin] = line;
        }

        var ordered = byOrigin.Values.OrderBy(line => line.At).ThenBy(line => line.Origin, StringComparer.Ordinal).ToList();
        return ordered.Count <= keep ? ordered : ordered.GetRange(ordered.Count - keep, keep);
    }

    private static List<ChatTailLine> Parse(string json)
    {
        var lines = new List<ChatTailLine>();
        if (JsonNode.Parse(json) is not JsonArray array)
        {
            return lines;
        }

        foreach (var item in array)
        {
            if (item is JsonObject line && line["o"]?.GetValue<string>() is { } origin && line["t"]?.GetValue<long>() is { } at && line["b"] is { } body)
            {
                lines.Add(new ChatTailLine(origin, DateTimeOffset.FromUnixTimeMilliseconds(at), body.DeepClone()));
            }
        }

        return lines;
    }

    private static string Write(IEnumerable<ChatTailLine> lines)
    {
        var array = new JsonArray();
        foreach (var line in lines)
        {
            array.Add(new JsonObject { ["o"] = line.Origin, ["t"] = line.At.ToUnixTimeMilliseconds(), ["b"] = line.Body.DeepClone() });
        }

        return array.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }
}
