using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Slots.Cc30;

/// <summary>What one money step left the wallet at, and when it committed.</summary>
public readonly record struct Cc30SlotStepBalance(long Balance, DateTimeOffset At);

/// <summary>
/// What the player's wallet stood at after each step of one of their sessions, for a history that shows it. Read off the
/// LEDGER, never recomputed: the wallet moved between the session's steps for reasons of its own (another game, a deposit),
/// so a balance worked out from the session alone would be a plausible lie.
/// <para>
/// 🔴 Not every step of a session has a ledger transaction. A step that moved no money has none at all — a cascade step that
/// paid nothing, and (since the exact-1.0× fix) a spin whose win equals its stake, whose postings net to nothing on every
/// account. Such a step shows what the newest money step before it left (<see cref="Of"/>), which is what the wallet
/// actually held while it was shown.
/// </para>
/// </summary>
public sealed class Cc30SlotStepBalances(NpgsqlDataSource dataSource)
{
    /// <summary>The longest this read may take: one session's transactions, by the reference index.</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(5);

    /// <summary>The key every step of the family writes: this and the step's version (<see cref="Cc30SlotSessionStore"/>).</summary>
    private const string KeyPrefix = "cc30slot:";

    /// <summary>
    /// The wallet after each money step of the session, and WHEN it moved, by the version of the step that moved it. Empty
    /// for a session the ledger compaction has taken (P7b), which is exactly when its history row is gone too.
    /// </summary>
    public async Task<IReadOnlyDictionary<int, Cc30SlotStepBalance>> OfSessionAsync(long playerId, long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT t.idempotency_key, e.balance_after, e.created_at
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = $1 AND t.reference_id = $2
               AND a.kind = $3 AND a.owner_id = $4 AND a.asset = 1
            """,
            Quick);
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)LedgerReferenceKind.Cc30SlotSession, NpgsqlDbType = NpgsqlDbType.Smallint });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = sessionId, NpgsqlDbType = NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)AccountKind.PlayerMain, NpgsqlDbType = NpgsqlDbType.Smallint });
        command.Parameters.Add(new NpgsqlParameter<long> { TypedValue = playerId, NpgsqlDbType = NpgsqlDbType.Bigint });

        var byVersion = new Dictionary<int, Cc30SlotStepBalance>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (VersionOf(reader.GetString(0), sessionId) is { } version)
            {
                byVersion[version] = new Cc30SlotStepBalance(reader.GetInt64(1), reader.GetFieldValue<DateTimeOffset>(2));
            }
        }

        return byVersion;
    }

    /// <summary>
    /// What the wallet held while the step of <paramref name="version"/> was shown: what that step left, or what the newest
    /// money step before it left. Null when nothing of the session moved money by then — the client leaves the line blank
    /// rather than showing a number nobody can account for.
    /// </summary>
    public static long? Of(IReadOnlyDictionary<int, Cc30SlotStepBalance> byVersion, int version)
    {
        ArgumentNullException.ThrowIfNull(byVersion);
        long? newest = null;
        var at = 0;
        foreach (var (moved, balance) in byVersion)
        {
            if (moved <= version && moved >= at)
            {
                at = moved;
                newest = balance.Balance;
            }
        }

        return newest;
    }

    /// <summary>When the session's first money step committed — when the player staked it; null for a session that moved nothing.</summary>
    public static DateTimeOffset? OpenedAt(IReadOnlyDictionary<int, Cc30SlotStepBalance> byVersion)
    {
        ArgumentNullException.ThrowIfNull(byVersion);
        DateTimeOffset? first = null;
        foreach (var (_, moved) in byVersion)
        {
            if (first is null || moved.At < first)
            {
                first = moved.At;
            }
        }

        return first;
    }

    /// <summary>The step's version out of its key (<c>cc30slot:{session}:{version}</c>); null for a key of another session or shape.</summary>
    private static int? VersionOf(string key, long sessionId)
    {
        var head = string.Create(CultureInfo.InvariantCulture, $"{KeyPrefix}{sessionId}:");
        return key.StartsWith(head, StringComparison.Ordinal)
            && int.TryParse(key.AsSpan(head.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                ? version
                : null;
    }
}
