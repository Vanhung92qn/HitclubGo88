using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using LiveSevenGate = Games.XocDia.LiveSevenGates.XocDiaLiveSevenGate;
using TaiXiuRules = Games.TaiXiu.LiveBigSmall.TaiXiuLiveBigSmallRules;
using XocDiaRules = Games.XocDia.LiveSevenGates.XocDiaLiveSevenGatesRules;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// The jackpot of the HITCLUB tables that Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 are played on (docs/THIET-KE-HU.md §13.10, V812): its number
/// as last told with a round, and the pops the source's own history tells. The gate and the amount of a pop are the source's word alone —
/// never read out of the round's dice or coins.
/// </summary>
public sealed class LiveSourceJackpotStore(NpgsqlDataSource dataSource)
{
    private const string PoolSql = "SELECT game.live_source_pool($1)";

    /// <summary>
    /// The source's jackpot now, or null while the source tells none: the table then keeps the portal's own (V812's <c>game.live_source_pool</c>,
    /// which says how far back it looks).
    /// </summary>
    public async Task<long?> ReadPoolAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(PoolSql);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary><see cref="ReadPoolAsync"/> in the caller's transaction.</summary>
    public static async Task<long?> ReadPoolWithinAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(PoolSql, connection, transaction);
        command.Parameters.Add(Smallint(gameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>
    /// Records what the source told of a pop: a column told for the first time is written, for ever; what differs from what stands is noted
    /// beside it. A pop told again as it stands writes nothing.
    /// </summary>
    /// <returns>The pop as it stands, and whether this telling wrote something of it.</returns>
    public async Task<(LiveSourcePop Stands, bool Written)> RecordAsync(LiveSourcePop told, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(told);
        await using (var write = dataSource.CreateCommand(
            $"""
            INSERT INTO game.live_source_pop AS s (game_id, session_id, eid, gate, amount, amount_told_at, told_at)
            VALUES ($1, $2, $3, $4, $5, CASE WHEN $5 IS NOT NULL THEN clock_timestamp() END, $6)
            ON CONFLICT (game_id, session_id) DO UPDATE
               SET eid = coalesce(s.eid, EXCLUDED.eid),
                   gate = CASE WHEN s.eid IS NULL THEN EXCLUDED.gate ELSE s.gate END,
                   amount = coalesce(s.amount, EXCLUDED.amount),
                   amount_told_at = coalesce(s.amount_told_at, EXCLUDED.amount_told_at),
                   told_at = coalesce(s.told_at, EXCLUDED.told_at)
             WHERE (s.eid IS NULL AND EXCLUDED.eid IS NOT NULL)
                OR (s.amount IS NULL AND EXCLUDED.amount IS NOT NULL)
                OR (s.told_at IS NULL AND EXCLUDED.told_at IS NOT NULL)
            RETURNING {PopColumns}
            """))
        {
            write.Parameters.Add(Smallint(told.GameId));
            write.Parameters.Add(Bigint(told.SessionId));
            write.Parameters.Add(OrNull(NpgsqlDbType.Integer, told.Eid));
            write.Parameters.Add(OrNull(NpgsqlDbType.Smallint, told.Gate));
            write.Parameters.Add(OrNull(NpgsqlDbType.Bigint, told.Amount));
            write.Parameters.Add(OrNull(NpgsqlDbType.Text, told.ToldAt));
            if ((await ReadAsync(write, cancellationToken).ConfigureAwait(false)).SingleOrDefault() is { } written)
            {
                return (written.Contradicts(told) ? await NoteAsync(written, told, cancellationToken).ConfigureAwait(false) : written, true);
            }
        }

        await using var read = dataSource.CreateCommand($"SELECT {PopColumns} FROM game.live_source_pop AS s WHERE s.game_id = $1 AND s.session_id = $2");
        read.Parameters.Add(Smallint(told.GameId));
        read.Parameters.Add(Bigint(told.SessionId));
        var stands = (await ReadAsync(read, cancellationToken).ConfigureAwait(false)).Single();
        return (stands.Contradicts(told) ? await NoteAsync(stands, told, cancellationToken).ConfigureAwait(false) : stands, false);
    }

    private async Task<LiveSourcePop> NoteAsync(LiveSourcePop stands, LiveSourcePop told, CancellationToken cancellationToken)
    {
        await using var note = dataSource.CreateCommand(
            """
            UPDATE game.live_source_pop SET other_eid = $3, other_amount = $4, other_at = clock_timestamp()
             WHERE game_id = $1 AND session_id = $2 AND (other_eid, other_amount) IS DISTINCT FROM ($3, $4)
            """);
        note.Parameters.Add(Smallint(told.GameId));
        note.Parameters.Add(Bigint(told.SessionId));
        note.Parameters.Add(OrNull(NpgsqlDbType.Integer, told.Eid));
        note.Parameters.Add(OrNull(NpgsqlDbType.Bigint, told.Amount));
        await note.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return stands;
    }

    /// <summary>
    /// The jackpot our table shared of the source's pop of <paramref name="sessionId"/> (V813); null when it shared none, or none yet.
    /// </summary>
    public async Task<long?> ReadSharedAsync(short gameId, long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.amount
              FROM game.live_source_pop_outcome AS o
              JOIN game.jackpot_pop AS p ON p.id = o.pop_id
             WHERE o.game_id = $1 AND o.session_id = $2
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(sessionId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    /// <summary>
    /// The source's newest pops known whole — on a gate of the game's, with their amount: the source's word, or before it what our table shared —,
    /// newest first.
    /// </summary>
    public async Task<IReadOnlyList<LiveSourcePop>> ReadPopsAsync(short gameId, int count, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.game_id, s.session_id, s.eid, s.gate, coalesce(s.amount, p.amount), s.told_at, s.recorded_at
              FROM game.live_source_pop AS s
              LEFT JOIN game.live_source_pop_outcome AS o ON o.game_id = s.game_id AND o.session_id = s.session_id
              LEFT JOIN game.jackpot_pop AS p ON p.id = o.pop_id
             WHERE s.game_id = $1 AND s.gate IS NOT NULL AND coalesce(s.amount, p.amount) IS NOT NULL
             ORDER BY s.session_id DESC
             LIMIT $2
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Integer(count));
        return await ReadAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private const string PopColumns = "s.game_id, s.session_id, s.eid, s.gate, s.amount, s.told_at, s.recorded_at";

    private static async Task<IReadOnlyList<LiveSourcePop>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var pops = new List<LiveSourcePop>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pops.Add(new LiveSourcePop(
                reader.GetInt16(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetInt16(3),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return pops;
    }

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter OrNull(NpgsqlDbType type, object? value) => new() { NpgsqlDbType = type, Value = value ?? DBNull.Value };
}

/// <summary>One pop of the source's jackpot, as far as the source has told it.</summary>
/// <param name="SessionId">The dealer's round.</param>
/// <param name="Eid">The gate as the source numbers it; null while it is not told.</param>
/// <param name="Gate">The gate as our rules do; null for a number that is none of the game's too.</param>
/// <param name="Amount">What popped, the whole of it; null until the source's history tells it.</param>
/// <param name="ToldAt">When, the source's own text in Vietnam's time; null when it told none.</param>
/// <param name="RecordedAt">When the pop was first told here; null on one not read back from the table.</param>
public sealed record LiveSourcePop(
    short GameId, long SessionId, int? Eid, short? Gate, long? Amount, string? ToldAt = null, DateTimeOffset? RecordedAt = null)
{
    /// <summary>Whether <paramref name="told"/> says another gate or another amount than this one does; what either leaves out says nothing.</summary>
    public bool Contradicts(LiveSourcePop told)
    {
        ArgumentNullException.ThrowIfNull(told);
        return (Eid is { } eid && told.Eid is { } otherEid && eid != otherEid) || (Amount is { } amount && told.Amount is { } otherAmount && amount != otherAmount);
    }

    /// <summary>The most a jackpot may say: what the clients can count (CLAUDE.md §3.2 rule 13).</summary>
    public const long MostAmount = MoneyLimits.MaxAbsoluteAmount;

    /// <summary>The longest <see cref="ToldAt"/> kept.</summary>
    public const int MostTimeText = 40;
}

/// <summary>
/// The gates of the HITCLUB tables by the number their frames give them, <c>eid</c>, as our rules number them. The pages of our two games are
/// that operator's own client, so these are the same numbers our wire tells (docs/cong/go88/HOP-DONG-LIVE.md §3.4; a test holds the two equal).
/// </summary>
public static class LiveSourceGates
{
    /// <summary>Xóc Đĩa's: by the WHITE coins, 0 (four red) to 4, then 5 Chẵn and 6 Lẻ.</summary>
    private static readonly IReadOnlyList<LiveSevenGate> SevenGates =
    [
        LiveSevenGate.FourRed, LiveSevenGate.ThreeRed, LiveSevenGate.DoublePair, LiveSevenGate.ThreeWhite, LiveSevenGate.FourWhite,
        LiveSevenGate.Even, LiveSevenGate.Odd,
    ];

    /// <summary>The rules' gate of <paramref name="eid"/>; null for a number that is none of the game's.</summary>
    public static short? GateOf(short gameId, long eid) => gameId switch
    {
        // 1 Tài, 2 Xỉu, as the rules' sides.
        TaiXiuRules.Gid when eid is 1 or 2 => (short)eid,
        XocDiaRules.Gid when eid >= 0 && eid < SevenGates.Count => (short)SevenGates[(int)eid],
        _ => null,
    };
}
