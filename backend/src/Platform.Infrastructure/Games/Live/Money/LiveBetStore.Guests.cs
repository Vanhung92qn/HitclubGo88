using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// What a live table's virtual table showed of its guests as a round closed (docs/THIET-KE-LIVE.md §5.14): an upstream pop on the round is
/// shared among our players AND these guests, by stake. The lane gives it (324, 327), registered in its catalog line; the round driver of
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
    /// what a lane says: a round left open would wait for its next turn, and its Dealer's result would void it.
    /// </summary>
    public async Task<int> CloseDueAsync(LiveLease lease, ILiveShownStakes? shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return shown is null || shown.GameId != lease.GameId
            ? await CloseDueAsync(lease, cancellationToken).ConfigureAwait(false)
            : await CloseDueAsync(lease, round => shown.AtClose(round.SessionId), betAlone: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <see cref="CloseDueAsync(LiveLease, CancellationToken)"/> of a table whose source's jackpot is shared (docs/THIET-KE-HU.md §13.10): what it
    /// showed of its guests is kept with each round a player bet on — on any other nobody has a part of a pop to be paid —, for a pop whose
    /// amount the source tells minutes after the round (<see cref="ShareLateSourcePopAsync"/>).
    /// </summary>
    public Task<int> CloseDueKeepingTableAsync(LiveLease lease, ILivePortalJackpot jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(jackpot);
        return CloseDueAsync(
            lease,
            round => jackpot.AtClose(round) is { } shown
                ? [.. shown.NamesByGate.SelectMany(gate => gate.Value.Select(name => new LiveShownStake(name.PlayerId, name.DisplayName, checked((short)gate.Key), name.Amount)))]
                : null,
            betAlone: true,
            cancellationToken);
    }

    private async Task<int> CloseDueAsync(
        LiveLease lease, Func<LiveBetRoundRecord, IReadOnlyList<LiveShownStake>?> shown, bool betAlone, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        // With each round: whether the Dealer's jackpot or result is already known (a late close) — its guests are then "not known":
        // what a table shows after the jackpot is out is not what it showed before it (V389 refuses them; review of live-core-4, L5b).
        var due = new List<(LiveBetRoundRecord Round, bool DealerKnown)>();
        await using (var select = new NpgsqlCommand(
            $"""
            SELECT {RoundColumns},
                   EXISTS (SELECT 1 FROM game.live_round AS l
                            WHERE l.game_id = r.game_id AND l.session_id = r.session_id AND (l.jackpot_raw IS NOT NULL OR l.result_raw IS NOT NULL))
              FROM game.live_bet_round AS r
             WHERE r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("$1", "$2", "$3")}
             ORDER BY r.id
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(select, lease);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                due.Add((RoundOf(reader), reader.GetBoolean(12)));
            }
        }

        foreach (var (round, dealerKnown) in due)
        {
            // Read once the round is locked: every bet of it is in, and none comes any more.
            if (betAlone && (await ReadWalletStakesAsync(connection, transaction, round.Id, cancellationToken).ConfigureAwait(false)).Staked == 0)
            {
                continue;
            }

            var guests = dealerKnown ? null : Sound(AskSafely(shown, round));
            await WriteGuestsAsync(connection, transaction, lease.GameId, round.Id, round.SessionId, guests, cancellationToken).ConfigureAwait(false);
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
            close.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = due.Select(item => item.Round.Id).ToArray() });
            closed = await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (closed != due.Count)
        {
            // The lease ran out between the read and the close: nothing is kept — the guests of a round not closed would block its close for
            // ever (their key) (review of live-core-4, M1). The next turn closes it, if this host still drives the game.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return closed;
    }

    private static IReadOnlyList<LiveShownStake>? AskSafely(Func<LiveBetRoundRecord, IReadOnlyList<LiveShownStake>?> shown, LiveBetRoundRecord round)
    {
        try
        {
            return shown(round);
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
    /// unsound: a guest id out of 0..2^53 − 1, a line with no name or a control character in it, a gate or an amount out of range, a sum or
    /// their total past 2^53 − 1, too many lines.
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
            if (line is null || line.GuestId is < 0 or > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount
                || string.IsNullOrWhiteSpace(line.Name) || line.Name.Any(char.IsControl) || line.Gate is < 1 or > 999
                || line.Amount < 1 || line.Amount > Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount)
            {
                return null;
            }

            var name = Cut(line.Name.Trim());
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

    /// <summary>Lets go of the guests kept at a round's close, in the caller's transaction (an operator's void: no pop to share on them).</summary>
    private static async Task ForgetGuestsAsync(Func<string, NpgsqlCommand> create, long roundId, CancellationToken cancellationToken)
    {
        await using var command = create("DELETE FROM game.live_guest_close WHERE round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A name cut to <see cref="MostGuestNameLength"/> characters, never between the two halves of a surrogate pair.</summary>
    private static string Cut(string name)
    {
        if (name.Length <= MostGuestNameLength)
        {
            return name;
        }

        var length = char.IsHighSurrogate(name[MostGuestNameLength - 1]) ? MostGuestNameLength - 1 : MostGuestNameLength;
        return name[..length];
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
