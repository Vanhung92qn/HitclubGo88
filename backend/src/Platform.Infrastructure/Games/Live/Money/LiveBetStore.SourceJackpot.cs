using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>Why a pop of the source's was not shared at our table: the numbers of game.live_source_pop_outcome.reason (V813).</summary>
public enum LiveSourcePopUnshared : short
{
    /// <summary>Our round was refunded: its stakes went back.</summary>
    RoundVoided = 1,

    /// <summary>The source's gate is none of the game's.</summary>
    GateUnknown = 2,

    /// <summary>No player of ours stood on the gate.</summary>
    NoPlayer = 3,

    /// <summary>What the table showed of its guests at the close is not known: a player's part of the gate cannot be told.</summary>
    GuestsUnknown = 4,

    /// <summary>The round popped the portal's own jackpot already: one round, one pop.</summary>
    PortalPopped = 5,
}

/// <summary>What came of a pop of the source's on our round: <paramref name="Pop"/>, shared, or why it was not.</summary>
/// <param name="Late">Decided once our round had settled: its result told the table no pop.</param>
public sealed record LiveSourcePopDecision(short GameId, long SessionId, long RoundId, bool Late, JackpotPop? Pop, LiveSourcePopUnshared? Reason);

/// <summary>A pop of the source's whose players were paid: its gate as our rules number it, what popped, and each player's share.</summary>
public sealed record LiveSourcePopPaid(short GameId, long SessionId, long RoundId, bool Late, short Gate, long Amount, IReadOnlyList<JackpotShare> Players);

/// <summary>One try at paying a pop's players: paid — null when no player had a share to be paid —, or what stopped it.</summary>
public sealed record LiveSourcePopPayment(long SessionId, long RoundId, LiveSourcePopPaid? Paid, Exception? Failure);

// The pops of the jackpot a live table takes from its source (docs/THIET-KE-HU.md §13.10, V812 and V813), shared at our table: each player's part
// is its stake on the popped gate ÷ everyone's there, the guests' the table showed among them, × the jackpot. Two ways to the same pop, whichever
// comes first, and one pop a round (ux_jackpot_pop_round, the outcome's key), so one ledger transfer:
//   * with the round's result, when it says the pop and its gate: decided and paid just before the settlement (ShareSourcePopAsync), of the
//     jackpot as it stood at the result of the round before — the number the table saw while betting —, or of the source's own word when its
//     history is in already;
//   * from the source's history, minutes behind, on a round settled without it (ShareLateSourcePopAsync).
// What the history says of a pop shared already is compared, never paid or taken back (LiveBoardClient says it, the admin page shows both).
public sealed partial class LiveBetStore
{
    /// <summary>
    /// How long what a table showed of its guests at a close is kept for a pop told later: the source's history comes 5 to 15 minutes behind, an
    /// outage of it longer. A pop known and still to decide keeps its round's past it.
    /// </summary>
    public static readonly TimeSpan GuestsKept = TimeSpan.FromHours(24);

    /// <summary>How long after a payment failed it is tried again, under the same key.</summary>
    public static readonly TimeSpan PayAgainAfter = TimeSpan.FromMinutes(1);

    /// <summary>The most pops one turn pays: far more than a table's source pops in a day.</summary>
    private const int MostPaidAtOnce = 20;

    /// <summary>
    /// The source's pop on a closed round whose Dealer result is in, before its settlement, if the result told it whole: decided once, its players
    /// not paid yet (<see cref="PaySourcePopsAsync"/>). Null when there is none, its gate or its amount is not known yet — the source's history
    /// tells it later —, the round will be refunded, the game shares no pop yet (game.live_source_pay), or it was decided before.
    /// </summary>
    public Task<LiveSourcePopDecision?> ShareSourcePopAsync(LiveLease lease, long roundId, ILivePortalJackpot jackpot, CancellationToken cancellationToken) =>
        DecideSourcePopAsync(lease, roundId, jackpot, cancellationToken);

    /// <summary>
    /// The oldest pop the source's history told of a round of ours that ended without it, decided once; null when none is left, or the game shares
    /// no pop yet.
    /// </summary>
    public Task<LiveSourcePopDecision?> ShareLateSourcePopAsync(LiveLease lease, ILivePortalJackpot jackpot, CancellationToken cancellationToken) =>
        DecideSourcePopAsync(lease, roundId: null, jackpot, cancellationToken);

    // One transaction, the source's row and our round's locked in it: the pop, its shares and the outcome are written together or not at all.
    private async Task<LiveSourcePopDecision?> DecideSourcePopAsync(LiveLease lease, long? roundId, ILivePortalJackpot jackpot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(jackpot);
        if (jackpot.GameId != lease.GameId)
        {
            throw new ArgumentException($"The jackpot of game {jackpot.GameId} shares no pop of game {lease.GameId}.", nameof(jackpot));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (await ReadUnsharedAsync(connection, transaction, lease, roundId, cancellationToken).ConfigureAwait(false) is not { } told
            || await IsDecidedAsync(connection, transaction, told.Round, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var round = told.Round;
        var late = roundId is null;
        LiveSourcePopUnshared? reason = null;
        IReadOnlyList<JackpotShare> shares = [];
        if (round.Status == LiveBetRoundStatus.Voided)
        {
            reason = LiveSourcePopUnshared.RoundVoided;
        }
        else if (told.Gate is not { } gate)
        {
            reason = LiveSourcePopUnshared.GateUnknown;
        }
        else if (await StandsPoppedAsync(connection, transaction, round, cancellationToken).ConfigureAwait(false))
        {
            reason = LiveSourcePopUnshared.PortalPopped;
        }
        else
        {
            var (_, byGate) = await ReadWalletStakesAsync(connection, transaction, round.Id, cancellationToken).ConfigureAwait(false);
            if (!late && !CanSettleOn(told.ResultRaw!, lease.GameId, byGate))
            {
                // Refunded on this result: the round's pop, once told whole, is decided on a voided round.
                return null;
            }

            var players = byGate.GetValueOrDefault(gate) ?? [];
            var guests = await ReadGuestsAsync(connection, transaction, round.Id, gate, cancellationToken).ConfigureAwait(false)
                ?? (late ? null : ShownSafely(jackpot, round) is { } shown ? shown.NamesByGate.GetValueOrDefault(gate) ?? [] : null);
            if (!late && guests is null)
            {
                // Not known here and now: the source's history brings the pop again.
                return null;
            }

            if (players.Count + (late ? 0 : guests!.Count) == 0)
            {
                reason = LiveSourcePopUnshared.NoPlayer;
            }
            else if (guests is null)
            {
                reason = LiveSourcePopUnshared.GuestsUnknown;
            }
            else
            {
                shares = JackpotShares.Split(told.Amount, [.. guests, .. players]);
            }
        }

        JackpotPop? pop = null;
        if (reason is null)
        {
            // An ask left standing on the round (its jackpot switched off before it was decided) does nothing any more.
            await JackpotStore.CancelAsksWithinAsync(
                connection, transaction, lease.GameId, round.Id, "Bàn đang hiện hũ của HITCLUB — lệnh nổ bị huỷ.", cancellationToken).ConfigureAwait(false);
            pop = await JackpotStore.PopOfSourceWithinAsync(
                connection, transaction, lease.GameId, round.Id, round.SessionId, told.Gate!.Value, ResultsOf(told.ResultRaw!), told.Amount, shares, cancellationToken)
                .ConfigureAwait(false);
            if (!late && shares.Any(share => share.Wallet))
            {
                await MarkPaidAJackpotAsync(connection, transaction, round.Id, cancellationToken).ConfigureAwait(false);
            }
        }

        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.live_source_pop_outcome (game_id, session_id, round_id, late, pop_id, reason) VALUES ($1, $2, $3, $4, $5, $6)", connection, transaction))
        {
            insert.Parameters.Add(Smallint(lease.GameId));
            insert.Parameters.Add(Bigint(round.SessionId));
            insert.Parameters.Add(Bigint(round.Id));
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = late });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)pop?.Id ?? DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)(short?)reason ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // The pop's shares hold who stood on its gate: what the table showed is needed no more.
        await using (var forget = new NpgsqlCommand("DELETE FROM game.live_guest_close WHERE round_id = $1", connection, transaction))
        {
            forget.Parameters.Add(Bigint(round.Id));
            await forget.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new LiveSourcePopDecision(lease.GameId, round.SessionId, round.Id, late, pop, reason);
    }

    /// <summary>
    /// The pop due on round <paramref name="roundId"/> — closed, its result in —, or with none the oldest told whole on a round that ended, with
    /// what it is of: the source's word, or before that word the jackpot at the result of the round before.
    /// </summary>
    private static async Task<(LiveBetRoundRecord Round, string? ResultRaw, short? Gate, long Amount)?> ReadUnsharedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, LiveLease lease, long? roundId, CancellationToken cancellationToken)
    {
        const string WithTheResult = $"""
            r.id = $4 AND r.status = 2 AND l.phase = 2 AND l.result_recorded_at >= r.closes_at
               AND s.gate IS NOT NULL AND coalesce(s.amount, b.jackpot_amount_at_result) IS NOT NULL
            """;
        const string Ended = "$4 IS NULL AND r.status IN (3, 4) AND s.eid IS NOT NULL AND s.amount IS NOT NULL";
        await using var command = new NpgsqlCommand(
            $"""
            SELECT {RoundColumns}, coalesce(r.result_raw, l.result_raw), s.gate, coalesce(s.amount, b.jackpot_amount_at_result)
              FROM game.live_source_pop AS s
              JOIN game.live_source_pay AS w ON w.game_id = s.game_id
              JOIN game.live_bet_round AS r ON r.game_id = s.game_id AND r.session_id = s.session_id
              LEFT JOIN game.live_round AS l ON l.game_id = s.game_id AND l.session_id = s.session_id
              LEFT JOIN game.live_round AS b ON b.game_id = s.game_id AND b.session_id = s.session_id - 1
             WHERE s.game_id = $3 AND r.opens_at >= w.since AND {HeldBy("$1", "$2", "$3")}
               AND NOT EXISTS (SELECT 1 FROM game.live_source_pop_outcome AS o WHERE o.game_id = s.game_id AND o.session_id = s.session_id)
               AND {(roundId is null ? Ended : WithTheResult)}
             ORDER BY s.session_id
             LIMIT 1
               FOR UPDATE OF s, r
            """,
            connection,
            transaction);
        AddLease(command, lease);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)roundId ?? DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (RoundOf(reader), reader.IsDBNull(12) ? null : reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetInt16(13), reader.GetInt64(14))
            : null;
    }

    /// <summary>Whether another turn decided the round's pop while this one waited for its lock: read under it.</summary>
    private static async Task<bool> IsDecidedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, LiveBetRoundRecord round, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM game.live_source_pop_outcome AS o WHERE o.game_id = $1 AND o.session_id = $2)", connection, transaction);
        command.Parameters.Add(Smallint(round.GameId));
        command.Parameters.Add(Bigint(round.SessionId));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task<bool> StandsPoppedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, LiveBetRoundRecord round, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT EXISTS (SELECT 1 FROM game.jackpot_pop AS p WHERE p.game_id = $1 AND p.round_id = $2 AND p.status = {(short)JackpotPopStatus.Popped})", connection, transaction);
        command.Parameters.Add(Smallint(round.GameId));
        command.Parameters.Add(Bigint(round.Id));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private bool CanSettleOn(string resultRaw, short gameId, Dictionary<int, IReadOnlyList<JackpotStake>> byGate) =>
        catalog.RulesOf(gameId) is { } rules
        && LiveSettlement.TrySettle(rules, resultRaw, [.. byGate.SelectMany(gate => gate.Value.Select(stake => new LiveStake(stake.PlayerId, checked((short)gate.Key), stake.Amount)))]) is not null;

    /// <summary>The guests the table showed on the gate as the round closed (<see cref="CloseDueKeepingTableAsync"/>); null when that is not known.</summary>
    private static async Task<IReadOnlyList<JackpotStake>?> ReadGuestsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, short gate, CancellationToken cancellationToken)
    {
        await using (var close = new NpgsqlCommand("SELECT g.known FROM game.live_guest_close AS g WHERE g.round_id = $1", connection, transaction))
        {
            close.Parameters.Add(Bigint(roundId));
            if (await close.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                return null;
            }
        }

        await using var command = new NpgsqlCommand(
            "SELECT g.guest_id, g.name, g.amount FROM game.live_guest_stake AS g WHERE g.round_id = $1 AND g.gate = $2 ORDER BY g.guest_id", connection, transaction);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(gate));
        var guests = new List<JackpotStake>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            guests.Add(new JackpotStake(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return guests;
    }

    /// <summary>
    /// Pays the players of the source's pops decided and not paid yet — round <paramref name="roundId"/>'s, or every one of the game's not tried
    /// within <see cref="PayAgainAfter"/> —, each in one ledger transfer from the house's capital keyed by the pop: applied once, however often
    /// and from whichever host it is sent. One that fails is told and noted on its pop, and holds nothing up: neither the round's settlement nor
    /// the other pops.
    /// </summary>
    public async Task<IReadOnlyList<LiveSourcePopPayment>> PaySourcePopsAsync(short gameId, long? roundId, CancellationToken cancellationToken)
    {
        var owed = new List<(long SessionId, long RoundId, bool Late, long PopId, short Gate, long Amount)>();
        await using (var look = dataSource.CreateCommand(
            """
            SELECT o.session_id, o.round_id, o.late, p.id, p.gate, p.amount
              FROM game.live_source_pop_outcome AS o
              JOIN game.jackpot_pop AS p ON p.id = o.pop_id
             WHERE o.game_id = $1 AND o.paid_at IS NULL
               AND CASE WHEN $2 IS NULL THEN o.pay_tried_at IS NULL OR o.pay_tried_at < clock_timestamp() - $3 * interval '1 millisecond' ELSE o.round_id = $2 END
             ORDER BY o.session_id
             LIMIT $4
            """,
            QuickStatement))
        {
            look.Parameters.Add(Smallint(gameId));
            look.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)roundId ?? DBNull.Value });
            look.Parameters.Add(Bigint(Milliseconds(PayAgainAfter)));
            look.Parameters.Add(Integer(MostPaidAtOnce));
            await using var reader = await look.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                owed.Add((reader.GetInt64(0), reader.GetInt64(1), reader.GetBoolean(2), reader.GetInt64(3), reader.GetInt16(4), reader.GetInt64(5)));
            }
        }

        var tried = new List<LiveSourcePopPayment>();
        foreach (var pop in owed)
        {
            try
            {
                var payout = await JackpotStore.PayWalletSharesAsync(dataSource, ledger, gameId, pop.RoundId, cancellationToken, ofSource: true).ConfigureAwait(false);
                var paid = payout is null
                    ? null
                    : new LiveSourcePopPaid(
                        gameId, pop.SessionId, pop.RoundId, pop.Late, pop.Gate, pop.Amount, await ReadPlayersSharesAsync(pop.PopId, cancellationToken).ConfigureAwait(false));
                await NotePaymentAsync(gameId, pop.SessionId, failure: null, cancellationToken).ConfigureAwait(false);
                tried.Add(new LiveSourcePopPayment(pop.SessionId, pop.RoundId, paid, Failure: null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Its outcome may not be known: tried again under the same key, never another (CLAUDE.md §3.2 rule 10).
                await NotePaymentAsync(gameId, pop.SessionId, ex, cancellationToken).ConfigureAwait(false);
                tried.Add(new LiveSourcePopPayment(pop.SessionId, pop.RoundId, Paid: null, ex));
            }
        }

        return tried;
    }

    private async Task<IReadOnlyList<JackpotShare>> ReadPlayersSharesAsync(long popId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT s.player_id, s.display_name, s.stake, s.won
              FROM game.jackpot_share AS s
             WHERE s.pop_id = $1 AND s.wallet AND s.won > 0
             ORDER BY s.won DESC, s.player_id
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(popId));
        var players = new List<JackpotShare>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(new JackpotShare(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), Wallet: true));
        }

        return players;
    }

    private async Task NotePaymentAsync(short gameId, long sessionId, Exception? failure, CancellationToken cancellationToken)
    {
        await using var note = dataSource.CreateCommand(
            """
            UPDATE game.live_source_pop_outcome
               SET paid_at = CASE WHEN $3 IS NULL THEN clock_timestamp() END, pay_tried_at = clock_timestamp(), pay_error = $3
             WHERE game_id = $1 AND session_id = $2 AND paid_at IS NULL
            """,
            QuickStatement);
        note.Parameters.Add(Smallint(gameId));
        note.Parameters.Add(Bigint(sessionId));
        note.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = failure is null ? DBNull.Value : ErrorOf(failure) });
        await note.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A failure as its pop keeps it (V813: 500 characters).</summary>
    private static string ErrorOf(Exception failure)
    {
        const int most = 500;
        var text = $"{failure.GetType().Name}: {failure.Message}";
        return text.Length <= most ? text : text[..most];
    }

    /// <summary>
    /// Lets go of what a table showed of its guests over <see cref="GuestsKept"/> ago, but on a round whose pop is known and still to be decided.
    /// </summary>
    public async Task<int> ForgetOldGuestsAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            DELETE FROM game.live_guest_close AS g
             WHERE g.game_id = $1 AND g.closed_at < clock_timestamp() - $2 * interval '1 millisecond'
               AND NOT EXISTS (SELECT 1
                                 FROM game.live_source_pop AS s
                                 JOIN game.live_source_pay AS w ON w.game_id = s.game_id
                                 JOIN game.live_bet_round  AS r ON r.id = g.round_id
                                WHERE s.game_id = g.game_id AND s.session_id = g.session_id AND r.opens_at >= w.since)
            """);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(Milliseconds(GuestsKept)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
