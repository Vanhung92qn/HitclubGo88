using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// The live games' money in the database (docs/THIET-KE-LIVE.md §5) — ONE store for the nine games, the game id a parameter, never
/// written in. A Dealer round of <c>game.live_round</c> becomes a round of ours when its game's driver opens it, with our window fixed
/// then on the database's clock; bets are taken in batches, one ledger transaction each; the round is settled, in one ledger
/// transaction, on the Dealer's result as <c>game.live_round</c> stores it (written once, V353), or frozen and refunded. Every
/// transition is an UPDATE conditional on the status it leaves, checked to touch one row, fenced by the lease epoch the driver holds
/// (CLAUDE.md rule 18), in the same transaction as its money (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that
/// does not apply returns false and changes nothing: the caller reads again and decides from what it finds. The pattern is a house game's
/// round store's (Roulette's), with the result from outside: the close draws nothing, the settlement copies the Dealer's result.
/// </summary>
public sealed partial class LiveBetStore(NpgsqlDataSource dataSource, PostgresLedger ledger, ILiveRulesCatalog catalog, TimeProvider time)
{
    /// <summary>The lease's statements and the driver's reads: one game's rows by their key, bounded (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (a late close harms nothing here — a bet is refused at its own close time —, so an offered lease is
    // taken whatever the rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the game's lease when it is free — expired, offered by a draining holder, or held by this same host — and bumps the
    /// epoch. Null when another host holds it.
    /// </summary>
    public async Task<LiveLease?> TryAcquireLeaseAsync(short gameId, string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            """
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.lease AS l
               SET holder_host = $2, holder_id = $3, epoch = l.epoch + 1,
                   acquired_at = CASE WHEN l.holder_id = $3 THEN l.acquired_at ELSE clock.at END,
                   expires_at = clock.at + $4 * interval '1 millisecond', offered = false
              FROM clock
             WHERE l.game_id = $1 AND (l.expires_at <= clock.at OR l.holder_host = $2 OR l.offered)
            RETURNING l.epoch
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new LiveLease(gameId, host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(LiveLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(LiveLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening and closing a round (no money)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The longest betting window, in seconds, a Dealer round may say it has (<c>game.live_round.time_bet</c>) and still be bet on: the
    /// longest a writer of ours writes — the fake feed, <see cref="LiveFakeFeed.MostTime"/> — while every upstream measured bets for at
    /// most 35 s (C5 30 s). A window of one second or more written in milliseconds is 1 000 or more, so the
    /// unit slip of docs/cong/THIET-KE-LIVE-DOI-B.md §3 item 5 (48 000 for 48 s: a ~13-hour window) is always over it.
    /// </summary>
    public const int MostTimeBetSeconds = 600;

    /// <summary>
    /// Whether the Dealer round <c>l</c> says when its betting closes, soundly (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2e): its close is
    /// known and its window, when it gives one, is within <see cref="MostTimeBetSeconds"/>. PostgreSQL's LEAST() passes a NULL over, so
    /// a round with no close was bet on until its first sighting plus its window, whatever unit that window was written in. A broken
    /// window fails closed (CLAUDE.md rule 16): no round of ours opens on it, and no bet is taken on ours while it lasts.
    /// </summary>
    private static readonly string DealerWindowSound =
        $"l.bet_close_at IS NOT NULL AND (l.time_bet IS NULL OR l.time_bet <= {MostTimeBetSeconds})";

    /// <summary>
    /// Opens a round of ours on the game's newest Dealer round still taking bets (docs/THIET-KE-LIVE.md §5.3): our close is the
    /// Dealer's close — the earlier of what the upstream announced and what its countdown gives from when the feed first saw it —
    /// less the margin, on the database's clock, fixed now. Not opened when less than the least window of it is left (a round seen
    /// late), when the Dealer round has its result, when a round of ours is still open, when the game's switch is closed, when the
    /// lease is not held, or when the game has no rules. Null when nothing was opened.
    /// </summary>
    public async Task<LiveBetRoundRecord?> OpenNextAsync(LiveLease lease, LiveRoundTiming timing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(timing);
        if (!timing.AreSound)
        {
            throw new ArgumentException($"Game {lease.GameId}: its round timing cannot be played under.", nameof(timing));
        }

        if (catalog.RulesOf(lease.GameId) is null)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at),
            dealer AS (
                SELECT l.session_id,
                       LEAST(l.bet_close_at, l.first_seen_at + l.time_bet * interval '1 second') AS dealer_closes_at
                  FROM game.live_round AS l
                 -- Still betting: a Dealer round left in phase 1 with its betting long over (an upstream round never finished, a fake
                 -- round whose writer was stopped) never holds the rounds after it.
                 WHERE l.game_id = $3 AND l.phase = 1
                   AND LEAST(l.bet_close_at, l.first_seen_at + l.time_bet * interval '1 second') > clock_timestamp()
                   -- A Dealer round seen locked (a lightning table, live-core-11): no round of ours opens on it.
                   AND l.locked_at IS NULL
                   -- Nor on one whose close is not known, or whose window is not a window (L2e).
                   AND {DealerWindowSound}
                 ORDER BY l.session_id DESC
                 LIMIT 1)
            INSERT INTO game.live_bet_round (game_id, session_id, opens_at, closes_at, dealer_closes_at)
            SELECT $3, d.session_id, clock.at, d.dealer_closes_at - $4 * interval '1 millisecond', d.dealer_closes_at
              FROM dealer AS d, clock
             WHERE d.dealer_closes_at - $4 * interval '1 millisecond' - clock.at >= $5 * interval '1 millisecond'
               AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS b WHERE b.game_id = $3 AND b.session_id = d.session_id)
               AND NOT EXISTS (SELECT 1 FROM game.live_bet_round AS o WHERE o.game_id = $3 AND o.status = {(short)LiveBetRoundStatus.Open})
               AND {GameSwitchStore.IsOpen("$3")}
               AND {HeldBy("$1", "$2", "$3")}
            RETURNING {ReturnedColumns}
            """,
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(timing.CloseMargin)));
        command.Parameters.Add(Bigint(Milliseconds(timing.LeastWindow)));
        try
        {
            return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // Another opening of the same round, or of a second open round, won the race the lease fence makes rare: nothing opened.
            return null;
        }
    }

    /// <summary>Closes every open round of the game whose close has come (1 → 2): bets are frozen; it waits for every batch in flight.</summary>
    public async Task<int> CloseDueAsync(LiveLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Closed}, closed_at = clock_timestamp()
             WHERE r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What the game's driver has to do for each round of the game that is not done, as one read sees it (docs/THIET-KE-LIVE.md
    /// §5.5–5.6): close an open round whose close has come; settle a closed round whose Dealer result was recorded after our close —
    /// or freeze it when the game's rules cannot read that result; freeze a round whose result was recorded before our close; freeze a
    /// closed round with no result within the void-after; refund a frozen one. Each step decides nothing: its own statement does.
    /// </summary>
    public async Task<IReadOnlyList<LiveRoundStep>> ReadDueAsync(short gameId, LiveRoundTiming timing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(timing);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.status, r.closes_at <= clock_timestamp(), l.phase, l.result_raw,
                   coalesce(l.result_recorded_at < r.closes_at, false),
                   r.closes_at + $2 * interval '1 millisecond' <= clock_timestamp()
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE r.game_id = $1 AND r.status IN ({(short)LiveBetRoundStatus.Open}, {(short)LiveBetRoundStatus.Closed}, {(short)LiveBetRoundStatus.Voiding})
             ORDER BY r.id
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(Milliseconds(timing.VoidAfter)));
        var rows = new List<(long Id, LiveBetRoundStatus Status, bool CloseDue, bool ResultIn, string? Raw, bool RecordedBeforeClose, bool Overdue)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((reader.GetInt64(0), (LiveBetRoundStatus)reader.GetInt16(1), reader.GetBoolean(2), reader.GetInt16(3) == 2,
                          reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetBoolean(5), reader.GetBoolean(6)));
            }
        }

        var rules = catalog.RulesOf(gameId);
        var steps = new List<LiveRoundStep>();
        foreach (var row in rows)
        {
            LiveRoundDue? due = row.Status switch
            {
                LiveBetRoundStatus.Voiding => LiveRoundDue.Refund,
                _ when row.ResultIn && row.RecordedBeforeClose => LiveRoundDue.FreezeResultBeforeClose,
                // An open round whose result came after its close time (the driver was late to close it): closed, then settled.
                LiveBetRoundStatus.Open when row.CloseDue => LiveRoundDue.Close,
                // Settled only when the rules can price the bets it holds (frozen at its close) on that result; else refunded.
                LiveBetRoundStatus.Closed when row.ResultIn => await CanSettleAsync(rules, row.Id, row.Raw!, cancellationToken).ConfigureAwait(false)
                    ? LiveRoundDue.Settle
                    : LiveRoundDue.FreezeUnreadable,
                LiveBetRoundStatus.Closed when row.Overdue => LiveRoundDue.FreezeNoResult,
                _ => null,
            };
            if (due is { } step)
            {
                steps.Add(new LiveRoundStep(row.Id, step, row.Raw));
            }
        }

        return steps;
    }

    /// <summary>
    /// Whether <paramref name="rules"/> can settle the closed round's bets on <paramref name="resultRaw"/> (LiveSettlement.TrySettle): a
    /// closed round takes no bet any more (GAM03), so what is read here is what a settlement would price.
    /// </summary>
    private async Task<bool> CanSettleAsync(ILiveRules? rules, long roundId, string resultRaw, CancellationToken cancellationToken) =>
        rules is not null
        && LiveSettlement.TrySettle(rules, resultRaw, await ReadClosedStakesAsync(roundId, cancellationToken).ConfigureAwait(false)) is not null;

    private async Task<List<LiveStake>> ReadClosedStakesAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT b.player_id, b.gate, b.amount FROM game.live_bet AS b WHERE b.round_id = $1 ORDER BY b.id", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var stakes = new List<LiveStake>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            stakes.Add(new LiveStake(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
        }

        return stakes;
    }

    /// <summary>
    /// Freezes a round to void it (1 or 2 → 5) for <paramref name="reason"/>, the reason's condition checked again in the statement
    /// itself — no result within the void-after (and still none), a result recorded before our close, a result the rules cannot read
    /// — so a result that arrives between the read and the freeze is decided by whichever comes first, never both.
    /// </summary>
    public async Task<bool> FreezeAsync(LiveLease lease, long roundId, LiveVoidReason reason, LiveRoundTiming timing, string? resultRaw, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(timing);
        var dealer = "game.live_round AS l WHERE l.game_id = r.game_id AND l.session_id = r.session_id";
        // Each reason's condition names its own fifth parameter, if it has one: a statement is sent exactly the parameters it uses.
        var condition = reason switch
        {
            LiveVoidReason.NoResultInTime =>
                $"r.status = {(short)LiveBetRoundStatus.Closed} AND r.closes_at + $5 * interval '1 millisecond' <= clock_timestamp() " +
                $"AND NOT EXISTS (SELECT 1 FROM {dealer} AND l.phase = 2)",
            LiveVoidReason.ResultBeforeClose =>
                $"r.status IN ({(short)LiveBetRoundStatus.Open}, {(short)LiveBetRoundStatus.Closed}) " +
                $"AND EXISTS (SELECT 1 FROM {dealer} AND l.phase = 2 AND l.result_recorded_at < r.closes_at)",
            LiveVoidReason.UnreadableResult =>
                $"r.status = {(short)LiveBetRoundStatus.Closed} AND EXISTS (SELECT 1 FROM {dealer} AND l.phase = 2 AND l.result_raw = $5)",
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Not a reason to void a live round."),
        };
        if (reason == LiveVoidReason.UnreadableResult)
        {
            // Only a round the rules really cannot settle on that result — they cannot read it, or cannot price the bets it holds; the
            // statement pins the very string that was judged.
            ArgumentException.ThrowIfNullOrWhiteSpace(resultRaw);
            if (await CanSettleAsync(catalog.RulesOf(lease.GameId), roundId, resultRaw, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Voiding}, void_reason = {(short)reason}, closed_at = coalesce(r.closed_at, clock_timestamp())
             WHERE r.id = $4 AND r.game_id = $3 AND {condition} AND NOT r.jackpot_paid AND {HeldBy("$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        if (reason == LiveVoidReason.NoResultInTime)
        {
            command.Parameters.Add(Bigint(Milliseconds(timing.VoidAfter)));
        }
        else if (reason == LiveVoidReason.UnreadableResult)
        {
            command.Parameters.Add(Text(resultRaw!));
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement and the refund (one ledger transaction each)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Settles a closed round (2 → 3) on the Dealer's result, in ONE ledger transaction (docs/THIET-KE-LIVE.md §5.5): the result is
    /// read from <c>game.live_round</c> — recorded after our close — and copied into the round by the transition itself; the escrow is
    /// checked to hold every stake; <see cref="LiveSettlement.Settle"/> prices every bet; each player's result is written; the escrow
    /// pays the players, the rake account takes the rake, the house what is left or pays what is missing. The intent names the result,
    /// so a resend under the key on another result is a conflict, never "already applied". True when this call — or an earlier attempt
    /// under the same key — settled it; false when it is not due, the lease is not held, or the round's players changed after this
    /// call first looked.
    /// </summary>
    public async Task<bool> SettleAsync(LiveLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);

        // The Dealer's result as one look finds it, locking nothing: the transition keeps the same conditions and decides.
        string resultRaw;
        long sessionId;
        await using (var look = dataSource.CreateCommand(
            $"""
            SELECT r.session_id, l.result_raw
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE r.id = $1 AND r.game_id = $2 AND r.status = {(short)LiveBetRoundStatus.Closed}
               AND l.phase = 2 AND l.result_recorded_at >= r.closes_at
            """,
            QuickStatement))
        {
            look.Parameters.Add(Bigint(roundId));
            look.Parameters.Add(Smallint(lease.GameId));
            await using var reader = await look.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            sessionId = reader.GetInt64(0);
            resultRaw = reader.GetString(1);
        }

        var rules = catalog.RulesOf(lease.GameId)
            ?? throw new InvalidOperationException($"Live round {roundId}: game {lease.GameId} has no rules to settle it by.");
        if (!await CanSettleAsync(rules, roundId, resultRaw, cancellationToken).ConfigureAwait(false))
        {
            // Never paid on a guess, never left closed for ever: the driver freezes it to void (LiveVoidReason.UnreadableResult).
            return false;
        }

        // The rake it is settled with is kept with the round: the reconciliation settles it again with that one, not today's.
        var rakeBp = rules.RakeBp;
        var transition = $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Settled}, settled_at = clock_timestamp(), result_raw = l.result_raw, rake_bp = $6
              FROM game.live_round AS l
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Closed} AND {HeldBy("$1", "$2", "$3")}
               AND l.game_id = r.game_id AND l.session_id = r.session_id AND l.phase = 2 AND l.result_raw = $5
               AND l.result_recorded_at >= r.closes_at
            """;

        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var empty = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.live_bet_player AS p WHERE p.round_id = r.id)");
            AddLease(empty, lease);
            empty.Parameters.Add(Bigint(roundId));
            empty.Parameters.Add(Text(resultRaw));
            empty.Parameters.Add(Integer(rakeBp));
            return await empty.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await MainsOfAsync(roundId, seen, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var rake = rakeBp > 0
            ? await ledger.EnsureAccountAsync(AccountKind.HouseRake, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).Append(house).ToList();
        if (rake is { } rakeAccount)
        {
            toLock.Add(rakeAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"live:settle:{round}"),
                    TransactionKind.Settle,
                    new LedgerReference(LedgerReferenceKind.LiveRound, roundId),
                    $"live round {round} game {lease.GameId.ToString(CultureInfo.InvariantCulture)} session {sessionId.ToString(CultureInfo.InvariantCulture)} settle on {resultRaw}",
                    toLock,
                    async (context, balances, ct) =>
                    {
                        await using (var command = context.CreateCommand(transition))
                        {
                            AddLease(command, lease);
                            command.Parameters.Add(Bigint(roundId));
                            command.Parameters.Add(Text(resultRaw));
                            command.Parameters.Add(Integer(rakeBp));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        // The transition holds the round row and the round was closed before it: no batch can write any more.
                        // THIS read is what the round ends with, and what is paid.
                        var positions = await ReadPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        if (positions.Keys.Any(player => !mains.ContainsKey(player)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = positions.Values.Sum();
                        if (balances[escrow] != staked)
                        {
                            throw new LiveEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var bets = await ReadStakesAsync(context, roundId, ct).ConfigureAwait(false);
                        var settled = LiveSettlement.Settle(rules, resultRaw, bets, rakeBp)
                            ?? throw new InvalidOperationException($"Live round {roundId}: the rules stopped reading the result they read before.");

                        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
                        if (settled.Players.Count != positions.Count
                            || settled.Players.Any(p => !positions.TryGetValue(p.PlayerId, out var stake) || stake != p.Stake))
                        {
                            throw new LiveEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
                        }

                        await WriteResultsAsync(context, roundId, settled, ct).ConfigureAwait(false);

                        var postings = new List<Posting>(settled.Players.Count + 3) { new(escrow, -settled.TotalStake) };
                        postings.AddRange(settled.Players.Where(p => p.Returned > 0).Select(p => new Posting(mains[p.PlayerId], p.Returned)));
                        if (settled.TotalRake > 0)
                        {
                            postings.Add(new Posting(rake ?? throw new InvalidOperationException("A rake with no rake account locked."), settled.TotalRake));
                        }

                        if (settled.HouseNet != 0)
                        {
                            // What the round did not pay out goes to the house; what it paid beyond its stakes comes from the house.
                            postings.Add(new Posting(house, settled.HouseNet));
                        }

                        return (IEnumerable<Posting>)postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check. A Dealer result that
    /// arrives once the round is frozen pays nothing: the settlement needs a closed round, and a frozen one only becomes voided.
    /// </summary>
    public async Task<bool> RefundAsync(LiveLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var transition = $"""
            UPDATE game.live_bet_round AS r
               SET status = {(short)LiveBetRoundStatus.Voided}, voided_at = clock_timestamp()
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)LiveBetRoundStatus.Voiding} AND {HeldBy("$1", "$2", "$3")}
            """;

        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            await using var empty = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.live_bet_player AS p WHERE p.round_id = r.id)");
            AddLease(empty, lease);
            empty.Parameters.Add(Bigint(roundId));
            return await empty.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await MainsOfAsync(roundId, seen, cancellationToken).ConfigureAwait(false);
        var escrow = await ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var round = roundId.ToString(CultureInfo.InvariantCulture);
        try
        {
            await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"live:void:{round}"),
                    TransactionKind.VoidRefund,
                    new LedgerReference(LedgerReferenceKind.LiveRound, roundId),
                    $"live round {round} game {lease.GameId.ToString(CultureInfo.InvariantCulture)} void",
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        await using (var command = context.CreateCommand(transition))
                        {
                            AddLease(command, lease);
                            command.Parameters.Add(Bigint(roundId));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        var positions = await ReadPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        if (positions.Keys.Any(player => !mains.ContainsKey(player)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = positions.Values.Sum();
                        if (balances[escrow] != staked)
                        {
                            throw new LiveEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        var postings = positions.Select(p => new Posting(mains[p.Key], p.Value)).ToList();
                        postings.Add(new Posting(escrow, -staked));
                        return (IEnumerable<Posting>)postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception refused) when (refused is TransitionRefusedException or LockListOutdatedException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets (each request an INCREMENT, numbered by the host: the clients name no request id)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Posts a batch of bet requests for one round as ONE ledger transaction (docs/THIET-KE-LIVE.md §5.4): the players' main
    /// accounts and the round's escrow are locked; our round and the Dealer's are read FOR SHARE — a close waits for this batch, or
    /// this batch finds the round closed; the Dealer's result cannot be recorded while it runs — and the round must be open on the
    /// database's clock with the Dealer round still betting. A request already in the round (its id is there) is answered, not taken
    /// again; <see cref="LiveBetAdmission"/> decides the others whole on what was read under the locks; what they take moves from the
    /// players to the escrow with the bets and positions. A batch that takes nothing applies nothing. Resend a batch whose outcome was
    /// not known with the SAME key: what the first attempt applied is read back.
    /// </summary>
    public async Task<LiveBetBatchOutcome> PostBetBatchAsync(LiveBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Requests.Count == 0)
        {
            throw new ArgumentException("A batch holds at least one request.", nameof(batch));
        }

        if (batch.Requests.Select(r => r.RequestId).Distinct().Count() != batch.Requests.Count)
        {
            throw new ArgumentException("A batch holds a request id once.", nameof(batch));
        }

        var gameId = await GameOfRoundAsync(batch.RoundId, cancellationToken).ConfigureAwait(false);
        var rules = catalog.RulesOf(gameId)
            ?? throw new InvalidOperationException($"Live round {batch.RoundId}: game {gameId} has no rules to take bets by.");
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException($"Players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.LiveRoundEscrow, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var playerOfAccount = mains.ToDictionary(m => m.Value, m => m.Key);
        var now = time.GetUtcNow();
        LiveBetBatchOutcome? decided = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    IdempotencyKey.From($"live:bet:{batch.RoundId.ToString(CultureInfo.InvariantCulture)}:{batch.Key}"),
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.LiveRound, batch.RoundId),
                    BatchIntent(batch),
                    mains.Values.Append(escrow).ToList(),
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        decided = null;
                        var (postings, outcome) = await TakeBetsAsync(context, batch, rules, now, escrow, playerOfAccount, balances, ct).ConfigureAwait(false);
                        decided = outcome;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return result.Status == PostingStatus.Applied
                ? decided ?? throw new InvalidOperationException("An applied batch left no answers.")
                : await ReadBatchAsync(batch, cancellationToken).ConfigureAwait(false);
        }
        catch (NothingTakenException refused)
        {
            return refused.Outcome;
        }
    }

    /// <summary>
    /// What became of <paramref name="playerId"/>'s request <paramref name="requestId"/> on <paramref name="gameId"/>'s round
    /// <paramref name="roundId"/> — the round the desk sent it to (live-core-12) —, read, never guessed:
    /// <see cref="LiveRequestFate.Taken"/> when a line of it is in that round, the player's; <see cref="LiveRequestFate.NotTaken"/> only
    /// when no line of it is anywhere AND the round no longer takes bets — whatever took it out of "open" waited for every batch that held
    /// it FOR SHARE, and nothing writes a bet on a round not open (V356's trigger), so none of it can come any more;
    /// <see cref="LiveRequestFate.Unknown"/> otherwise: the round still open (the writer may send the request again, under the same key),
    /// not there, or not that game's (P7b compacts a round's bets with it), or a line of the request found in another round or another
    /// player's — asked wrong, never answered "not taken" (review of live-core-12). ONE statement: the round's status and the request's
    /// lines from one snapshot.
    /// </summary>
    public async Task<LiveRequestFate> ReadRequestFateAsync(short gameId, long playerId, long roundId, Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT r.status,
                   EXISTS (SELECT 1 FROM game.live_bet AS b WHERE b.request_id = $2 AND b.round_id = r.id AND b.player_id = $3),
                   EXISTS (SELECT 1 FROM game.live_bet AS b WHERE b.request_id = $2 AND (b.round_id <> r.id OR b.player_id <> $3))
              FROM game.live_bet_round AS r
             WHERE r.id = $1 AND r.game_id = $4
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = requestId, NpgsqlDbType = NpgsqlDbType.Uuid });
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = gameId, NpgsqlDbType = NpgsqlDbType.Smallint });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return LiveRequestFate.Unknown;
        }

        if (reader.GetBoolean(1))
        {
            return LiveRequestFate.Taken;
        }

        if (reader.GetBoolean(2))
        {
            return LiveRequestFate.Unknown;
        }

        return (LiveBetRoundStatus)reader.GetInt16(0) == LiveBetRoundStatus.Open ? LiveRequestFate.Unknown : LiveRequestFate.NotTaken;
    }

    /// <summary>
    /// The fate of a batch whose outcome is not known, once it is SEALED — read, never posted: null while the round is still open;
    /// from then on which of its requests are in the round with the stakes as they stand, the others not taken. Sealed because
    /// whatever took the round out of "open" waited for every batch that held it FOR SHARE.
    /// </summary>
    public async Task<LiveBetBatchOutcome?> ReadBetBatchFateAsync(LiveBetBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        await using (var command = dataSource.CreateCommand("SELECT r.status FROM game.live_bet_round AS r WHERE r.id = $1", QuickStatement))
        {
            command.Parameters.Add(Bigint(batch.RoundId));
            var status = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
                ?? throw new InvalidOperationException($"Live round {batch.RoundId} does not exist.");
            if ((LiveBetRoundStatus)status == LiveBetRoundStatus.Open)
            {
                return null;
            }
        }

        return await ReadBatchAsync(batch, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(IEnumerable<Posting> Postings, LiveBetBatchOutcome Outcome)> TakeBetsAsync(
        LedgerTransactionContext context,
        LiveBetBatch batch,
        ILiveRules rules,
        DateTimeOffset now,
        AccountId escrow,
        Dictionary<AccountId, long> playerOfAccount,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        var open = await ReadBettingAsync(context, batch.RoundId, cancellationToken).ConfigureAwait(false);
        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();

        // Requests already in the round: answered as taken, never taken twice (UNIQUE (request_id, gate) stands behind it).
        var stored = new HashSet<Guid>();
        await using (var already = context.CreateCommand("SELECT DISTINCT b.request_id FROM game.live_bet AS b WHERE b.round_id = $1 AND b.request_id = ANY ($2)"))
        {
            already.Parameters.Add(Bigint(batch.RoundId));
            already.Parameters.Add(Uuids(batch.Requests.Select(r => r.RequestId)));
            await using var reader = await already.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                stored.Add(reader.GetGuid(0));
            }
        }

        var holding = await ReadHeldAsync(context, batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var live = await ReadLiveLoginsAsync(context, batch.Requests.Select(r => r.LoginId).Distinct(), now, cancellationToken).ConfigureAwait(false);
        var fresh = batch.Requests.Where(r => !stored.Contains(r.RequestId)).ToList();
        var balancesByPlayer = balances.Where(b => b.Key != escrow).ToDictionary(b => playerOfAccount[b.Key], b => b.Value);
        var decisions = LiveBetAdmission.Decide(rules, open, fresh, live, holding, balancesByPlayer);
        var taken = decisions.Where(d => d.Taken).Select(d => d.Request).ToList();
        var refused = decisions.Where(d => !d.Taken).ToDictionary(d => d.Request.RequestId, d => d.Refusal);

        if (taken.Count > 0)
        {
            await WriteTakenAsync(context, batch.RoundId, taken, cancellationToken).ConfigureAwait(false);
        }

        // Stakes as they stand with this batch in, and each balance read under the lock less what this batch takes from it.
        var standing = await ReadHeldAsync(context, batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var balanceAfter = balancesByPlayer.ToDictionary(b => b.Key, b => b.Value - taken.Where(r => r.PlayerId == b.Key).Sum(r => r.Total));
        var answers = new Dictionary<Guid, LiveBetAnswer>(batch.Requests.Count);
        foreach (var request in batch.Requests)
        {
            var stakes = StakesOf(standing, request.PlayerId);
            var balance = balanceAfter.GetValueOrDefault(request.PlayerId);
            answers[request.RequestId] = stored.Contains(request.RequestId)
                ? new LiveBetAnswer(LiveBetFate.AlreadyTaken, null, stakes, balance)
                : refused.TryGetValue(request.RequestId, out var refusal)
                    ? new LiveBetAnswer(LiveBetFate.Refused, refusal, stakes, balance)
                    : new LiveBetAnswer(LiveBetFate.Taken, null, stakes, balance);
        }

        var outcome = new LiveBetBatchOutcome(answers);
        if (taken.Count == 0)
        {
            throw new NothingTakenException(outcome);
        }

        var mainOf = playerOfAccount.ToDictionary(p => p.Value, p => p.Key);
        var byPlayer = taken.GroupBy(r => r.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(r => r.Total))).ToList();
        var postings = byPlayer
            .Select(p => new Posting(mainOf[p.Player], -p.Stake))
            .Append(new Posting(escrow, byPlayer.Sum(p => p.Stake)))
            .ToList();
        return (postings, outcome);
    }

    /// <summary>
    /// Our round and the Dealer's, read FOR SHARE — the lock a batch holds, so a close waits for it or it finds the round closed, and
    /// the Dealer's result is not recorded while it runs: whether bets are taken now, on the database's clock. Not once the Dealer's round
    /// has been seen locked (a lightning table, live-core-11: its multipliers are coming) — and a lock is not recorded while a batch holds
    /// the round either (V451's bet assertion stands behind this). Nor while the Dealer's round says no sound close (a writer that
    /// overwrote it after ours opened: <see cref="DealerWindowSound"/>).
    /// </summary>
    private static async Task<bool> ReadBettingAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"""
            SELECT r.status = {(short)LiveBetRoundStatus.Open} AND clock_timestamp() >= r.opens_at AND clock_timestamp() < r.closes_at
                   AND l.phase = 1 AND l.locked_at IS NULL AND {DealerWindowSound}
              FROM game.live_bet_round AS r
              JOIN game.live_round AS l ON l.game_id = r.game_id AND l.session_id = r.session_id
             WHERE r.id = $1
               FOR SHARE OF r, l
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as bool?
            ?? throw new InvalidOperationException($"Live round {roundId} does not exist.");
    }

    /// <summary>What the requests take, merged by gate: a bet row is what one request put on one gate.</summary>
    private static async Task WriteTakenAsync(LedgerTransactionContext context, long roundId, List<LiveBetRequest> taken, CancellationToken cancellationToken)
    {
        var byPlayer = taken.GroupBy(r => r.PlayerId).Select(g => (Player: g.Key, Stake: g.Sum(r => r.Total))).ToList();
        await using (var positions = context.CreateCommand(
            """
            INSERT INTO game.live_bet_player AS p (round_id, player_id, stake)
            SELECT $1, v.player_id, v.stake FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, stake)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            positions.Parameters.Add(Bigint(roundId));
            positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Player)));
            positions.Parameters.Add(Bigints(byPlayer.Select(p => p.Stake)));
            var written = await positions.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != byPlayer.Count)
            {
                throw new InvalidOperationException($"Live round {roundId}: {written} positions written for {byPlayer.Count} players.");
            }
        }

        var rows = taken.SelectMany(r => r.Merged().Select(line => (Request: r, line.Gate, line.Amount))).ToList();
        await using var bets = context.CreateCommand(
            """
            INSERT INTO game.live_bet (request_id, round_id, player_id, login_id, gate, amount)
            SELECT v.request_id, $1, v.player_id, v.login_id, v.gate, v.amount
              FROM unnest($2::uuid[], $3::bigint[], $4::bigint[], $5::smallint[], $6::bigint[])
                   WITH ORDINALITY AS v(request_id, player_id, login_id, gate, amount, arrival)
             ORDER BY v.arrival
            """);
        bets.Parameters.Add(Bigint(roundId));
        bets.Parameters.Add(Uuids(rows.Select(r => r.Request.RequestId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.PlayerId)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Request.LoginId)));
        bets.Parameters.Add(Smallints(rows.Select(r => r.Gate)));
        bets.Parameters.Add(Bigints(rows.Select(r => r.Amount)));
        await bets.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A batch read back — after the ledger found its key applied, or as its fate: each request taken when its rows are there.</summary>
    private async Task<LiveBetBatchOutcome> ReadBatchAsync(LiveBetBatch batch, CancellationToken cancellationToken)
    {
        var found = new HashSet<Guid>();
        await using (var command = dataSource.CreateCommand(
            "SELECT DISTINCT b.request_id FROM game.live_bet AS b WHERE b.round_id = $1 AND b.request_id = ANY ($2)"))
        {
            command.Parameters.Add(Bigint(batch.RoundId));
            command.Parameters.Add(Uuids(batch.Requests.Select(r => r.RequestId)));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                found.Add(reader.GetGuid(0));
            }
        }

        var players = batch.Requests.Select(r => r.PlayerId).Distinct().ToList();
        var standing = await ReadHeldAsync(dataSource, batch.RoundId, players, cancellationToken).ConfigureAwait(false);
        var answers = batch.Requests.ToDictionary(
            r => r.RequestId,
            r => found.Contains(r.RequestId)
                ? new LiveBetAnswer(LiveBetFate.Taken, null, StakesOf(standing, r.PlayerId), null)
                : new LiveBetAnswer(LiveBetFate.Refused, null, StakesOf(standing, r.PlayerId), null));
        return new LiveBetBatchOutcome(answers);
    }

    /// <summary>What the batch writes, all of it — the key is refused for any other content.</summary>
    private static string BatchIntent(LiveBetBatch batch)
    {
        var text = new StringBuilder("live bets round ").Append(batch.RoundId.ToString(CultureInfo.InvariantCulture));
        foreach (var request in batch.Requests)
        {
            text.Append(CultureInfo.InvariantCulture, $"|{request.RequestId:N}:{request.LoginId}:{request.PlayerId}");
            foreach (var line in request.Lines)
            {
                text.Append(CultureInfo.InvariantCulture, $":{line.Gate}={line.Amount}");
            }
        }

        return text.ToString();
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds (the driver, the narration, the tests)
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<LiveBetRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {RoundColumns} FROM game.live_bet_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The game's round of ours on a Dealer round, if any.</summary>
    public async Task<LiveBetRoundRecord?> ReadRoundOfSessionAsync(short gameId, long sessionId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT {RoundColumns} FROM game.live_bet_round AS r WHERE r.game_id = $1 AND r.session_id = $2", QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(sessionId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The game's newest round of ours.</summary>
    public async Task<LiveBetRoundRecord?> ReadLatestRoundAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT {RoundColumns} FROM game.live_bet_round AS r WHERE r.game_id = $1 ORDER BY r.id DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a player holds on each gate of a round, and the round's result for them once settled.</summary>
    public async Task<LivePlayerStanding> ReadPlayerStandingAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        var held = await ReadHeldAsync(dataSource, roundId, [playerId], cancellationToken).ConfigureAwait(false);
        await using var command = dataSource.CreateCommand(
            "SELECT p.stake, p.returned, p.rake FROM game.live_bet_player AS p WHERE p.round_id = $1 AND p.player_id = $2", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new LivePlayerStanding(StakesOf(held, playerId), reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2))
            : new LivePlayerStanding(StakesOf(held, playerId), 0, null, null);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task<short> GameOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT r.game_id FROM game.live_bet_round AS r WHERE r.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as short?
            ?? throw new InvalidOperationException($"Live round {roundId} does not exist.");
    }

    private async Task<IReadOnlyDictionary<long, AccountId>> MainsOfAsync(long roundId, List<long> players, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, players, cancellationToken).ConfigureAwait(false);
        if (mains.Count != players.Count)
        {
            throw new InvalidOperationException(
                $"Live round {roundId}: players without a main account: {string.Join(", ", players.Where(p => !mains.ContainsKey(p)))}.");
        }

        return mains;
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.player_id FROM game.live_bet_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var players = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            players.Add(reader.GetInt64(0));
        }

        return players;
    }

    private static async Task<Dictionary<long, long>> ReadPositionsAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand("SELECT p.player_id, p.stake FROM game.live_bet_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    private static async Task<List<LiveStake>> ReadStakesAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand("SELECT b.player_id, b.gate, b.amount FROM game.live_bet AS b WHERE b.round_id = $1 ORDER BY b.id");
        command.Parameters.Add(Bigint(roundId));
        var stakes = new List<LiveStake>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            stakes.Add(new LiveStake(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
        }

        return stakes;
    }

    private static async Task WriteResultsAsync(LedgerTransactionContext context, long roundId, LiveSettlementResult settled, CancellationToken cancellationToken)
    {
        await using var write = context.CreateCommand(
            """
            UPDATE game.live_bet_player AS p
               SET returned = v.returned, rake = v.rake
              FROM unnest($2::bigint[], $3::bigint[], $4::bigint[]) AS v(player_id, returned, rake)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """);
        write.Parameters.Add(Bigint(roundId));
        write.Parameters.Add(Bigints(settled.Players.Select(p => p.PlayerId)));
        write.Parameters.Add(Bigints(settled.Players.Select(p => p.Returned)));
        write.Parameters.Add(Bigints(settled.Players.Select(p => p.Rake)));
        var written = await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (written != settled.Players.Count)
        {
            throw new InvalidOperationException($"Live round {roundId}: {written} results written for {settled.Players.Count} players.");
        }
    }

    private const string HeldSql =
        "SELECT b.player_id, b.gate, sum(b.amount)::bigint FROM game.live_bet AS b WHERE b.round_id = $1 AND b.player_id = ANY ($2) GROUP BY b.player_id, b.gate";

    private static async Task<Dictionary<(long PlayerId, short Gate), long>> ReadHeldAsync(
        LedgerTransactionContext context, long roundId, List<long> players, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(HeldSql);
        return await ReadHeldAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Dictionary<(long PlayerId, short Gate), long>> ReadHeldAsync(
        NpgsqlDataSource dataSource, long roundId, List<long> players, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(HeldSql);
        return await ReadHeldAsync(command, roundId, players, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Dictionary<(long PlayerId, short Gate), long>> ReadHeldAsync(
        NpgsqlCommand command, long roundId, List<long> players, CancellationToken cancellationToken)
    {
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigints(players));
        var held = new Dictionary<(long PlayerId, short Gate), long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            held[(reader.GetInt64(0), reader.GetInt16(1))] = reader.GetInt64(2);
        }

        return held;
    }

    private static Dictionary<short, long> StakesOf(Dictionary<(long PlayerId, short Gate), long> held, long playerId) =>
        held.Where(h => h.Key.PlayerId == playerId).ToDictionary(h => h.Key.Gate, h => h.Value);

    /// <summary>Each of the logins that is live now, with its player.</summary>
    private static async Task<Dictionary<long, long>> ReadLiveLoginsAsync(
        LedgerTransactionContext context, IEnumerable<long> logins, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var live = new Dictionary<long, long>();
        await using var command = context.CreateCommand(
            $"""
            SELECT l.id, l.player_id
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1) AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        command.Parameters.Add(Bigints(logins));
        command.Parameters.Add(Timestamp(now));
        command.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            live.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return live;
    }

    private const string RoundColumns =
        "r.id, r.game_id, r.session_id, r.status, r.opens_at, r.closes_at, r.dealer_closes_at, r.closed_at, r.settled_at, r.voided_at, r.void_reason, r.result_raw";

    private const string ReturnedColumns =
        "id, game_id, session_id, status, opens_at, closes_at, dealer_closes_at, closed_at, settled_at, voided_at, void_reason, result_raw";

    private static async Task<LiveBetRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? RoundOf(reader) : null;
    }

    /// <summary>The round of a row whose first columns are <see cref="RoundColumns"/>.</summary>
    private static LiveBetRoundRecord RoundOf(NpgsqlDataReader reader)
    {
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);
        return new LiveBetRoundRecord(
            reader.GetInt64(0),
            reader.GetInt16(1),
            reader.GetInt64(2),
            (LiveBetRoundStatus)reader.GetInt16(3),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetFieldValue<DateTimeOffset>(5),
            reader.GetFieldValue<DateTimeOffset>(6),
            MaybeAt(7),
            MaybeAt(8),
            MaybeAt(9),
            reader.IsDBNull(10) ? null : (LiveVoidReason)reader.GetInt16(10),
            reader.IsDBNull(11) ? null : reader.GetString(11));
    }

    /// <summary>The lease fence: the game's lease is held, by this holder, at this epoch, now.</summary>
    internal static string HeldBy(string holder, string epoch, string game) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {game} AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp())
        """;

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    internal static void AddLease(NpgsqlCommand command, LiveLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(lease.GameId));
    }

    private static long Milliseconds(TimeSpan span) => checked((long)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<short> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.ToArray() };

    private static NpgsqlParameter Uuids(IEnumerable<Guid> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The live round transition did not apply.");

    /// <summary>The round names a player the settlement or refund did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The live round changed after its accounts to lock were read.");

    /// <summary>Every request of a batch was refused or already in: the work rolls back, the ledger applies nothing.</summary>
    private sealed class NothingTakenException(LiveBetBatchOutcome outcome) : Exception("No request of the batch was taken.")
    {
        public LiveBetBatchOutcome Outcome { get; } = outcome;
    }
}

/// <summary>A player in a round: what they hold on each gate, their stake, and — once settled — what was returned and the rake.</summary>
public sealed record LivePlayerStanding(IReadOnlyDictionary<short, long> Stakes, long Stake, long? Returned, long? Rake);
