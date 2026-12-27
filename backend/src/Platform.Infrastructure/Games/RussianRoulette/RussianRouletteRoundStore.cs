using System.Data;
using System.Globalization;
using Games.RussianRoulette;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>
/// Russian Roulette's rounds in the database (V930; docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7, §8): the round IS its row. Every transition is an UPDATE
/// conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the lease epoch the driver holds;
/// transitions that move money do it in the same ledger transaction (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition
/// that does not apply returns false and changes nothing: the caller reads the round again and decides from what it finds. The pattern is
/// Bát Môn 601's store.
/// </summary>
/// <remarks>
/// A house game: every bet stands alone against house_capital. A round is COMMITTED at its open — its outcome drawn (who fires first and
/// which chamber is live), a key, and the hash 8005 publishes (<see cref="Commitment"/>) — and its close lays the outcome shown: the draw,
/// or what a lever laid, marked with where it came from (<see cref="ResultSource"/>; the lead, 2026-12-27). Nothing changes once betting has
/// stopped: the close locks the round FOR UPDATE, which waits for every request in flight (each holds the row FOR SHARE) and none can
/// follow, so the levers and the jackpot see every bet. The money is computed at the settlement from the frozen bets with
/// <see cref="RoundRules.Settle"/>. Times that decide a round are the database's (<c>clock_timestamp()</c>).
/// <para>
/// 🔴 The draw and the key are the host's alone until the round is settled: every read here hands a round over through
/// <see cref="RoundColumns"/>, which carries the outcome, its source, the reels and the key only from status 3 on and never the draw. Only
/// the close reads the draw, in its own transaction.
/// </para>
/// <para>
/// The close also writes <c>ends_at</c>: the client's show runs 28 to 48.5 seconds by the live chamber and 7 more when the round pops
/// (<see cref="RoundSchedule.ShowsFor"/>), so when the round ends is not known when it opens.
/// </para>
/// </remarks>
public sealed partial class RussianRouletteRoundStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    TimeProvider time,
    IConfiguration? configuration = null,
    ILogger<RussianRouletteRoundStore>? logger = null) : IRussianRouletteRoundStore
{
    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Keno's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    private const short GameId = RussianRouletteGame.GameId;

    /// <summary>The cryptographic source of the draw, the key, the reels and the levers' draws (CLAUDE.md rule 15).</summary>
    private static readonly CryptoRandomSource Drawer = new();

    /// <summary>The close's savepoint before a lever's statements: refused, they are undone and the close goes on without it.</summary>
    private const string LeverSavepoint = "levers";

    /// <summary>The line of levers the database refused, held back (<see cref="LeverLines"/>); none without a logger.</summary>
    private readonly LeverLines? _leverLines = logger is null ? null : new LeverLines(logger);

    /// <summary>Nothing held on any gate: a request's shape is checked against it before anything is read.</summary>
    private static readonly long[] NothingHeld = new long[Entries.All.Count];

    /// <summary>The schedule rounds open on: the game's, or a test's own.</summary>
    public RoundSchedule Schedule { get; init; } = RoundSchedule.Game;

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as Bát Môn's, for this game and its own rounds)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the lease when it is free — expired, offered by a draining holder while no open round is past its close, or held by this
    /// same host — and bumps the epoch. Asked again by the holder id the row still names, it keeps the stamp of its first acquisition.
    /// Null when another host holds it.
    /// </summary>
    public async Task<RussianRouletteLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.lease AS l
               SET holder_host = $2, holder_id = $3, epoch = l.epoch + 1,
                   acquired_at = CASE WHEN l.holder_id = $3 THEN l.acquired_at ELSE clock.at END,
                   expires_at = clock.at + $4 * interval '1 millisecond', offered = false
              FROM clock
             WHERE l.game_id = $1
               AND (l.expires_at <= clock.at OR l.holder_host = $2 OR (l.offered AND {NoCloseOverdue}))
            RETURNING l.epoch
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new RussianRouletteLease(host, holderId, epoch)
            : null;
    }

    public async Task<bool> RenewLeaseAsync(RussianRouletteLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    public async Task<bool> OfferLeaseAsync(RussianRouletteLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand($"UPDATE game.lease AS l SET offered = true WHERE {LeaseRow}", QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading rounds
    // ---------------------------------------------------------------------------------------------------------------------

    public async Task<RussianRouletteStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns},
                   l.holder_host, l.holder_id, l.epoch, l.acquired_at, l.expires_at, l.offered, clock_timestamp()
              FROM game.lease AS l
              LEFT JOIN LATERAL (SELECT newest.* FROM game.russianroulette_round AS newest
                                  WHERE newest.game_id = l.game_id
                                  ORDER BY newest.counter DESC LIMIT 1) AS r ON true
             WHERE l.game_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Game {GameId} has no lease row: V930 inserts it.");
        }

        const int Lease = RoundColumnCount;
        var holder = reader.IsDBNull(Lease)
            ? null
            : new RussianRouletteLease(reader.GetString(Lease), reader.GetGuid(Lease + 1), reader.GetInt64(Lease + 2));
        return new RussianRouletteStanding(
            holder,
            reader.GetFieldValue<DateTimeOffset>(Lease + 3),
            reader.GetFieldValue<DateTimeOffset>(Lease + 4),
            reader.GetBoolean(Lease + 5),
            reader.IsDBNull(0) ? null : ReadRound(reader),
            reader.GetFieldValue<DateTimeOffset>(Lease + 6));
    }

    public async Task<RussianRouletteRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.game_id = $1 ORDER BY r.counter DESC LIMIT 1", QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RussianRouletteRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectRound} WHERE r.id = $1 AND r.game_id = $2", QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Transitions
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens the game's next round, COMMITTED: number one above its last (the client's sid, which must rise by exactly one), the schedule
    /// laid on the database's clock, the outcome drawn now with a key, and the hash of the two (<see cref="Commitment.Of"/>) that 8005
    /// publishes (contract §7). The number is read first, since the hash names it; the insert stands only while it is still the next. Null
    /// when it cannot: the lease is not held, the switch is closed, the newest round is still live, or it was settled and its show has not
    /// ended on the database's clock, or another open took the number. No escrow account is opened here: the first bet opens it.
    /// </summary>
    public async Task<RussianRouletteRoundRecord?> OpenAsync(RussianRouletteLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        long counter;
        await using (var next = dataSource.CreateCommand(
            "SELECT coalesce(max(p.counter), 0) + 1 FROM game.russianroulette_round AS p WHERE p.game_id = $1", QuickStatement))
        {
            next.Parameters.Add(Smallint(GameId));
            counter = Convert.ToInt64(await next.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        // Who fires first is a coin toss and which chamber is live is one of six, both drawn evenly: the twelve outcomes are equally likely.
        var drawn = Outcome.Of(Entries.Colours[Drawer.NextBelow(Entries.Colours.Count)], Drawer.NextBelow(Entries.Chambers) + Entries.FirstChamber);
        var key = Commitment.DrawKey(Drawer);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at),
            opened AS (
                INSERT INTO game.russianroulette_round (game_id, counter, rules_version, opens_at, closes_at, settles_at, drawn_starter, drawn_chamber, result_key, md5)
                SELECT $3, $6, $7,
                       clock.at, clock.at + $4 * interval '1 millisecond', clock.at + $5 * interval '1 millisecond',
                       $8, $9, $10, $11
                  FROM clock
                 WHERE {HeldBy(null, "$1", "$2", "$3")}
                   AND {GameSwitchStore.IsOpen("$3")}
                   AND (SELECT coalesce(max(p.counter), 0) + 1 FROM game.russianroulette_round AS p WHERE p.game_id = $3) = $6
                   AND NOT EXISTS (SELECT 1
                                     FROM (SELECT p.status, p.ends_at
                                             FROM game.russianroulette_round AS p
                                            WHERE p.game_id = $3
                                            ORDER BY p.counter DESC
                                            LIMIT 1) AS last
                                    WHERE last.status IN ({(short)RussianRouletteRoundStatus.Open}, {(short)RussianRouletteRoundStatus.Closed}, {(short)RussianRouletteRoundStatus.Voiding})
                                       OR (last.status = {(short)RussianRouletteRoundStatus.Settled} AND clock.at < last.ends_at))
                ON CONFLICT DO NOTHING
                RETURNING *)
            SELECT {RoundColumns} FROM opened AS r
            """);
        AddLease(command, lease);
        command.Parameters.Add(Integer(Milliseconds(Schedule.Closes)));
        command.Parameters.Add(Integer(Milliseconds(Schedule.Settles)));
        command.Parameters.Add(Bigint(counter));
        command.Parameters.Add(Smallint(Paytable.Version));
        command.Parameters.Add(Smallint(checked((short)drawn.Starter)));
        command.Parameters.Add(Smallint(checked((short)drawn.Chamber)));
        command.Parameters.Add(Text(key));
        command.Parameters.Add(Text(Commitment.Of(counter, drawn, key)));
        return await ReadRoundAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes betting (1 → 2) and writes the outcome shown, where it came from, the jackpot's reels and when the show ends — no money moves. The round is locked
    /// FOR UPDATE, which waits for every request in flight (each holds the row FOR SHARE) and none can follow; its draw is read there, in
    /// this transaction alone. In this one transaction, in this order (contract §7, §8.3; docs/THIET-KE-HU.md §7):
    /// <list type="number">
    /// <item>while public sign-up is closed (the lab, docs/TINH-NANG-CHO-PHEP.md), the game's pending set result (taken FOR UPDATE SKIP
    /// LOCKED, marked applied);</item>
    /// <item>with the jackpot on (<see cref="JackpotSwitch"/>), the round goes into the pool — its bets and what the virtual table showed
    /// (<paramref name="shown"/>) — and its ask is decided
    /// (<see cref="JackpotStore.CloseRoundWithinAsync(NpgsqlConnection, NpgsqlTransaction, short, long, long, long, IReadOnlyDictionary{int, IReadOnlyList{JackpotStake}}, bool, JackpotClose, Func{int, IReadOnlyList{int}}, CancellationToken)"/>,
    /// version 2: shared to every wallet and every shown name on the asked gate — the names never paid; cancelled by a set result or by
    /// nobody there); popped, the live chamber is its gate — the starter stays as drawn, so the colour follows the hand that fires first — and
    /// the three reels the round's own picture. <paramref name="shown"/> null — the host cannot say who else stands on the gate —: the step is
    /// passed by, nothing goes into the pool and the next close cancels the ask;</item>
    /// <item>otherwise, while sign-up is closed and the round has bets, auto-lose (game.result_control): of the twelve outcomes one the house
    /// keeps most on;</item>
    /// <item>otherwise the outcome drawn at the open.</item>
    /// </list>
    /// The reels of a round that did not pop are drawn here, never all three alike. A lever's statement the database refused rolls back to
    /// its savepoint and the close goes on without it: a lever is never in the way of the close. The jackpot's part is not a lever: failing,
    /// it throws and nothing closes. Not closed when the round is not open, not yet due on the database's clock, or the lease is not held —
    /// or was taken only AFTER the close time: no driver was there, and the round is refunded (<see cref="FreezeMissedCloseAsync"/>).
    /// </summary>
    public async Task<RussianRouletteClose> CloseAsync(
        RussianRouletteLease lease, long roundId, JackpotClose? shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var levers = configuration is not null && IdentityOptions.RegistrationClosed(configuration);
        var jackpotOn = configuration is not null && JackpotSwitch.Read(configuration, GameId).On;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long counter;
        Outcome drawn;
        await using (var locking = new NpgsqlCommand(
            $"""
            SELECT r.counter, r.drawn_starter, r.drawn_chamber
              FROM game.russianroulette_round AS r
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)RussianRouletteRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
               FOR UPDATE OF r
            """,
            connection,
            transaction))
        {
            AddLease(locking, lease);
            locking.Parameters.Add(Bigint(roundId));
            await using var row = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return RussianRouletteClose.NotClosed;
            }

            counter = row.GetInt64(0);
            drawn = Outcome.Of(row.GetInt16(1), row.GetInt16(2));
        }

        // 1. The set result.
        Outcome? outcome = null;
        ResultSource? source = null;
        long? appliedOverride = null;
        if (levers)
        {
            (outcome, appliedOverride) = await PullLeverAsync<(Outcome?, long?)>(
                    transaction, roundId, (null, null), ct => PullSetResultAsync(connection, transaction, ct), cancellationToken)
                .ConfigureAwait(false);
            source = outcome is null ? null : ResultSource.AdminSet;
        }

        // 2. The jackpot: the pool grows by the round, and the ask is decided — over every wallet and shown name on its gate.
        JackpotPop? decided = null;
        if (jackpotOn && shown is not null)
        {
            var wallets = await ReadWalletsByGateAsync(connection, transaction, roundId, cancellationToken).ConfigureAwait(false);
            decided = await JackpotStore.CloseRoundWithinAsync(
                    connection,
                    transaction,
                    GameId,
                    roundId,
                    counter,
                    wallets.Values.SelectMany(stakes => stakes).Sum(stake => stake.Amount),
                    wallets,
                    forced: source is ResultSource.AdminSet,
                    shown,
                    gate => JackpotReels.Pop(Outcome.Of(drawn.Starter, gate)).Values,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        JackpotReels reels;
        if (decided is { Status: JackpotPopStatus.Popped } pop)
        {
            // The ask's gate is the chamber (1..6, V931's CHECK); who fires first stays as drawn, so the picture's colour follows it.
            outcome = Outcome.Of(drawn.Starter, pop.Gate);
            source = ResultSource.Jackpot;
            reels = JackpotReels.Pop(outcome);
        }
        else
        {
            if (levers && outcome is null)
            {
                // 3. Auto-lose.
                outcome = await PullLeverAsync<Outcome?>(
                        transaction, roundId, null, ct => PullAutoLoseAsync(connection, transaction, roundId, ct), cancellationToken)
                    .ConfigureAwait(false);
                source = outcome is null ? null : ResultSource.AutoLose;
            }

            reels = JackpotReels.Draw(Drawer);
        }

        // 4. The draw of the open.
        if (outcome is null)
        {
            outcome = drawn;
            source = ResultSource.Drawn;
        }

        // When the client's show ends, from the settlement on: the live chamber's length, seven seconds more when the round popped.
        var show = RoundSchedule.ShowsFor(outcome.Chamber, source == ResultSource.Jackpot);
        DateTimeOffset endsAt;
        await using (var close = new NpgsqlCommand(
            $"""
            UPDATE game.russianroulette_round AS r
               SET status = {(short)RussianRouletteRoundStatus.Closed}, closed_at = clock_timestamp(),
                   starter = $5, winner = $6, chamber = $7, result_source = $8, reels = $9,
                   ends_at = r.settles_at + $10 * interval '1 millisecond'
             WHERE r.id = $4 AND r.status = {(short)RussianRouletteRoundStatus.Open} AND r.closes_at <= clock_timestamp()
               AND {HeldBy("r", "$1", "$2", "$3", PresentAtClose)}
            RETURNING r.ends_at
            """,
            connection,
            transaction))
        {
            AddLease(close, lease);
            close.Parameters.Add(Bigint(roundId));
            close.Parameters.Add(Smallint(checked((short)outcome.Starter)));
            close.Parameters.Add(Smallint(checked((short)outcome.Winner)));
            close.Parameters.Add(Smallint(checked((short)outcome.Chamber)));
            close.Parameters.Add(Smallint((short)source!.Value));
            close.Parameters.Add(Smallints(reels.Values));
            close.Parameters.Add(Integer(Milliseconds(show)));
            // Read as DateTimeOffset, never as the scalar's own type: Npgsql hands a timestamptz back as DateTime by default.
            await using var closed = await close.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            endsAt = await closed.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? closed.GetFieldValue<DateTimeOffset>(0)
                : throw new InvalidOperationException($"Russian Roulette round {roundId} was locked to close and did not close.");
        }

        if (appliedOverride is { } overrideId)
        {
            await using var mark = new NpgsqlCommand(
                """
                UPDATE game.russianroulette_result_override
                   SET status = 2, applied_round_id = $2, applied_at = clock_timestamp()
                 WHERE id = $1 AND status = 1
                """,
                connection,
                transaction);
            mark.Parameters.Add(Bigint(overrideId));
            mark.Parameters.Add(Bigint(roundId));
            if (await mark.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Russian Roulette round {roundId}: the set result {overrideId} it laid is no longer pending.");
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new RussianRouletteClose(true, outcome, source, reels, endsAt, decided);
    }

    /// <summary>
    /// One lever's statements under a savepoint: refused by the database, they are undone, the line is said (held back), and
    /// <paramref name="none"/> is the answer — the close goes on without the lever.
    /// </summary>
    private async Task<T> PullLeverAsync<T>(
        NpgsqlTransaction transaction, long roundId, T none, Func<CancellationToken, Task<T>> pull, CancellationToken cancellationToken)
    {
        await transaction.SaveAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
        try
        {
            return await pull(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException error)
        {
            // Said, as Lô Đề's draw says it (LoDeDrawStore): a refusal that lasts (a grant lost) silences every lever of every round.
            await transaction.RollbackAsync(LeverSavepoint, cancellationToken).ConfigureAwait(false);
            _leverLines?.Write(time, error, roundId);
            return none;
        }
    }

    /// <summary>The game's pending set result, locked to be marked applied by this close; none waits — (null, null).</summary>
    private static async Task<(Outcome?, long?)> PullSetResultAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var pending = new NpgsqlCommand(
            """
            SELECT o.id, o.starter, o.chamber
              FROM game.russianroulette_result_override AS o
             WHERE o.game_id = $1 AND o.status = 1
               FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction);
        pending.Parameters.Add(Smallint(GameId));
        await using var row = await pending.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await row.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return (null, null);
        }

        var id = row.GetInt64(0);
        var starter = (int)row.GetInt16(1);
        var chamber = (int)row.GetInt16(2);
        return Entries.IsColour(starter) && Entries.IsChamber(chamber)
            ? (Outcome.Of(starter, chamber), id)
            : throw new InvalidOperationException(
                $"Russian Roulette's set result {id} names starter {starter} and chamber {chamber}: V930's CHECK keeps them to the game's.");
    }

    /// <summary>Auto-lose's dial (game.result_control), only with bets in the round: struck, one of the outcomes the house keeps most on.</summary>
    private static async Task<Outcome?> PullAutoLoseAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        var bets = await ReadPlacedBetsAsync(new NpgsqlCommand(RoundBetsSql, connection, transaction), roundId, cancellationToken).ConfigureAwait(false);
        if (bets.Count == 0)
        {
            return null;
        }

        int percent;
        await using (var control = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction))
        {
            control.Parameters.Add(Smallint(GameId));
            // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4).
            percent = Convert.ToInt32(await control.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        return AutoLose.Strikes(percent, Drawer.NextBelow(100)) ? AutoLose.Worst(bets, Drawer) : null;
    }

    /// <summary>Every wallet's stake on each gate of the round — one per player and gate, with its name — for the jackpot's shares (§5).</summary>
    private static async Task<Dictionary<int, IReadOnlyList<JackpotStake>>> ReadWalletsByGateAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long roundId, CancellationToken cancellationToken)
    {
        await using var bets = new NpgsqlCommand(
            """
            SELECT b.entry, b.player_id, pl.display_name, sum(b.amount)::bigint
              FROM game.russianroulette_bet AS b
              JOIN identity.player AS pl ON pl.id = b.player_id
             WHERE b.round_id = $1
             GROUP BY b.entry, b.player_id, pl.display_name
             ORDER BY b.entry, b.player_id
            """,
            connection,
            transaction);
        bets.Parameters.Add(Bigint(roundId));
        var byGate = new Dictionary<int, List<JackpotStake>>();
        await using (var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var gate = (int)reader.GetInt16(0);
                if (!byGate.TryGetValue(gate, out var stakes))
                {
                    byGate[gate] = stakes = [];
                }

                stakes.Add(new JackpotStake(reader.GetInt64(1), reader.GetString(2), reader.GetInt64(3), Wallet: true));
            }
        }

        return byGate.ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)gate.Value);
    }

    /// <summary>Freezes an open round to void it (1 → 5) when the game stops with nobody to hand it to, while it is NOT YET due to close.</summary>
    public async Task<bool> FreezeForVoidAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            UPDATE game.russianroulette_round AS r
               SET status = {(short)RussianRouletteRoundStatus.Voiding}, closed_at = clock.at
              FROM clock
             WHERE r.id = $4 AND r.status = {(short)RussianRouletteRoundStatus.Open} AND r.closes_at > clock.at
               AND {HeldBy("r", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Freezes an open round whose close was MISSED (1 → 5): the lease was taken after the close time; refunded, never played late.</summary>
    public async Task<bool> FreezeMissedCloseAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.russianroulette_round AS r
               SET status = {(short)RussianRouletteRoundStatus.Voiding}, closed_at = clock_timestamp()
             WHERE r.id = $4 AND r.status = {(short)RussianRouletteRoundStatus.Open} AND {HeldBy("r", "$1", "$2", "$3", AbsentAtClose)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed round (2 → 3) at its settlement time on the database's clock. A popped round's real players are paid their shares
    /// first, in a transfer of its own keyed by the pop (<see cref="JackpotStore.PayWalletSharesAsync"/>: sent again, applied once), and the
    /// round settles only once it is — what tells a player its balance afterwards reads the share in it (docs/THIET-KE-HU.md §6). Then ONE
    /// ledger transaction: the escrow pays every winning bet its printed odds (a gunman 2×, a chamber 6×), house_capital takes what is left
    /// or pays what is missing, and each player's return is written. The money is computed here from the frozen bets and the outcome the row
    /// has held since its close, after
    /// checking that the escrow holds every stake and that the bets and the positions agree player by player. True when this call — or an
    /// earlier attempt under the same key — settled it; false when it is not closed, not yet due, the lease is not held, or the round's
    /// players changed after this call first looked.
    /// </summary>
    public Task<bool> SettleAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: true, cancellationToken);

    /// <summary>Refunds every stake of a frozen round (5 → 4) in ONE ledger transaction, with the same escrow check.</summary>
    public Task<bool> VoidAsync(RussianRouletteLease lease, long roundId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, roundId, settle: false, cancellationToken);

    private async Task<bool> PayOutAsync(RussianRouletteLease lease, long roundId, bool settle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var (from, to) = settle
            ? (RussianRouletteRoundStatus.Closed, RussianRouletteRoundStatus.Settled)
            : (RussianRouletteRoundStatus.Voiding, RussianRouletteRoundStatus.Voided);
        var stampColumn = settle ? "settled_at" : "voided_at";

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(roundId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Only a closed round pops, and only a closed round settles: its real players' shares first (none without a pop).
        if (settle)
        {
            await JackpotStore.PayWalletSharesAsync(dataSource, ledger, GameId, roundId, cancellationToken).ConfigureAwait(false);
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadPlayersOfRoundAsync(roundId, cancellationToken).ConfigureAwait(false);
        var transition = $"""
            UPDATE game.russianroulette_round AS r
               SET status = {(short)to}, {stampColumn} = clock_timestamp()
             WHERE r.id = $4 AND r.game_id = $3 AND r.status = {(short)from} AND {HeldBy("r", "$1", "$2", "$3")}
               {(settle ? "AND r.settles_at <= clock_timestamp()" : string.Empty)}
            """;

        if (seen.Count == 0)
        {
            // Nobody bet: no money to move. The statement itself requires it, so a round with a position never ends here.
            await using var command = dataSource.CreateCommand(
                $"{transition} AND NOT EXISTS (SELECT 1 FROM game.russianroulette_round_player AS p WHERE p.round_id = r.id)");
            AddLease(command, lease);
            command.Parameters.Add(Bigint(roundId));
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Russian Roulette round {roundId}: players without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, roundId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var round = roundId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"russianroulette:{(settle ? "settle" : "void")}:{round}");
        var reference = new LedgerReference(LedgerReferenceKind.RussianRouletteRound, roundId);
        var intent = $"russianroulette round {round} {(settle ? "settle" : "void")}";

        try
        {
            await ledger.PostWithinLockedAsync(
                    key,
                    settle ? TransactionKind.Settle : TransactionKind.VoidRefund,
                    reference,
                    intent,
                    toLock,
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

                        // The transition holds the round row and the round was frozen before it: no bet can be written any more. THIS read
                        // is what the round ends with, and what is paid.
                        var positions = await ReadPositionsAsync(context, roundId, ct).ConfigureAwait(false);
                        foreach (var player in positions.Keys)
                        {
                            if (!mains.ContainsKey(player))
                            {
                                throw new LockListOutdatedException();
                            }
                        }

                        var staked = positions.Values.Sum();
                        if (balances[escrow] != staked)
                        {
                            throw new RussianRouletteEscrowMismatchException(roundId, $"the escrow holds {balances[escrow]} for {staked} staked");
                        }

                        return settle
                            ? await SettlementPostingsAsync(context, roundId, positions, mains, escrow, house ?? throw new InvalidOperationException("A settlement locks the house capital."), ct).ConfigureAwait(false)
                            : VoidPostings(positions, mains, escrow);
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

    private static async Task<IEnumerable<Posting>> SettlementPostingsAsync(
        LedgerTransactionContext context,
        long roundId,
        Dictionary<long, long> positions,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        // The outcome the close wrote — the one shown, whatever laid it. Read after the transition, which holds the row.
        Outcome outcome;
        await using (var command = context.CreateCommand(
            $"""
            SELECT r.starter, r.winner, r.chamber
              FROM game.russianroulette_round AS r
             WHERE r.id = $1 AND r.status = {(short)RussianRouletteRoundStatus.Settled}
            """))
        {
            command.Parameters.Add(Bigint(roundId));
            await using var row = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            outcome = await row.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? Outcome.OfWire([row.GetInt16(0), row.GetInt16(1), row.GetInt16(2)])
                : throw new RussianRouletteEscrowMismatchException(roundId, "a settled round has no outcome");
        }

        var bets = await ReadPlacedBetsAsync(context.CreateCommand(RoundBetsSql), roundId, cancellationToken).ConfigureAwait(false);
        var settlement = RoundRules.Settle(outcome, bets);

        // The bets and the positions are two records of one set of stakes: they agree player by player, or nothing is paid.
        var stakes = bets.GroupBy(bet => bet.PlayerId).ToDictionary(player => player.Key, player => player.Sum(bet => bet.Amount));
        if (stakes.Count != positions.Count
            || stakes.Any(player => !positions.TryGetValue(player.Key, out var stake) || stake != player.Value)
            || settlement.Staked != positions.Values.Sum())
        {
            throw new RussianRouletteEscrowMismatchException(roundId, "the bets and the positions do not hold the same stakes");
        }

        var players = positions.Keys.Order().ToList();
        await using (var write = context.CreateCommand(
            """
            UPDATE game.russianroulette_round_player AS p
               SET returned = v.returned
              FROM unnest($2::bigint[], $3::bigint[]) AS v(player_id, returned)
             WHERE p.round_id = $1 AND p.player_id = v.player_id
            """))
        {
            write.Parameters.Add(Bigint(roundId));
            write.Parameters.Add(Bigints(players));
            write.Parameters.Add(Bigints(players.Select(player => settlement.ReturnedByPlayer[player])));
            var written = await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != players.Count)
            {
                throw new InvalidOperationException($"Russian Roulette round {roundId}: {written} returns written for {players.Count} players.");
            }
        }

        var postings = new List<Posting>(players.Count + 2) { new(escrow, -settlement.Staked) };
        postings.AddRange(players.Where(player => settlement.ReturnedByPlayer[player] > 0)
            .Select(player => new Posting(mains[player], settlement.ReturnedByPlayer[player])));
        if (settlement.HouseNet != 0)
        {
            // What the round did not pay out goes to the house; what it paid beyond its stakes comes from the house.
            postings.Add(new Posting(house, settlement.HouseNet));
        }

        return postings;
    }

    private static List<Posting> VoidPostings(Dictionary<long, long> positions, IReadOnlyDictionary<long, AccountId> mains, AccountId escrow)
    {
        var postings = positions.Select(p => new Posting(mains[p.Key], p.Value)).ToList();
        postings.Add(new Posting(escrow, -positions.Values.Sum()));
        return postings;
    }

    private async Task<bool> NotYetDueAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.russianroulette_round AS r
                            WHERE r.id = $1 AND r.status = {(short)RussianRouletteRoundStatus.Closed} AND r.settles_at > clock_timestamp())
            """);
        command.Parameters.Add(Bigint(roundId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets: a request (11002: one gate; 11010: several), taken or refused whole, each its own ledger transaction
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes one request as ONE ledger transaction (contract §5, §6.2): the player's main account and the round's escrow are locked — a player's
    /// requests go one at a time —; the round is read FOR SHARE (a close waits for this request, or this request finds the round closed)
    /// and must take bets now on the database's clock; the login must be live and the player's; what the player holds on each gate, read
    /// under the lock, with the request must stay within <see cref="BetAdmission"/>; the balance read under its lock must cover the whole
    /// request. The coins move from the player to the escrow with the bets, and the position grows by them. A refusal applies nothing. A
    /// first attempt: resend a request whose outcome was not known by <see cref="PlaceBetAgainAsync"/>.
    /// </summary>
    public Task<RussianRouletteBetOutcome> PlaceBetAsync(RussianRouletteBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: false, cancellationToken);

    /// <summary>
    /// <see cref="PlaceBetAsync"/> under the request id of an attempt whose outcome was not known, without its look before the ledger. That
    /// look reads the round outside the transaction: a first attempt still committing past the close time is not seen there, and the request
    /// would be told refused while its coins are in the escrow (CLAUDE.md rule 10). The ledger claims the key before anything else, so this
    /// waits for that attempt, then answers the bets it took — or decides afresh under the round's lock.
    /// </summary>
    public Task<RussianRouletteBetOutcome> PlaceBetAgainAsync(RussianRouletteBetRequest request, CancellationToken cancellationToken) =>
        PlaceAsync(request, resend: true, cancellationToken);

    private async Task<RussianRouletteBetOutcome> PlaceAsync(RussianRouletteBetRequest request, bool resend, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Stakes);

        // The request's own shape — gates, each once, amounts — refuses it before anything is read: nothing held makes no difference there.
        if (BetAdmission.Check(request.Stakes, NothingHeld) is { } shape)
        {
            return Refused(shape, null);
        }

        // A first attempt on a round of another game, or on one not taking bets, gains nothing — not even its escrow account. The request's
        // transaction decides again under the round's lock. A resend never looks: what this look tells of it is not the truth.
        if (!resend && !await TakesBetsAsync(request.RoundId, cancellationToken).ConfigureAwait(false))
        {
            return Refused(BetRefusal.BettingClosed, null);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [request.PlayerId], cancellationToken).ConfigureAwait(false);
        var main = mains.TryGetValue(request.PlayerId, out var found)
            ? found
            : throw new InvalidOperationException($"Player {request.PlayerId} has no main account.");
        var escrow = await ledger.EnsureAccountAsync(AccountKind.RussianRouletteRoundEscrow, request.RoundId, cancellationToken).ConfigureAwait(false);
        var total = request.Total;
        var key = IdempotencyKey.From($"russianroulette:bet:{request.RequestId:N}");
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"russianroulette bet {request.RequestId:N} round {request.RoundId} login {request.LoginId} player {request.PlayerId} {string.Join(",", request.Stakes.OrderBy(stake => stake.Entry).Select(stake => $"{stake.Entry}:{stake.Amount}"))}");
        var now = time.GetUtcNow();
        IReadOnlyList<RussianRouletteBetRecord> taken = [];
        RussianRouletteHolding? holding = null;
        long? balanceAfter = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.RussianRouletteRound, request.RoundId),
                    intent,
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        (taken, holding, balanceAfter) = ([], null, null);
                        var balance = balances[main];
                        if (!await IsOpenForShareAsync(context, request.RoundId, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(BetRefusal.BettingClosed, balance);
                        }

                        if (!await IsLiveLoginOfAsync(context, request.LoginId, request.PlayerId, now, ct).ConfigureAwait(false))
                        {
                            throw new BetRefusedException(BetRefusal.SessionEnded, balance);
                        }

                        var held = await ReadHoldingWithinAsync(context, request.RoundId, request.PlayerId, ct).ConfigureAwait(false);
                        if (BetAdmission.Check(request.Stakes, held) is { } refusal)
                        {
                            throw new BetRefusedException(refusal, balance);
                        }

                        if (balance < total)
                        {
                            throw new BetRefusedException(BetRefusal.InsufficientFunds, balance);
                        }

                        taken = await WriteBetsAsync(context, request, ct).ConfigureAwait(false);

                        // 🔴 Read AFTER the write, in the same transaction: the answer (8002) carries the player's own stake on every gate
                        // and the TABLE's — the client sets both labels from it (GbTableGameBetItem:65-78) — so it must hold the bets just
                        // taken. Adding them to `held` by hand would leave the table's and the bettors' out.
                        holding = await ReadGatesWithinAsync(context, request.RoundId, request.PlayerId, ct).ConfigureAwait(false);
                        balanceAfter = balance - total;
                        return [new Posting(main, -total), new Posting(escrow, total)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return new RussianRouletteBetOutcome(
                    RussianRouletteBetVerdict.Taken,
                    null,
                    taken.Count > 0 ? taken : throw new InvalidOperationException("An applied request left no row."),
                    holding,
                    balanceAfter);
            }

            var already = await ReadBetsAsync(request.RequestId, cancellationToken).ConfigureAwait(false);
            return new RussianRouletteBetOutcome(
                RussianRouletteBetVerdict.AlreadyTaken,
                null,
                already.Count > 0 ? already : throw new InvalidOperationException($"Russian Roulette request {request.RequestId:N} is in the ledger and not in the round."),
                null,
                null);
        }
        catch (BetRefusedException refused)
        {
            return Refused(refused.Refusal, refused.Balance);
        }
    }

    private static RussianRouletteBetOutcome Refused(BetRefusal refusal, long? balance) =>
        new(RussianRouletteBetVerdict.Refused, refusal, [], null, balance);

    /// <summary>The bets taken under a request, by gate; empty when none were.</summary>
    public async Task<IReadOnlyList<RussianRouletteBetRecord>> ReadBetsAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectBet} WHERE b.request_id = $1 ORDER BY {GateOrder}", QuickStatement);
        command.Parameters.Add(Uuid(requestId));
        var bets = new List<RussianRouletteBetRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            bets.Add(ReadBet(reader));
        }

        return bets;
    }

    public async Task<RussianRouletteHolding> ReadHoldingAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(GatesSql, QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        return await ReadGatesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RussianRouletteTable> ReadTableAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT b.entry, sum(b.amount)::bigint, count(DISTINCT b.player_id)::int,
                   (SELECT count(*) FROM game.russianroulette_round_player AS p WHERE p.round_id = $1)::int
              FROM game.russianroulette_bet AS b
             WHERE b.round_id = $1
             GROUP BY b.entry
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        var stakes = new long[Entries.All.Count];
        var playersOn = new int[Entries.All.Count];
        var players = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var at = Entries.IndexOf(reader.GetInt16(0));
            stakes[at] = reader.GetInt64(1);
            playersOn[at] = reader.GetInt32(2);
            players = reader.GetInt32(3);
        }

        return new RussianRouletteTable(stakes, playersOn, players);
    }

    public async Task<IReadOnlyDictionary<long, RussianRoulettePlayerReturn>> ReadReturnsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT p.player_id,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled} THEN coalesce(p.returned, 0) ELSE 0 END,
                   CASE WHEN r.status = {(short)RussianRouletteRoundStatus.Settled}
                        THEN coalesce((SELECT sum(s.won)
                                         FROM game.jackpot_pop AS j
                                         JOIN game.jackpot_share AS s ON s.pop_id = j.id
                                        WHERE j.game_id = $2 AND j.round_id = p.round_id AND j.status = {(short)JackpotPopStatus.Popped}
                                          AND s.wallet AND s.player_id = p.player_id), 0)
                        ELSE 0 END::bigint
              FROM game.russianroulette_round_player AS p
              JOIN game.russianroulette_round AS r ON r.id = p.round_id
             WHERE p.round_id = $1
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        var returns = new Dictionary<long, RussianRoulettePlayerReturn>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            returns.Add(reader.GetInt64(0), new RussianRoulettePlayerReturn(reader.GetInt64(1), reader.GetInt64(2)));
        }

        return returns;
    }

    /// <summary>A look that locks nothing: the round is this game's and takes bets now, on the database's clock.</summary>
    private async Task<bool> TakesBetsAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT EXISTS (SELECT 1 FROM game.russianroulette_round AS r WHERE r.id = $1 AND r.game_id = $2 AND {TakingBets})",
            QuickStatement);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// The round, read FOR SHARE — the lock a request holds, so a close waits for it or it finds the round closed: whether it takes bets now
    /// on the database's clock.
    /// </summary>
    private static async Task<bool> IsOpenForShareAsync(LedgerTransactionContext context, long roundId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"SELECT {TakingBets} FROM game.russianroulette_round AS r WHERE r.id = $1 AND r.game_id = $2 FOR SHARE");
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Smallint(GameId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>The login is live now and is the player's (<see cref="LoginStateSql"/>, the application's clock).</summary>
    private static async Task<bool> IsLiveLoginOfAsync(
        LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $4 AND {LoginStateSql.IsLive("$2", "$3")})
            """);
        command.Parameters.Add(Bigint(loginId));
        command.Parameters.Add(Timestamp(now));
        command.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        command.Parameters.Add(Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>What the player holds on each gate, read in the request's transaction — after its main account's lock.</summary>
    private static async Task<long[]> ReadHoldingWithinAsync(LedgerTransactionContext context, long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(HoldingSql);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        var gates = new long[Entries.All.Count];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            gates[Entries.IndexOf(reader.GetInt16(0))] = reader.GetInt64(1);
        }

        return gates;
    }

    /// <summary>The answer's eight gates, read in the request's transaction once its bets are written.</summary>
    private static async Task<RussianRouletteHolding> ReadGatesWithinAsync(
        LedgerTransactionContext context, long roundId, long playerId, CancellationToken cancellationToken)
    {
        await using var command = context.CreateCommand(GatesSql);
        command.Parameters.Add(Bigint(roundId));
        command.Parameters.Add(Bigint(playerId));
        return await ReadGatesAsync(command, cancellationToken).ConfigureAwait(false);
    }

    private const string HoldingSql =
        "SELECT b.entry, sum(b.amount)::bigint FROM game.russianroulette_bet AS b WHERE b.round_id = $1 AND b.player_id = $2 GROUP BY b.entry";

    /// <summary>Every gate of a round: what player $2 holds on it, what the table holds, and how many bet it.</summary>
    private const string GatesSql =
        """
        SELECT b.entry,
               coalesce(sum(b.amount) FILTER (WHERE b.player_id = $2), 0)::bigint,
               sum(b.amount)::bigint,
               count(DISTINCT b.player_id)::int
          FROM game.russianroulette_bet AS b
         WHERE b.round_id = $1
         GROUP BY b.entry
        """;

    /// <summary>The eight gates of <see cref="GatesSql"/>, in <see cref="Entries.All"/>'s order.</summary>
    private static async Task<RussianRouletteHolding> ReadGatesAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var own = new long[Entries.All.Count];
        var table = new long[Entries.All.Count];
        var bettors = new int[Entries.All.Count];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var at = Entries.IndexOf(reader.GetInt16(0));
            own[at] = reader.GetInt64(1);
            table[at] = reader.GetInt64(2);
            bettors[at] = reader.GetInt32(3);
        }

        return new RussianRouletteHolding(own, table, bettors);
    }

    /// <summary>The player's position grows by the request, and its bets are written, one a gate: the rows they were taken as.</summary>
    private static async Task<IReadOnlyList<RussianRouletteBetRecord>> WriteBetsAsync(
        LedgerTransactionContext context, RussianRouletteBetRequest request, CancellationToken cancellationToken)
    {
        await using (var position = context.CreateCommand(
            """
            INSERT INTO game.russianroulette_round_player AS p (round_id, player_id, stake)
            VALUES ($1, $2, $3)
            ON CONFLICT (round_id, player_id) DO UPDATE SET stake = p.stake + EXCLUDED.stake
            """))
        {
            position.Parameters.Add(Bigint(request.RoundId));
            position.Parameters.Add(Bigint(request.PlayerId));
            position.Parameters.Add(Bigint(request.Total));
            if (await position.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Russian Roulette round {request.RoundId}: the position of player {request.PlayerId} was not written.");
            }
        }

        await using var bets = context.CreateCommand(
            """
            INSERT INTO game.russianroulette_bet AS b (request_id, round_id, player_id, login_id, entry, amount)
            SELECT $1, $2, $3, $4, v.entry, v.amount FROM unnest($5::smallint[], $6::bigint[]) AS v(entry, amount)
            RETURNING b.id, b.request_id, b.round_id, b.player_id, b.entry, b.amount, b.placed_at
            """);
        bets.Parameters.Add(Uuid(request.RequestId));
        bets.Parameters.Add(Bigint(request.RoundId));
        bets.Parameters.Add(Bigint(request.PlayerId));
        bets.Parameters.Add(Bigint(request.LoginId));
        bets.Parameters.Add(Smallints(request.Stakes.Select(stake => stake.Entry)));
        bets.Parameters.Add(Bigints(request.Stakes.Select(stake => stake.Amount)));
        var written = new List<RussianRouletteBetRecord>(request.Stakes.Count);
        await using (var reader = await bets.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                written.Add(ReadBet(reader));
            }
        }

        return written.Count == request.Stakes.Count
            ? [.. written.OrderBy(bet => Entries.IndexOf(bet.Entry))]
            : throw new InvalidOperationException($"Russian Roulette request {request.RequestId:N}: {written.Count} bets written for {request.Stakes.Count} stakes.");
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A round takes bets: open, and the database's clock between its open and its close.</summary>
    private const string TakingBets =
        "r.status = 1 AND clock_timestamp() >= r.opens_at AND clock_timestamp() < r.closes_at";

    /// <summary>
    /// Orders rows by gate the way <see cref="Entries.All"/> does — the two gunmen, then the chambers — so a request's bets read back
    /// (a resend's answer) come in the order <see cref="WriteBetsAsync"/> gave them.
    /// </summary>
    private const string GateOrder = "(CASE b.entry WHEN 10 THEN 0 WHEN 11 THEN 1 ELSE b.entry + 1 END)";

    private const string RoundBetsSql =
        "SELECT b.player_id, b.entry, b.amount FROM game.russianroulette_bet AS b WHERE b.round_id = $1 ORDER BY b.id";

    /// <summary>A round's bets as the rules take them, in placement order.</summary>
    private static async Task<IReadOnlyList<PlacedBet>> ReadPlacedBetsAsync(NpgsqlCommand command, long roundId, CancellationToken cancellationToken)
    {
        await using (command)
        {
            command.Parameters.Add(Bigint(roundId));
            var bets = new List<PlacedBet>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bets.Add(new PlacedBet(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2)));
            }

            return bets;
        }
    }

    private async Task<List<long>> ReadPlayersOfRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT p.player_id FROM game.russianroulette_round_player AS p WHERE p.round_id = $1 ORDER BY p.player_id");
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
        await using var command = context.CreateCommand(
            "SELECT p.player_id, p.stake FROM game.russianroulette_round_player AS p WHERE p.round_id = $1");
        command.Parameters.Add(Bigint(roundId));
        var positions = new Dictionary<long, long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            positions.Add(reader.GetInt64(0), reader.GetInt64(1));
        }

        return positions;
    }

    /// <summary>
    /// 🔴 A round as every read hands it over: the published hash always; the outcome, its source, the reels and the key only once the round
    /// is SETTLED (status 3) — the outcome is told by 8006, after the settlement, and a key told earlier would let the hash be checked
    /// against each of the twelve outcomes before betting closes. The draw is never among them: only the close reads it (contract §7).
    /// </summary>
    internal const string RoundColumns =
        """
        r.id, r.counter, r.status, r.opens_at, r.closes_at, r.settles_at, r.ends_at,
        r.closed_at, r.settled_at, r.voided_at, r.md5,
        CASE WHEN r.status = 3 THEN r.starter END AS shown_starter,
        CASE WHEN r.status = 3 THEN r.winner END AS shown_winner,
        CASE WHEN r.status = 3 THEN r.chamber END AS shown_chamber,
        CASE WHEN r.status = 3 THEN r.result_source END AS shown_source,
        CASE WHEN r.status = 3 THEN r.reels END AS shown_reels,
        CASE WHEN r.status = 3 THEN r.result_key END AS shown_key
        """;

    internal const string SelectRound = $"SELECT {RoundColumns} FROM game.russianroulette_round AS r";

    internal const int RoundColumnCount = 17;

    private static async Task<RussianRouletteRoundRecord?> ReadRoundAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRound(reader) : null;
    }

    /// <summary>A round as <see cref="RoundColumns"/> hands it over.</summary>
    internal static RussianRouletteRoundRecord ReadRound(NpgsqlDataReader reader)
    {
        DateTimeOffset At(int ordinal) => reader.GetFieldValue<DateTimeOffset>(ordinal);
        DateTimeOffset? MaybeAt(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<DateTimeOffset>(ordinal);

        var status = (RussianRouletteRoundStatus)reader.GetInt16(2);
        RussianRouletteReveal? reveal = null;
        if (!reader.IsDBNull(11))
        {
            reveal = new RussianRouletteReveal(
                Outcome.OfWire([reader.GetInt16(11), reader.GetInt16(12), reader.GetInt16(13)]),
                (ResultSource)reader.GetInt16(14),
                JackpotReels.Of([.. reader.GetFieldValue<short[]>(15).Select(symbol => (int)symbol)]),
                reader.GetString(16));
        }

        return new RussianRouletteRoundRecord(
            reader.GetInt64(0),
            reader.GetInt64(1),
            status,
            At(3),
            At(4),
            At(5),
            MaybeAt(6),
            MaybeAt(7),
            MaybeAt(8),
            MaybeAt(9),
            reader.GetString(10),
            reveal);
    }

    internal const string SelectBet =
        "SELECT b.id, b.request_id, b.round_id, b.player_id, b.entry, b.amount, b.placed_at FROM game.russianroulette_bet AS b";

    /// <summary>A bet as its row has it (<see cref="SelectBet"/>'s columns).</summary>
    internal static RussianRouletteBetRecord ReadBet(NpgsqlDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetGuid(1),
        reader.GetInt64(2),
        reader.GetInt64(3),
        reader.GetInt16(4),
        reader.GetInt64(5),
        reader.GetFieldValue<DateTimeOffset>(6));

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters (as Bát Môn's, for game.russianroulette_round)
    // ---------------------------------------------------------------------------------------------------------------------

    private static string HeldBy(string? round, string holder, string epoch, string game, string? and = null) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(round is null ? game : $"{round}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp(){(and is null ? "" : $" AND {and}")})
        """;

    private const string PresentAtClose = "held.acquired_at <= r.closes_at";

    private const string AbsentAtClose = "held.acquired_at > r.closes_at";

    private const string NoCloseOverdue =
        "NOT EXISTS (SELECT 1 FROM game.russianroulette_round AS due WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)";

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    private const string LeaseRow = $"{OwnLeaseRow} AND l.expires_at > clock_timestamp()";

    /// <summary>$1 the holder, $2 the epoch, $3 the game.</summary>
    private static void AddLease(NpgsqlCommand command, RussianRouletteLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Smallints(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.Select(value => checked((short)value)).ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The Russian Roulette round transition did not apply.");

    /// <summary>The frozen round names a player the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The Russian Roulette round changed after its accounts to lock were read.");

    /// <summary>
    /// The line of a close whose levers the database refused, held back (as Bát Môn's): one close a round, a minute or so apart, but a close that
    /// fails after it is tried again each second, and says it again each time. The first is written at once, then at most one each
    /// <see cref="Window"/>, saying how many were held back since the line before.
    /// </summary>
    internal sealed class LeverLines(ILogger logger)
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

        private readonly Lock _lock = new();
        private bool _started;
        private long _nextAt;
        private long _heldBack;

        public void Write(TimeProvider time, PostgresException error, long roundId)
        {
            ArgumentNullException.ThrowIfNull(time);
            ArgumentNullException.ThrowIfNull(error);
            var now = time.GetTimestamp();
            long heldBack;
            lock (_lock)
            {
                if (_started && now < _nextAt)
                {
                    _heldBack++;
                    return;
                }

                _started = true;
                _nextAt = now + (long)(Window.TotalSeconds * time.TimestampFrequency);
                heldBack = _heldBack;
                _heldBack = 0;
            }

            Log.LeversRefused(logger, error, roundId, error.SqlState, heldBack);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette round {RoundId}: the database refused a lever ({SqlState}); closed without it — a set result for it stays pending; {HeldBack} more since the last line")]
        public static partial void LeversRefused(ILogger logger, Exception exception, long roundId, string sqlState, long heldBack);
    }

    /// <summary>A request refused under lock: the work rolls back, the ledger applies nothing.</summary>
    private sealed class BetRefusedException(BetRefusal refusal, long balance) : Exception("The Russian Roulette request was refused.")
    {
        public BetRefusal Refusal { get; } = refusal;

        public long Balance { get; } = balance;
    }
}
