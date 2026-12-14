using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TaiXiu.Classic;

/// <summary>
/// The Tài Xỉu crowd's rows (P7c, V019): the pools and identities it bets and shows with, and its chunks — each written
/// ONCE, before its bet, in a transaction that holds the round's crowd lock, decides on the round as it stands, and refuses a
/// chunk that would take the pools past the round's loss ceiling (<see cref="CrowdStanding.Headroom"/>).
/// </summary>
public sealed class TaiXiuClassicCrowdStore(NpgsqlDataSource dataSource)
{
    /// <summary>The largest number of shares a chunk holds (V019, ck_crowd_chunk_shares).</summary>
    public const int MaxShares = 1_000;

    /// <summary>
    /// The first key of the round's crowd lock — "CROW" — taken with the round id as the second (the two-key advisory locks
    /// share no key with the one-key locks the ledger's compaction takes).
    /// </summary>
    private const int LockClass = 0x4352_4F57;

    /// <summary>The game's two pools with a live login each; null unless both sides have one.</summary>
    public async Task<CrowdPools?> ReadPoolsAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT c.side, c.player_id, l.id
              FROM game.crowd_pool AS c
              JOIN LATERAL (SELECT id FROM identity.login
                             WHERE player_id = c.player_id AND revoked_at IS NULL
                             ORDER BY id
                             LIMIT 1) AS l ON true
             WHERE c.game_id = $1
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        CrowdPool? tai = null;
        CrowdPool? xiu = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var pool = new CrowdPool(reader.GetInt64(1), reader.GetInt64(2));
            if ((Side)reader.GetInt16(0) == Side.Tai)
            {
                tai = pool;
            }
            else
            {
                xiu = pool;
            }
        }

        return tai is { } t && xiu is { } x ? new CrowdPools(t, x) : null;
    }

    /// <summary>Every crowd identity: the players of kind 3 that are no game's pool, in id order.</summary>
    public async Task<IReadOnlyList<CrowdIdentity>> ReadIdentitiesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """);
        var identities = new List<CrowdIdentity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            identities.Add(new CrowdIdentity(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1)));
        }

        return identities;
    }

    /// <summary>
    /// The identities each side of the round has shown so far — what a host that takes the round over mid-way goes on from
    /// (a name keeps its side; a repeat bet is by a name already shown).
    /// </summary>
    public async Task<(IReadOnlySet<long> Tai, IReadOnlySet<long> Xiu)> ReadShownAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT side, identity_ids FROM game.crowd_chunk WHERE round_id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        var tai = new HashSet<long>();
        var xiu = new HashSet<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var shown = (Side)reader.GetInt16(0) == Side.Tai ? tai : xiu;
            shown.UnionWith(reader.GetFieldValue<long[]>(1));
        }

        return (tai, xiu);
    }

    /// <summary>
    /// Writes the next chunk of <paramref name="side"/>, once, BEFORE its bet (P7c §6.1): under the round's crowd lock — so
    /// no other host's chunk of the round is decided at the same time — it reads how the round stands, asks
    /// <paramref name="decide"/> for the shares (null: no chunk now), and writes them with a fresh request id. A chunk that
    /// would let the pools lean more than <paramref name="counterCap"/> is never written: it throws. Returns null when
    /// <paramref name="decide"/> declined.
    /// </summary>
    public async Task<WrittenChunk?> WriteChunkAsync(
        long roundId,
        CrowdPools pools,
        Side side,
        long counterCap,
        Func<CrowdStanding, CrowdShares?> decide,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(decide);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var locked = new NpgsqlCommand("SELECT pg_advisory_xact_lock($1, $2)", connection, transaction))
        {
            locked.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = LockClass });
            locked.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = (int)(roundId & int.MaxValue) });
            await locked.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var standing = await ReadStandingAsync(connection, transaction, roundId, pools, cancellationToken).ConfigureAwait(false);
        if (decide(standing) is not { } shares)
        {
            return null;
        }

        var amount = Checked(shares);
        var headroom = standing.Headroom(side, counterCap);
        if (amount > headroom)
        {
            throw new InvalidOperationException(
                $"Round {roundId}: a crowd chunk of {amount} on side {side} would take the pools past the loss ceiling {counterCap} (room left {headroom}); nothing was written.");
        }

        var chunkNo = standing.NextChunk(side);
        var requestId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO game.crowd_chunk (round_id, side, chunk_no, request_id, identity_ids, amounts, created_at, big)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)side });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = chunkNo });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = requestId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = shares.IdentityIds.ToArray() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = shares.Amounts.ToArray() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now.ToUniversalTime() });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = shares.Big });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new WrittenChunk(chunkNo, requestId, amount, standing);
    }

    private static async Task<CrowdStanding> ReadStandingAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CrowdPools pools, CancellationToken cancellationToken)
    {
        // One statement, one snapshot: the room's stakes, the pools' landed stakes, and every chunk written so far — those of
        // other hosts included, the round's crowd lock being held.
        await using var command = new NpgsqlCommand(
            """
            SELECT coalesce((SELECT stake FROM game.round_side WHERE round_id = $1 AND side = 1), 0),
                   coalesce((SELECT stake FROM game.round_side WHERE round_id = $1 AND side = 2), 0),
                   coalesce((SELECT stake FROM game.round_player WHERE round_id = $1 AND player_id = $2 AND side = 1), 0),
                   coalesce((SELECT stake FROM game.round_player WHERE round_id = $1 AND player_id = $3 AND side = 2), 0),
                   coalesce((SELECT sum(a.amount) FROM game.crowd_chunk AS c CROSS JOIN LATERAL unnest(c.amounts) AS a (amount)
                              WHERE c.round_id = $1 AND c.side = 1), 0)::bigint,
                   coalesce((SELECT sum(a.amount) FROM game.crowd_chunk AS c CROSS JOIN LATERAL unnest(c.amounts) AS a (amount)
                              WHERE c.round_id = $1 AND c.side = 2), 0)::bigint,
                   coalesce((SELECT max(chunk_no) + 1 FROM game.crowd_chunk WHERE round_id = $1 AND side = 1), 0),
                   coalesce((SELECT max(chunk_no) + 1 FROM game.crowd_chunk WHERE round_id = $1 AND side = 2), 0)
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = pools.Tai.PlayerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = pools.Xiu.PlayerId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return new CrowdStanding(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetInt64(2),
            reader.GetInt64(3),
            reader.GetInt64(4),
            reader.GetInt64(5),
            reader.GetInt32(6),
            reader.GetInt32(7));
    }

    // The shares as the database will hold them (V019: paired, 1 to 1,000, every amount above zero), and their sum.
    private static long Checked(CrowdShares shares)
    {
        if (shares.IdentityIds.Count != shares.Amounts.Count || shares.Amounts.Count is < 1 or > MaxShares)
        {
            throw new ArgumentException($"A chunk is 1 to {MaxShares} shares, each with its identity; got {shares.IdentityIds.Count} identities and {shares.Amounts.Count} amounts.", nameof(shares));
        }

        var sum = 0L;
        foreach (var amount in shares.Amounts)
        {
            if (amount <= 0)
            {
                throw new ArgumentException($"A share is worth something; got {amount}.", nameof(shares));
            }

            sum = checked(sum + amount);
        }

        return sum;
    }
}
