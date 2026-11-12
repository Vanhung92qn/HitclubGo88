using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// What a live table's virtual table showed of its guests as a round closed (docs/THIET-KE-LIVE.md §5.14): a Sunwin pop on the round is
/// shared among our players AND these guests, by stake. The lane gives it (305, 306), registered in its catalog line; the round driver of
/// the host holding the game's lease asks it inside the close's transaction.
/// </summary>
public interface ILiveShownStakes
{
    /// <summary>The game whose table this is.</summary>
    short GameId { get; }

    /// <summary>
    /// The guests' stakes on each gate as this host's table showed them up to the close of the Dealer's round <paramref name="sessionId"/>;
    /// null when this host cannot say (its narrator fell behind, it restarted mid-round): a pop of the round then pays nothing (the owner's
    /// Q-J6). Called inside a database transaction: in memory, quick, no I/O, no wait.
    /// </summary>
    IReadOnlyList<LiveShownStake>? AtClose(long sessionId);
}

/// <summary>One guest's stake on one gate as the table showed it: the lane's id of the guest, the name shown, the gate, the amount.</summary>
public sealed record LiveShownStake(long GuestId, string Name, short Gate, long Amount);

public sealed partial class LiveBetStore
{
    /// <summary>The longest guest name kept (V389): display only, cut — never a reason to lose what was shown.</summary>
    public const int MostGuestNameLength = 100;

    /// <summary>The most guest lines a close keeps: a table that shows more is a fault, read as "not known" (Q-J6).</summary>
    public const int MostGuestLines = 10_000;

    /// <summary>
    /// <see cref="CloseDueAsync(LiveLease, CancellationToken)"/>, and in the same transaction, before each round turns closed, what the
    /// table showed of its guests (<paramref name="shown"/>; V389 accepts them only from the close). A table that cannot say, or says
    /// something unsound — a fault, a duplicate, an amount out of range —, marks the round "not known": the close itself never fails on
    /// what a lane says (a round left open would be voided).
    /// </summary>
    public async Task<int> CloseDueAsync(LiveLease lease, ILiveShownStakes? shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (shown is null || shown.GameId != lease.GameId)
        {
            return await CloseDueAsync(lease, cancellationToken).ConfigureAwait(false);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var due = new List<(long Id, long SessionId)>();
        await using (var select = new NpgsqlCommand(
            $"""
            SELECT r.id, r.session_id FROM game.live_bet_round AS r
             WHERE r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("$1", "$2", "$3")}
             ORDER BY r.id
               FOR UPDATE
            """,
            connection,
            transaction))
        {
            AddLease(select, lease);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                due.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }
        }

        foreach (var (id, sessionId) in due)
        {
            await WriteGuestsAsync(connection, transaction, lease.GameId, id, sessionId, Sound(AskSafely(shown, sessionId)), cancellationToken)
                .ConfigureAwait(false);
        }

        var closed = 0;
        if (due.Count > 0)
        {
            await using var close = new NpgsqlCommand(
                $"""
                UPDATE game.live_bet_round AS r
                   SET status = {(short)LiveBetRoundStatus.Closed}, closed_at = clock_timestamp()
                 WHERE r.id = ANY ($4) AND r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Open}
                   AND {HeldBy("$1", "$2", "$3")}
                """,
                connection,
                transaction);
            AddLease(close, lease);
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = due.Select(round => round.Id).ToArray() });
            closed = await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return closed;
    }

    private static IReadOnlyList<LiveShownStake>? AskSafely(ILiveShownStakes shown, long sessionId)
    {
        try
        {
            return shown.AtClose(sessionId);
        }
#pragma warning disable CA1031 // A lane's fault is read as "not known" (Q-J6): the close never fails on it.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>
    /// What the table said, one line per guest and gate (lines of one guest on one gate added up), or null — "not known" — when it is
    /// unsound: a guest id below 0, a line with no name, a gate or an amount out of range, a sum or their total past 2^53 − 1, too many lines.
    /// </summary>
    internal static IReadOnlyList<LiveShownStake>? Sound(IReadOnlyList<LiveShownStake>? lines)
    {
        if (lines is null || lines.Count > MostGuestLines)
        {
            return null;
        }

        var kept = new Dictionary<(long Guest, short Gate), LiveShownStake>();
        foreach (var line in lines)
        {
            if (line is null || line.GuestId < 0 || string.IsNullOrWhiteSpace(line.Name) || line.Gate is < 1 or > 999
                || line.Amount < 1 || line.Amount > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            var name = line.Name.Trim();
            name = name.Length <= MostGuestNameLength ? name : name[..MostGuestNameLength];
            var key = (line.GuestId, line.Gate);
            if (kept.TryGetValue(key, out var before))
            {
                var sum = before.Amount + line.Amount;
                if (sum > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
                {
                    return null;
                }

                kept[key] = before with { Amount = sum };
            }
            else
            {
                kept[key] = line with { Name = name };
            }
        }

        // Their total is a stake a share is reckoned on: within what a client can count (rule 13), or not known.
        long total = 0;
        foreach (var stake in kept.Values)
        {
            total += stake.Amount;
            if (total > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }
        }

        return [.. kept.Values];
    }

    private static async Task WriteGuestsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, long roundId, long sessionId,
        IReadOnlyList<LiveShownStake>? stakes, CancellationToken cancellationToken)
    {
        await using (var close = new NpgsqlCommand(
            "INSERT INTO game.live_guest_close (round_id, game_id, session_id, known) VALUES ($1, $2, $3, $4)", connection, transaction))
        {
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallint(gameId));
            close.Parameters.Add(Bigint(sessionId));
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = stakes is not null });
            await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (stakes is not { Count: > 0 })
        {
            return;
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO game.live_guest_stake (round_id, guest_id, name, gate, amount)
            SELECT $1, s.guest_id, s.name, s.gate, s.amount
              FROM unnest($2::bigint[], $3::text[], $4::smallint[], $5::bigint[]) AS s (guest_id, name, gate, amount)
            """,
            connection,
            transaction);
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = stakes.Select(s => s.GuestId).ToArray() });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = stakes.Select(s => s.Name).ToArray() });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = stakes.Select(s => s.Gate).ToArray() });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = stakes.Select(s => s.Amount).ToArray() });
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
