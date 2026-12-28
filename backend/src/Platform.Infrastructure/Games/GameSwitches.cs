using System.Data;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games;

/// <summary>
/// A game's switch as its row has it (game.game_switch, V012): open or closed, and who last changed it. (The card
/// tables' contract carries the two fields it needs as Platform.Infrastructure.Tables.GameSwitch.)
/// </summary>
public sealed record GameSwitchRow(short GameId, bool Open, DateTimeOffset ChangedAt, string ChangedBy, string? Note);

/// <summary>
/// How a game stands, for an operator: its switch, whose its lease is, and its newest round — read in one statement, at
/// one reading of the database's clock (the worker's <c>game-status</c>). Ages are in seconds, as that clock had them.
/// </summary>
/// <param name="Lease">Null for a game without a lease row.</param>
/// <param name="Round">Null before the game's first round.</param>
/// <param name="SwitchChangedSecondsAgo">Since the switch last changed.</param>
public sealed record GameStatus(DateTimeOffset At, GameSwitchRow Switch, GameStatusLease? Lease, GameStatusRound? Round, double SwitchChangedSecondsAgo)
{
    /// <summary>A live game's rhythm (its rounds in game.live_bet_round); null for every other game, and before its first round.</summary>
    public GameStatusCadence? Cadence { get; init; }

    /// <summary>What a driver's turn may add to the schedule before the round it opens is there to be read.</summary>
    private const double DriverTurnSeconds = 2;

    /// <summary>
    /// Whether the host that drives the game does NOT know its switch — a game host of before V012, whose statement
    /// that opens a round carries no such condition: the first rollout that brings the switch, between its migrator
    /// and its colour switch, or one that stopped there (review P5.6 round 4, M4-2). Three answers, read from the
    /// switch and the game's newest round alone (round 5, D5-1) — nothing of the lease:
    /// <list type="bullet">
    /// <item><b>true</b> — the switch is CLOSED, the newest round opened AFTER it was closed, and that round is still
    ///   live or a next one could still open by its schedule (its paying time, and a driver's turn). The evidence
    ///   EXPIRES: "a round opened after the close" is a fact about that round, and says something of the driver only
    ///   for as long as a driver that ignores the switch would still be at work on it.</item>
    /// <item><b>false</b> — the switch is open (there is nothing to know); or it is closed and the time by which a
    ///   driver that ignores it would have opened a round has passed, with none opened: whoever drives honours the
    ///   switch. That includes the round that DID open after the close, once it has ended and none followed in its
    ///   schedule — the new colour that took over and stopped the game, or a round whose opening was in flight when
    ///   the close committed (D4-4).</item>
    /// <item><b>null</b> — cannot tell yet: the switch was closed too recently for a round to have been due
    ///   (<see cref="TellAfterSeconds"/> says when it can). Not "the driver knows".</item>
    /// </list>
    /// What it cannot see: that nobody drives at all (no round opens then either: <see cref="GameStatusLease.Held"/>
    /// says so), and a driver that ignores the switch and opens its next round more than a turn late.
    /// </summary>
    public bool? SwitchUnknownToDriver
    {
        get
        {
            if (Switch.Open)
            {
                return false;
            }

            if (Round is { OpenedAfterSwitchChanged: true } after)
            {
                return RoundIsLive || after.NextMayOpenInSeconds + DriverTurnSeconds > 0;
            }

            return RoundIsLive || NextRoundDueInSeconds + DriverTurnSeconds > 0 ? null : false;
        }
    }

    /// <summary>
    /// For how long <see cref="SwitchUnknownToDriver"/> is still "cannot tell yet": until a host that does NOT know the
    /// switch would have opened its next round — the newest round's schedule, never before the switch was closed —
    /// and a driver's turn. Null whenever it can tell. (Zero while a round that should have ended is still live.)
    /// </summary>
    public double? TellAfterSeconds => SwitchUnknownToDriver is null ? Math.Max(0, NextRoundDueInSeconds + DriverTurnSeconds) : null;

    private bool RoundIsLive => Round is { Status: 1 or 2 or 5 };

    // When the round after the newest one is due by the schedule — but a driver had no switch to ignore before the
    // switch was closed: no earlier than that.
    private double NextRoundDueInSeconds => Math.Max(Round?.NextMayOpenInSeconds ?? double.NegativeInfinity, -SwitchChangedSecondsAgo);
}

/// <param name="Held">Not expired: its holder may act.</param>
/// <param name="HeldSeconds">
/// Since its holder took it — the stamp a round's close is held to; null when it never was taken, or was held before the
/// stamp existed. Not "since its epoch began": a holder that asks again for the lease it has moves the epoch, not this.
/// </param>
/// <param name="ExpiresInSeconds">Until it runs out; negative once it has.</param>
public sealed record GameStatusLease(string? HolderHost, long Epoch, bool Held, bool Offered, double? HeldSeconds, double? ExpiresInSeconds);

/// <param name="Status">The round's status code (1 open, 2 closed, 3 settled, 4 voided, 5 frozen to be refunded).</param>
/// <param name="AgeSeconds">Since the round last moved: opened, closed, settled or refunded.</param>
/// <param name="ClosesInSeconds">Until betting closes; negative once that time has passed.</param>
/// <param name="OpenedAfterSwitchChanged">The round opened after the game's switch last changed.</param>
/// <param name="NextMayOpenInSeconds">
/// Until the round after this one may open by the schedule: this one's paying time after its close (its close time,
/// while it takes bets); the instant of a refund; now, for a round frozen to be refunded. Zero or less once that time
/// has come.
/// </param>
public sealed record GameStatusRound(
    long Sid, short Status, double AgeSeconds, double ClosesInSeconds, bool OpenedAfterSwitchChanged, double NextMayOpenInSeconds)
{
    /// <summary>
    /// Until the latest instant the round's own schedule lets it stand in its state, where that may pass the deploy's probe's floor by design:
    /// Aviator's flight (game.aviator_round's ends_at while it is closed — the end of a full flight, fixed at the open). Negative once it has
    /// passed; null for every other game and state (docs/VAN-HANH.md, the game probe).
    /// </summary>
    public double? DeadlineInSeconds { get; init; }
}

/// <summary>
/// How long a live game's round usually waits, over its newest 200 rounds (docs/VAN-HANH.md, the deploy's game probe): its
/// threshold for "no round has followed" is the rhythm of its own Dealer, not one number for every table.
/// </summary>
/// <param name="Rounds">The settled rounds among them — what the two waits are read from (a voided round has neither).</param>
/// <param name="ClosedSeconds">The 95th percentile of closed → settled: the wait for the Dealer's result. Null without a settled round.</param>
/// <param name="SettledSeconds">The 95th percentile of settled → the next round's opening. Null without a settled round that has a next.</param>
public sealed record GameStatusCadence(int Rounds, double? ClosedSeconds, double? SettledSeconds);

/// <summary>What a game's host asks of its switch: may this game open a round.</summary>
public interface IGameSwitches
{
    /// <summary>The game's switch; null for a game without a row — which opens no round either.</summary>
    Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken);
}

/// <summary>
/// The operator's switches (docs/THIET-KE-P5.md §4.14): one row per game, read by the game's host and set by the
/// worker's command — built once for every game. The RULE is not here: it is a condition of each game's own statement
/// that opens a round (<see cref="IsOpen"/>), so the database refuses a round of a closed game whoever asks.
/// </summary>
public sealed class GameSwitchStore(NpgsqlDataSource dataSource) : IGameSwitches
{
    /// <summary>What a read of the switch is given: one row by its key, asked from a driver's turn (<see cref="BoundedStatements"/>).</summary>
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(2);

    private const string Columns = "s.game_id, s.open, s.changed_at, s.changed_by, s.note";

    /// <summary>
    /// The condition a game's opening statement carries: the game <paramref name="game"/> (a parameter, or a column) has
    /// a switch, and it is open. A game without a row opens nothing.
    /// </summary>
    public static string IsOpen(string game) =>
        $"EXISTS (SELECT 1 FROM game.game_switch AS sw WHERE sw.game_id = {game} AND sw.open)";

    public async Task<GameSwitchRow?> ReadAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT {Columns} FROM game.game_switch AS s WHERE s.game_id = $1", Quick);
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadSwitch(reader, 0) : null;
    }

    /// <summary>
    /// Which of these games are open now, in one statement (the lobby's Live tables: SimmsJsonRest.LiveCasino). A game without a row is
    /// not among them, as <see cref="IsOpen"/> has it.
    /// </summary>
    public async Task<IReadOnlySet<short>> OpenAmongAsync(IReadOnlyCollection<short> games, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(games);
        await using var command = dataSource.CreateCommand("SELECT s.game_id FROM game.game_switch AS s WHERE s.game_id = ANY ($1) AND s.open", Quick);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = games.ToArray() });
        var open = new HashSet<short>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            open.Add(reader.GetInt16(0));
        }

        return open;
    }

    /// <summary>
    /// Opens or closes a game — the worker's command, nobody else. Returns the row before and after, and how the game
    /// stands with the row as this leaves it (read in the same transaction: a command that cannot read it has not
    /// changed the switch either); null for a game without a row (a game is added by its migration, never by this).
    /// Asked for the state the row already has, it changes NOTHING: who closed the game and when stays who and when,
    /// however often the command is repeated.
    /// </summary>
    public async Task<(GameSwitchRow Before, GameSwitchRow After, GameStatus Status)?> SetAsync(
        short gameId, bool open, string by, string? note, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        var toggled = await ToggleAsync(connection, transaction, gameId, open, by, note, cancellationToken).ConfigureAwait(false);
        if (toggled is null)
        {
            return null;
        }

        // The operator's view, read in the same transaction (a command that cannot read it has not changed the switch
        // either). A no-op flip leaves the row as it was, so its transaction is rolled back — who closed the game and when
        // stays who and when, however often the command is repeated.
        var status = await ReadStatusAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false);
        var (before, after, changed) = toggled.Value;
        if (changed)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return (before, after, status);
    }

    /// <summary>
    /// The switch toggle itself, in the CALLER's transaction and reaching no table but game.game_switch: locks the row,
    /// and writes the new state only if it must change. Returns the row before and after (equal, Changed false, when it
    /// is already in the wanted state) and whether it changed; null for a game with no switch row. The caller owns the
    /// transaction and reads any status (or writes any audit) it wants alongside — so <see cref="SetAsync"/> (the worker)
    /// and the admin panel open and close a game through the IDENTICAL statement, one path, without the admin role needing
    /// to read the lease or round tables.
    /// </summary>
    internal static async Task<(GameSwitchRow Before, GameSwitchRow After, bool Changed)?> ToggleAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, bool open, string by, string? note, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(by);
        GameSwitchRow before;
        await using (var read = new NpgsqlCommand($"SELECT {Columns} FROM game.game_switch AS s WHERE s.game_id = $1 FOR UPDATE", connection, transaction))
        {
            read.Parameters.Add(Smallint(gameId));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            before = ReadSwitch(reader, 0);
        }

        if (before.Open == open)
        {
            return (before, before, false);
        }

        GameSwitchRow after;
        await using (var update = new NpgsqlCommand(
            $"""
            UPDATE game.game_switch AS s
               SET open = $2, changed_at = clock_timestamp(), changed_by = $3, note = $4
             WHERE s.game_id = $1
            RETURNING {Columns}
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Smallint(gameId));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = open });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by.Trim() });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = string.IsNullOrWhiteSpace(note) ? DBNull.Value : note.Trim() });
            await using var reader = await update.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"The switch of game {gameId} was locked and is gone.");
            }

            after = ReadSwitch(reader, 0);
        }

        return (before, after, true);
    }

    /// <summary>The switch, the lease and the newest round of a game, of one instant; null for a game without a switch.</summary>
    public async Task<GameStatus?> ReadStatusAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(StatusSql, Quick);
        return await ReadStatusAsync(command, gameId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The same, inside the transaction that has just written — or found — the switch: the row is there.</summary>
    private static async Task<GameStatus> ReadStatusAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(StatusSql, connection, transaction);
        return await ReadStatusAsync(command, gameId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"The switch of game {gameId} was locked and is gone.");
    }

    // One statement, one reading of the clock. The round that follows may open the paying time after this one's close —
    // its close time while it still takes bets — and at once after a refund (the driver's own schedule). A game's rounds
    // live in ONE table: Tài Xỉu's in game.round; Sicbo's (V014) in game.sicbo_round, its number as the session, its
    // status codes the same (1 open, 2 closed, 3 settled, 4 voided, 5 frozen to be refunded), the next round due at its
    // ends_at (SicboDriver opens it there). Read without Sicbo's table, a running Sicbo read "no round" — the deploy's
    // game probe failed on it once game 407 was opened (2026-10-12). Bầu Cua's (V021) are in game.baucua_round, in Sicbo's
    // shape (BauCuaDriver opens the next at its ends_at, at once after a refund); left out, game 16 read "no round" the
    // same way once it was opened (2026-10-15). Xóc Đĩa's (V023) are in game.xocdia_round, the same codes and the same
    // ends_at, but in FOUR rooms at once, each numbering its own rounds: its newest round is the one opened last in any room
    // (the highest id, not the highest gn), and gn — the number players see in its room — is shown. Its rooms share one
    // schedule, so that round's ends_at is the latest any room's next round is due at. Rồng Hổ's (V100) are in
    // game.rongho_round, in Bầu Cua's shape. Lô Đề's draws (V130) are in game.lode_draw, the same codes but no 5 (a draw
    // is voided straight from 1 or 2), in several streams or stations at once: its newest is the draw opened last (the
    // highest id, which stands for the session), and the next is due at its close — a stream opens its next draw as one
    // closes. A draw of Siêu Tốc MD5 only scheduled (status 0, V680: a ticket was bought ahead of it) is not one opened: it is passed
    // over. Baccarat's (V150) are in game.baccarat_round, Roulette's (V190) in game.roulette_round, in Bầu Cua's shape. Aviator's (V200) are in game.aviator_round, the
    // same codes, ends_at the latest a full flight can end. Sun Rồng's (V230) are in game.sunrong_round, in Bầu Cua's shape (ends_at
    // fixed at the close, the wheel's spin known). Blackjack's (V160) are in game.blackjack_round, its codes told as these (everything
    // dealt is "closed"), in twelve rooms of which one always plays, so its newest moves: the next is due when its phase ends, or its results do.
    // Xèng's (V250) are in game.xeng_round, in Roulette's shape; its ends_at is written at the close, as long as the result needs.
    // Kỳ Lân's (V290) are in game.qilin_round, in Sun Rồng's shape (ends_at moved at the close when the round pops).
    // Keno's (V240) are in game.keno_round, in Roulette's shape. Keno 2415's (V690) in game.keno_twenty_of_eighty_round, the same codes, numbered
    // per table (counter): its newest is the one opened last in any table (the highest id), and the next is due at its ends_at.
    // Number Game 609's (V900) in game.number_game_round, numbered per table (counter), its newest the one opened last in any of its six
    // tables: a round of three windows, so its state is its WINDOWS' — open while one takes bets, "closed" while one holds a ball that is
    // not paid — and it closes next at the first window still to run. The next round is due at its ends_at.
    // Bát Môn's (V750) in game.batmon_round, the same codes, numbered by counter (the client's sid); the next is due at its ends_at (moved
    // 5 s later at the close when the round pops). Tam Hoa's (V790) in game.tamhoa_round, in Bát Môn's shape (its ends_at never moves).
    // Hắc Hồng's (V920) in game.hachong_round, in Bát Môn's shape, and Long Tu's (V940) in game.longtu_round, in Tam Hoa's. Cò Quay Nga's
    // (V930) in game.russianroulette_round: its ends_at is written at the close, so an open round is next due at its settlement. Hắc Hồng
    // was opened before it was read here, and the deploy's probe failed on it (2026-12-27).
    // Xì Dách's (V260) are in game.xidach_round, its codes told as these: 1 betting is open; 2 drawing and 3 the dealer's turn are
    // "closed" (everything dealt); 4 settled and 5 ended with nobody staked are settled; 6 voided. Its tables play at once, one of
    // them always, so its newest moves; betting closes at closes_at, and the next is due at its ends_at, or at its next step until then.
    // Poker AOF's hands (V310) are in game.poker_hand, its codes told as these: 1 acting is open, 2 closed, 3 settled; never voided. A
    // hand is dealt only where two players sit: a table nobody sits at has none.
    // Cờ Úp's (V330) are in game.coup_round, its codes told as these: 1 played and 2 ended are "closed" (both stakes held from the start);
    // 3 settled, 4 voided. Its tables play when two players sit, so its newest is the one numbered last; it is due to end at the latest when
    // both banks are spent after the 3-second preparing phase, or at once when it has ended.
    // The nine live games' (V356) are in game.live_bet_round, numbered by the Dealer's session: the codes are the usual five; an open
    // round is next due at its close, a closed one waits for the Dealer's result, at the latest the default void-after of ten minutes
    // (docs/THIET-KE-LIVE.md §5.6).
    // A game with a round table of its own is read
    // here, or it does not move for the probe (GameStatusCoverageTests).
    // A round's deadline, deadline_at (the probe's threshold, docs/VAN-HANH.md): the latest its own schedule lets it stand in its state, where that
    // may be longer than the probe's floor of 30 s by design — Aviator's flight alone (status 2, taking off or flying): its ends_at, fixed at the
    // open, the end of a full flight, which says nothing of the crash. NULL for every other table and state: their next move is due within the
    // floor, or — a live game's — is the Dealer's, held to its rhythm (c) instead.
    // A live game's rhythm, c (the probe's threshold, docs/VAN-HANH.md): over its newest 200 rounds — the only table read for it, so a game
    // whose rounds are not the live ones has no row of c — the 95th percentile of closed → settled (the Dealer's result) and of settled →
    // the next round's opening; a voided round has neither wait, and the newest has no next.
    internal const string StatusSql = $"""
        WITH clock AS (SELECT clock_timestamp() AS at)
        SELECT {Columns}, clock.at,
               l.game_id IS NOT NULL, l.holder_host, l.epoch, l.expires_at > clock.at, l.offered,
               CASE WHEN l.acquired_at > '-infinity' THEN extract(epoch FROM clock.at - l.acquired_at)::float8 END,
               CASE WHEN l.expires_at > '-infinity' THEN extract(epoch FROM l.expires_at - clock.at)::float8 END,
               r.sid, r.status,
               extract(epoch FROM clock.at - coalesce(r.voided_at, r.settled_at, r.closed_at, r.opens_at))::float8,
               extract(epoch FROM r.closes_at - clock.at)::float8,
               r.opens_at > s.changed_at,
               CASE r.status
                    WHEN 4 THEN extract(epoch FROM r.voided_at - clock.at)::float8
                    WHEN 5 THEN 0
                    ELSE extract(epoch FROM r.next_at - clock.at)::float8
               END,
               extract(epoch FROM clock.at - s.changed_at)::float8,
               c.rounds, c.closed_wait, c.settled_wait,
               extract(epoch FROM r.deadline_at - clock.at)::float8
          FROM clock
         CROSS JOIN game.game_switch AS s
          LEFT JOIN game.lease AS l ON l.game_id = s.game_id
          LEFT JOIN LATERAL (
                    (SELECT n.sid, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at,
                            coalesce(n.closed_at, n.closes_at) + n.pay_ms * interval '1 millisecond' AS next_at, NULL::timestamptz AS deadline_at
                       FROM game.round AS n WHERE n.game_id = s.game_id ORDER BY n.sid DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.sicbo_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.baucua_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.xocdia_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.rongho_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.id, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.closes_at, NULL::timestamptz
                       FROM game.lode_draw AS n WHERE n.game_id = s.game_id AND n.status <> 0 ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.baccarat_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.roulette_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, CASE WHEN n.status = 2 THEN n.ends_at END
                       FROM game.aviator_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.sunrong_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.xeng_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, CASE n.status WHEN 1 THEN 1 WHEN 6 THEN 3 WHEN 7 THEN 5 WHEN 8 THEN 4 ELSE 2 END::smallint,
                            n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, coalesce(n.ends_at, n.phase_ends_at), NULL::timestamptz
                       FROM game.blackjack_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.keno_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.keno_twenty_of_eighty_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter,
                            CASE WHEN n.status = 1 AND EXISTS (SELECT 1 FROM game.number_game_segment AS w
                                                                WHERE w.round_id = n.id AND w.status = 2) THEN 2::smallint
                                 ELSE n.status END,
                            n.opens_at,
                            coalesce((SELECT min(w.closes_at) FROM game.number_game_segment AS w
                                       WHERE w.round_id = n.id AND w.status IN (0, 1)),
                                     (SELECT max(w.closes_at) FROM game.number_game_segment AS w WHERE w.round_id = n.id)),
                            (SELECT max(w.closed_at) FROM game.number_game_segment AS w WHERE w.round_id = n.id),
                            n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.number_game_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.batmon_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.tamhoa_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.hachong_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, coalesce(n.ends_at, n.settles_at), NULL::timestamptz
                       FROM game.russianroulette_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.counter, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.longtu_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at, n.ends_at, NULL::timestamptz
                       FROM game.qilin_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, CASE n.status WHEN 1 THEN 1 WHEN 4 THEN 3 WHEN 5 THEN 3 WHEN 6 THEN 4 ELSE 2 END::smallint,
                            n.opens_at, n.closes_at, CASE WHEN n.status <> 1 THEN n.closes_at END, n.settled_at, n.voided_at,
                            coalesce(n.ends_at, CASE WHEN n.status = 1 THEN n.closes_at ELSE n.host_at END), NULL::timestamptz
                       FROM game.xidach_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, n.status, n.opened_at, coalesce(n.turn_ends_at, n.acting_from), n.closed_at, n.settled_at, NULL::timestamptz,
                            coalesce(n.ends_at, n.turn_ends_at, n.acting_from), NULL::timestamptz
                       FROM game.poker_hand AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.gn, CASE n.status WHEN 3 THEN 3 WHEN 4 THEN 4 ELSE 2 END::smallint,
                            n.started_at, n.started_at, n.started_at, n.settled_at, n.voided_at,
                            coalesce(n.ended_at, n.started_at + (3000 + 2 * n.bank_ms) * interval '1 millisecond'), NULL::timestamptz
                       FROM game.coup_round AS n WHERE n.game_id = s.game_id ORDER BY n.gn DESC LIMIT 1)
                    UNION ALL
                    (SELECT n.session_id, n.status, n.opens_at, n.closes_at, n.closed_at, n.settled_at, n.voided_at,
                            CASE WHEN n.status = 1 THEN n.closes_at ELSE n.closes_at + interval '10 minutes' END, NULL::timestamptz
                       FROM game.live_bet_round AS n WHERE n.game_id = s.game_id ORDER BY n.id DESC LIMIT 1)
                    LIMIT 1) AS r ON true
          LEFT JOIN LATERAL (
                    SELECT count(w.closed_wait)::int AS rounds,
                           percentile_cont(0.95) WITHIN GROUP (ORDER BY w.closed_wait) AS closed_wait,
                           percentile_cont(0.95) WITHIN GROUP (ORDER BY w.settled_wait) AS settled_wait
                      FROM (SELECT extract(epoch FROM x.settled_at - x.closed_at)::float8 AS closed_wait,
                                   extract(epoch FROM lead(x.opens_at) OVER (ORDER BY x.id) - x.settled_at)::float8 AS settled_wait
                              FROM (SELECT b.id, b.opens_at, b.closed_at, b.settled_at
                                      FROM game.live_bet_round AS b WHERE b.game_id = s.game_id ORDER BY b.id DESC LIMIT 200) AS x) AS w
                    HAVING count(*) > 0) AS c ON true
         WHERE s.game_id = $1
        """;

    private static async Task<GameStatus?> ReadStatusAsync(NpgsqlCommand command, short gameId, CancellationToken cancellationToken)
    {
        command.Parameters.Add(Smallint(gameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        double? Seconds(int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetDouble(ordinal);
        var lease = reader.GetBoolean(6)
            ? new GameStatusLease(
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetInt64(8), reader.GetBoolean(9), reader.GetBoolean(10), Seconds(11), Seconds(12))
            : null;
        var round = reader.IsDBNull(13)
            ? null
            : new GameStatusRound(
                reader.GetInt64(13), reader.GetInt16(14), reader.GetDouble(15), reader.GetDouble(16), reader.GetBoolean(17), reader.GetDouble(18))
            {
                DeadlineInSeconds = Seconds(23),
            };
        return new GameStatus(reader.GetFieldValue<DateTimeOffset>(5), ReadSwitch(reader, 0), lease, round, reader.GetDouble(19))
        {
            Cadence = reader.IsDBNull(20) ? null : new GameStatusCadence(reader.GetInt32(20), Seconds(21), Seconds(22)),
        };
    }

    private static GameSwitchRow ReadSwitch(NpgsqlDataReader reader, int first) => new(
        reader.GetInt16(first),
        reader.GetBoolean(first + 1),
        reader.GetFieldValue<DateTimeOffset>(first + 2),
        reader.GetString(first + 3),
        reader.IsDBNull(first + 4) ? null : reader.GetString(first + 4));

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };
}
