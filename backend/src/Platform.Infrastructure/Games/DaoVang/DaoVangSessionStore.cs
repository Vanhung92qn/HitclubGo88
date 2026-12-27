using System.Globalization;
using Games.DaoVang;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.DaoVang;

/// <summary>
/// Đào Vàng's sessions in the database (docs/cong/go88/HOP-DONG-DAO-VANG.md §4, §8). A session IS its row — the bombs, the rocks
/// broken, the deadline the game takes the money at — so a dropped socket or a restarted host loses nothing, and a frame sent
/// again finds the same board. Every move is an UPDATE conditional on the rocks it leaves broken, checked to touch one row
/// (CLAUDE.md rule 18), in the same database transaction as its money.
/// </summary>
/// <remarks>
/// <para>
/// The escrow holds exactly the stake while the session stands open, and nothing once it has ended. Breaking a rock of gold moves
/// no money at all: only opening a session and ending it are ledger transactions, so a board of nineteen rocks costs two, not
/// twenty. What the session would pay if the money were taken now is kept on the row (<c>held</c>), read from the one paytable the
/// subscribe frame also sends (the lead, 2026-12-27: what the player is shown is what the player is paid).
/// </para>
/// <para>
/// 🔴 No method hands out a rock that is not broken. The bombs are drawn when the session opens and leave the row only in the frame
/// that ends it (§7; CLAUDE.md rule 17).
/// </para>
/// </remarks>
public sealed partial class DaoVangSessionStore(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    BusinessCalendar calendar,
    TimeProvider time,
    IRandomSource randomSource,
    DaoVangOptions options,
    ILogger<DaoVangSessionStore> logger)
{
    private const int UnknownOutcomeAttempts = 3;

    private static readonly TimeSpan UnknownOutcomePause = TimeSpan.FromMilliseconds(200);

    public DaoVangOptions Options => options;

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening a session
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a session and breaks its first rocks in ONE ledger transaction: the stake goes into the session's escrow with the
    /// session's row. One rock is the ordinary mode's first click (the client sends the stake with it, MineSweeperController.ts:569);
    /// a list of them is one turn of the automatic mode, which always ends the session — so that turn's payout is in the same
    /// transaction. A first rock that is a bomb ends it there too. Refused, nothing is written.
    /// </summary>
    public async Task<DaoVangTurn> OpenAsync(
        long playerId,
        long loginId,
        long stake,
        int mines,
        IReadOnlyList<int> cells,
        bool auto,
        Guid watch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cells);
        switch (BetAdmission.Check(stake, mines, cells))
        {
            case TurnVerdict.BadStake:
                return new DaoVangTurn(null, DaoVangRefusal.NotAStake);
            case TurnVerdict.BadMines:
                return new DaoVangTurn(null, DaoVangRefusal.NotAMineCount);
            case TurnVerdict.BadCells:
                return new DaoVangTurn(null, DaoVangRefusal.NotCells);
        }

        if (await ReadOpenAsync(playerId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new DaoVangTurn(null, DaoVangRefusal.AlreadyOpen);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [playerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(playerId, out var main))
        {
            throw new InvalidOperationException($"Player {playerId} has no main account.");
        }

        // 🔴 The admin's lever, read BEFORE the transaction so that a turn sent twice draws the same board and carries the same
        // intent (the ledger's key refuses a second content under one key). It is TAKEN inside the transaction, once.
        var rig = await ReadRigAsync(playerId, stake, mines, cancellationToken).ConfigureAwait(false);
        var layout = Board.Draw(mines, randomSource);
        if (rig.Gold is { } rigged)
        {
            layout = Rigging.RigTo(layout, mines, 0, cells, rigged, randomSource);
        }

        var breaking = SessionRules.Break(layout, mines, [], cells);
        var ended = auto || breaking.Blown;
        var held = SessionRules.Held(stake, mines, breaking.Gold, breaking.Blown);
        var paid = ended ? held : 0;
        var status = breaking.Blown ? SessionStatus.Blown : ended ? SessionStatus.Taken : SessionStatus.Open;

        var id = await NextSessionIdAsync(cancellationToken).ConfigureAwait(false);
        var day = calendar.BusinessDayOf(time.GetUtcNow());
        var now = time.GetUtcNow();
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"dv:bet:{id}"));
        var intent = string.Create(
            CultureInfo.InvariantCulture,
            $"{playerId}|{loginId}|{stake}|{mines}|{layout}|{string.Join(',', breaking.Opened)}|{breaking.Gold}|{(short)status}|{held}|{auto}|{watch:N}|{day:yyyy-MM-dd}|{(short)rig.Source}|{rig.Gold}|{rig.OrderId}");

        // 🔴 The accounts the postings touch, made before the transaction and locked by it: the balance that decides whether the
        // player can afford the stake is read INSIDE the transaction, with the row locked (CLAUDE.md rule 11). A turn that opens
        // and ends at once nets the stake against what it pays, so a purse of nothing would pass the non-negative balance check
        // on a winning board and be refused on a losing one — free digging, winnings only (the lead, 2026-12-27).
        var escrow = await ledger.EnsureAccountAsync(AccountKind.DaoVangSessionEscrow, id, cancellationToken).ConfigureAwait(false);
        var house = ended ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false) : (AccountId?)null;
        AccountId[] locked = house is { } capital ? [main, escrow, capital] : [main, escrow];

        try
        {
            await WithSameKeyAsync(
                    ct => ledger.PostWithinLockedAsync(
                        key,
                        TransactionKind.Bet,
                        new LedgerReference(LedgerReferenceKind.DaoVangSession, id),
                        intent,
                        locked,
                        async (context, balances, inner) =>
                        {
                            if (balances[main] < stake)
                            {
                                throw new OpenRefusedException(DaoVangRefusal.InsufficientFunds);
                            }

                            await EnsureLiveAsync(context, loginId, playerId, now, inner).ConfigureAwait(false);
                            await InsertSessionAsync(context, id, playerId, loginId, stake, mines, layout, breaking, status, held, auto, watch, day, rig, inner)
                                .ConfigureAwait(false);
                            await TakeOrderAsync(context, rig, id, inner).ConfigureAwait(false);
                            if (!ended)
                            {
                                return [new Posting(main, -stake), new Posting(escrow, stake)];
                            }

                            // The turn ended the session it opened: the escrow takes the stake and is emptied again, here, so no
                            // session is ever left holding money nobody will come back for.
                            return
                            [
                                new Posting(main, paid - stake),
                                new Posting(escrow, stake),
                                new Posting(escrow, -stake),
                                new Posting(house!.Value, stake - paid),
                            ];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OpenRefusedException refused)
        {
            return new DaoVangTurn(null, refused.Refusal);
        }
        catch (InsufficientFundsException)
        {
            return new DaoVangTurn(null, DaoVangRefusal.InsufficientFunds);
        }
        catch (PostgresException ex) when (ex is { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "uq_daovang_session_open" })
        {
            // Two first clicks at once: the other's session is the player's session.
            return new DaoVangTurn(null, DaoVangRefusal.AlreadyOpen);
        }

        return new DaoVangTurn(
            new DaoVangMove(
                id,
                stake,
                mines,
                breaking.Opened,
                breaking.Gold,
                held,
                ended,
                breaking.Blown,
                paid,
                ended ? Board.CellsOf(layout) : null,
                ended ? 0 : Milliseconds(options.Hold),
                AutoTaken: false),
            DaoVangRefusal.None);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Breaking a rock
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Breaks one rock of the session this socket holds. Gold: no money moves — the row alone — and the deadline starts again.
    /// A bomb: ONE ledger transaction empties the escrow into the house with the row. The session gone, moved on, or another
    /// socket's is <see cref="DaoVangRefusal.Stale"/>, and nothing is written.
    /// </summary>
    public async Task<DaoVangTurn> BreakAsync(long playerId, int cell, Guid watch, CancellationToken cancellationToken) =>
        await ReadOpenAsync(playerId, cancellationToken).ConfigureAwait(false) is { } row && row.Watch == watch
            ? await BreakRowAsync(row, cell, watch, cancellationToken).ConfigureAwait(false)
            : new DaoVangTurn(null, DaoVangRefusal.Stale);

    /// <summary>
    /// The client's ordinary click (MineSweeperRequestHandle.ts:75-85): it carries the stake and the bomb count every time, and
    /// means "open a session and break this rock" when none stands open, "break this rock" when one does — its stake and bomb
    /// count then being the row's, never the frame's. One read of the row decides which.
    /// </summary>
    public async Task<DaoVangTurn> PlayAsync(
        long playerId,
        long loginId,
        long stake,
        int mines,
        int cell,
        Guid watch,
        CancellationToken cancellationToken)
    {
        if (await ReadOpenAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } open)
        {
            return await OpenAsync(playerId, loginId, stake, mines, [cell], auto: false, watch, cancellationToken).ConfigureAwait(false);
        }

        return open.Watch == watch
            ? await BreakRowAsync(open, cell, watch, cancellationToken).ConfigureAwait(false)
            : new DaoVangTurn(null, DaoVangRefusal.Stale);
    }

    private async Task<DaoVangTurn> BreakRowAsync(SessionRow row, int cell, Guid watch, CancellationToken cancellationToken)
    {
        if (!Board.IsCell(cell) || row.Opened.Contains(cell) || row.Gold >= Board.GoldOf(row.Mines))
        {
            return new DaoVangTurn(null, DaoVangRefusal.NotCells);
        }

        // 🔴 A rigged session deals its UNBROKEN rocks again, here, so the order comes true whichever rock was picked: manual play
        // tells the server nothing when the board is drawn. Every rock already broken keeps what it was (V882 asserts it), and the
        // write below still demands the very layout this decision was made on.
        var layout = row.RigGold is { } rigged
            ? Rigging.Rig(row.Layout, row.Mines, Board.LayoutOf(row.Opened), cell, rigged, randomSource)
            : row.Layout;
        var breaking = SessionRules.Break(layout, row.Mines, row.Opened, [cell]);
        var held = SessionRules.Held(row.Stake, row.Mines, breaking.Gold, breaking.Blown);
        var status = breaking.Blown ? SessionStatus.Blown : SessionStatus.Open;

        // Gold: the row moves on its own, no ledger transaction at all.
        if (!breaking.Blown)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var moved = await MoveAsync(
                    sql => new NpgsqlCommand(sql, connection, transaction),
                    row,
                    layout,
                    breaking,
                    status,
                    held,
                    autoTaken: false,
                    watch,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!moved)
            {
                return new DaoVangTurn(null, DaoVangRefusal.Stale);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new DaoVangTurn(MoveOf(row, layout, breaking, held, ended: false, paid: 0, autoTaken: false), DaoVangRefusal.None);
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.DaoVangSessionEscrow, row.Id, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From(string.Create(CultureInfo.InvariantCulture, $"dv:end:{row.Id}:{row.Opened.Count}:b"));
        var intent = string.Create(CultureInfo.InvariantCulture, $"{cell}|{breaking.Gold}|{row.Stake}");

        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinAsync(
                        key,
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.DaoVangSession, row.Id),
                        intent,
                        async (context, inner) =>
                        {
                            if (!await MoveAsync(context.CreateCommand, row, layout, breaking, status, held, autoTaken: false, watch, inner).ConfigureAwait(false))
                            {
                                throw new StaleSessionException();
                            }

                            return (IEnumerable<Posting>)[new Posting(escrow, -row.Stake), new Posting(house, row.Stake)];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            return posted.Status == PostingStatus.Applied
                ? new DaoVangTurn(MoveOf(row, layout, breaking, held, ended: true, paid: 0, autoTaken: false), DaoVangRefusal.None)
                : new DaoVangTurn(null, DaoVangRefusal.Stale);
        }
        catch (StaleSessionException)
        {
            return new DaoVangTurn(null, DaoVangRefusal.Stale);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Taking the money
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The player's NHẬN: ONE ledger transaction pays what the session holds out of its escrow and gives the house the rest.
    /// The same click twice, within <see cref="DaoVangOptions.Quiet"/>, is answered with the same frame rather than an error.
    /// </summary>
    public async Task<DaoVangTurn> TakeAsync(long playerId, Guid watch, CancellationToken cancellationToken)
    {
        if (await ReadOpenAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } row || row.Watch != watch)
        {
            return await RepeatedTakeAsync(playerId, watch, cancellationToken).ConfigureAwait(false);
        }

        return row.Gold == 0
            ? new DaoVangTurn(null, DaoVangRefusal.NothingToTake)
            : await PayOutAsync(row, watch, autoTaken: false, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DaoVangTurn> PayOutAsync(SessionRow row, Guid? watch, bool autoTaken, CancellationToken cancellationToken)
    {
        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [row.PlayerId], cancellationToken).ConfigureAwait(false);
        var main = mains[row.PlayerId];
        var escrow = await ledger.EnsureAccountAsync(AccountKind.DaoVangSessionEscrow, row.Id, cancellationToken).ConfigureAwait(false);
        var house = await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false);
        var breaking = new Breaking(row.Opened, row.Gold, Blown: false, Cleared: row.Gold == Board.GoldOf(row.Mines));
        var key = IdempotencyKey.From(string.Create(
            CultureInfo.InvariantCulture, $"dv:end:{row.Id}:{row.Opened.Count}:{(watch is null ? 'm' : 'p')}"));
        var intent = string.Create(CultureInfo.InvariantCulture, $"{row.Gold}|{row.Stake}|{row.Held}|{autoTaken}");

        try
        {
            var posted = await WithSameKeyAsync(
                    ct => ledger.PostWithinAsync(
                        key,
                        TransactionKind.Settle,
                        new LedgerReference(LedgerReferenceKind.DaoVangSession, row.Id),
                        intent,
                        async (context, inner) =>
                        {
                            if (!await MoveAsync(context.CreateCommand, row, row.Layout, breaking, SessionStatus.Taken, row.Held, autoTaken, watch, inner).ConfigureAwait(false))
                            {
                                throw new StaleSessionException();
                            }

                            return (IEnumerable<Posting>)
                            [
                                new Posting(escrow, -row.Stake),
                                new Posting(main, row.Held),
                                new Posting(house, row.Stake - row.Held),
                            ];
                        },
                        ct),
                    cancellationToken)
                .ConfigureAwait(false);

            return posted.Status == PostingStatus.Applied
                ? new DaoVangTurn(MoveOf(row, row.Layout, breaking, row.Held, ended: true, paid: row.Held, autoTaken), DaoVangRefusal.None)
                : new DaoVangTurn(null, DaoVangRefusal.Stale);
        }
        catch (StaleSessionException)
        {
            return new DaoVangTurn(null, DaoVangRefusal.Stale);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The clock running out
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The open sessions whose clock has run out, oldest first: what one pass of a host's sweep goes through.</summary>
    public async Task<IReadOnlyList<long>> ReadDueAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.id
              FROM game.daovang_session AS s
             WHERE s.status = {(short)SessionStatus.Open} AND s.deadline_at + $1 * interval '1 millisecond' <= clock_timestamp()
             ORDER BY s.deadline_at
             LIMIT $2
            """);
        command.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        command.Parameters.Add(Integer(options.SweepBatch));
        var due = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            due.Add(reader.GetInt64(0));
        }

        return due;
    }

    /// <summary>
    /// The game taking the money of a session whose clock ran out (the client's <c>aco</c>): the row is read, then moved by an
    /// UPDATE that still demands the session be open, at the same rocks, and past its deadline — so a NHẬN or a rock broken in
    /// between wins and this writes nothing (the lead, 2026-12-27; CLAUDE.md rule 18). A session with no gold is let go to the
    /// house, the stake its loss: there is nothing to pay.
    /// </summary>
    public async Task<DaoVangTaken?> TakeDueAsync(long sessionId, CancellationToken cancellationToken)
    {
        if (await ReadRowAsync(sessionId, cancellationToken).ConfigureAwait(false) is not { Status: SessionStatus.Open, IsDue: true } row)
        {
            return null;
        }

        var taken = await PayOutAsync(row, null, autoTaken: true, cancellationToken).ConfigureAwait(false);
        return taken.Move is { } move ? new DaoVangTaken(row.PlayerId, move) : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// What the subscribe frame shows (§6.1): the session standing open — this socket taking it over, so the one that dropped
    /// cannot move it any more — or else the last one that ended. Null for a player who has never played.
    /// </summary>
    public async Task<DaoVangView?> ClaimAsync(long playerId, Guid watch, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (var claim = new NpgsqlCommand(
            $"""
            UPDATE game.daovang_session AS s
               SET watch_token = $2
             WHERE s.player_id = $1 AND s.status = {(short)SessionStatus.Open}
            RETURNING s.id, s.stake, s.mines, s.opened, s.gold, s.held,
                      greatest(0, extract(epoch FROM s.deadline_at - clock_timestamp()) * 1000)::bigint
            """,
            connection))
        {
            claim.Parameters.Add(Bigint(playerId));
            claim.Parameters.Add(Uuid(watch));
            await using var reader = await claim.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new DaoVangView(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt16(2),
                    CellsOf(reader.GetFieldValue<short[]>(3)),
                    reader.GetInt16(4),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    Ended: false,
                    AutoTaken: false,
                    Paid: 0);
            }
        }

        await using var last = new NpgsqlCommand(
            """
            SELECT s.id, s.stake, s.mines, s.opened, s.gold, s.held, s.auto_taken, s.status
              FROM game.daovang_session AS s
             WHERE s.player_id = $1
             ORDER BY s.id DESC
             LIMIT 1
            """,
            connection);
        last.Parameters.Add(Bigint(playerId));
        await using var ended = await last.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await ended.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var paid = (SessionStatus)ended.GetInt16(7) == SessionStatus.Taken ? ended.GetInt64(5) : 0;
        return new DaoVangView(
            ended.GetInt64(0),
            ended.GetInt64(1),
            ended.GetInt16(2),
            CellsOf(ended.GetFieldValue<short[]>(3)),
            ended.GetInt16(4),
            ended.GetInt64(5),
            RemainingMs: 0,
            Ended: true,
            ended.GetBoolean(6),
            paid);
    }

    /// <summary>
    /// The sessions that last paid out, newest first: the client's list of who else is playing (<c>tPI</c>, §9). Only sessions
    /// that won — a loss would print "0.00x" in the client's factor column (the lead, 2026-12-27).
    /// </summary>
    public async Task<IReadOnlyList<DaoVangPlay>> ReadPlaysAsync(int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.player_id, p.display_name, s.stake, s.held, s.mines, s.gold, s.ended_at
              FROM game.daovang_session AS s
              JOIN identity.player AS p ON p.id = s.player_id
             WHERE s.status = {(short)SessionStatus.Taken} AND s.held > 0
             ORDER BY s.ended_at DESC, s.id DESC
             LIMIT $1
            """);
        command.Parameters.Add(Integer(limit));
        var plays = new List<DaoVangPlay>(limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            plays.Add(new DaoVangPlay(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt64(2),
                reader.GetInt64(3),
                Paytable.FactorOf(reader.GetInt16(4), reader.GetInt16(5)),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return plays;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The writes
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The move's write, by whichever transaction carries it: the row moves only from the rocks it was read at, and only for the
    /// socket holding it — or, for the game's own hand, only once past the deadline. False: it did not stand there any more, and
    /// nothing was written.
    /// </summary>
    private async Task<bool> MoveAsync(
        Func<string, NpgsqlCommand> commandOf,
        SessionRow row,
        int layout,
        Breaking breaking,
        SessionStatus status,
        long held,
        bool autoTaken,
        Guid? watch,
        CancellationToken cancellationToken)
    {
        var whose = watch is null
            ? "clock_timestamp() >= s.deadline_at + $9 * interval '1 millisecond'"
            : "s.watch_token = $8";
        await using var update = commandOf(
            $"""
            UPDATE game.daovang_session AS s
               SET opened = $3, gold = $4, status = $5, held = $6, auto_taken = $7, layout = $12,
                   last_break_at = clock_timestamp(),
                   deadline_at = clock_timestamp() + $10 * interval '1 millisecond',
                   ended_at = CASE WHEN $5 = {(short)SessionStatus.Open} THEN NULL ELSE clock_timestamp() END
             WHERE s.id = $1 AND s.status = {(short)SessionStatus.Open} AND cardinality(s.opened) = $2 AND s.layout = $11 AND {whose}
            """);
        update.Parameters.Add(Bigint(row.Id));
        update.Parameters.Add(Integer(row.Opened.Count));
        update.Parameters.Add(Cells(breaking.Opened));
        update.Parameters.Add(Smallint((short)breaking.Gold));
        update.Parameters.Add(Smallint((short)status));
        update.Parameters.Add(Bigint(held));
        update.Parameters.Add(Boolean(autoTaken));
        update.Parameters.Add(NullableUuid(watch));
        update.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        update.Parameters.Add(Bigint(Milliseconds(options.Hold)));
        // 🔴 The board the decision was made on, and the board it leaves: a rigged session may deal its unbroken rocks again, so the
        // write only lands on the row it read (CLAUDE.md rule 18). An unrigged session writes back the layout it already has.
        update.Parameters.Add(Integer(row.Layout));
        update.Parameters.Add(Integer(layout));
        return await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private async Task InsertSessionAsync(
        LedgerTransactionContext context,
        long id,
        long playerId,
        long loginId,
        long stake,
        int mines,
        int layout,
        Breaking breaking,
        SessionStatus status,
        long held,
        bool auto,
        Guid watch,
        DateOnly day,
        SessionRig rig,
        CancellationToken cancellationToken)
    {
        await using var insert = context.CreateCommand(
            $"""
            INSERT INTO game.daovang_session (id, game_id, player_id, login_id, stake, mines, layout, opened, gold, status, held, auto,
                                              watch_token, deadline_at, business_day, ended_at, rig_gold, rig_id, source)
            SELECT $1, {DaoVangOptions.GameId}, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12,
                   clock_timestamp() + $13 * interval '1 millisecond', $14,
                   CASE WHEN $9 = {(short)SessionStatus.Open} THEN NULL ELSE clock_timestamp() END,
                   $15, $16, $17
             WHERE {GameSwitchStore.IsOpen(DaoVangOptions.GameId.ToString(CultureInfo.InvariantCulture))}
            """);
        insert.Parameters.Add(Bigint(id));
        insert.Parameters.Add(Bigint(playerId));
        insert.Parameters.Add(Bigint(loginId));
        insert.Parameters.Add(Bigint(stake));
        insert.Parameters.Add(Smallint((short)mines));
        insert.Parameters.Add(Integer(layout));
        insert.Parameters.Add(Cells(breaking.Opened));
        insert.Parameters.Add(Smallint((short)breaking.Gold));
        insert.Parameters.Add(Smallint((short)status));
        insert.Parameters.Add(Bigint(held));
        insert.Parameters.Add(Boolean(auto));
        insert.Parameters.Add(Uuid(watch));
        insert.Parameters.Add(Bigint(Milliseconds(options.Hold)));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        insert.Parameters.Add(NullableSmallint(rig.Gold is { } gold ? (short)gold : null));
        insert.Parameters.Add(NullableBigint(rig.OrderId));
        insert.Parameters.Add(Smallint((short)rig.Source));
        if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new OpenRefusedException(DaoVangRefusal.Closed);
        }
    }

    private static async Task EnsureLiveAsync(LedgerTransactionContext context, long loginId, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var login = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")})
            """);
        login.Parameters.Add(Bigint(loginId));
        login.Parameters.Add(Bigint(playerId));
        login.Parameters.Add(Timestamp(now));
        login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
        if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
        {
            throw new OpenRefusedException(DaoVangRefusal.SessionEnded);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The reads behind the writes
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The admin's lever over the session about to open (docs/cong/go88/HOP-DONG-DAO-VANG.md §11): the order waiting for this
    /// player, when one FITS this session — an order naming a bomb count, a stake, or more gold than such a board holds waits
    /// for a session that matches, as game.slot_force and game.plinko_force wait — and otherwise the auto-lose dial, which
    /// blows the FIRST rock (the lead, 2026-12-27: one rock of gold and NHẬN is already a profit). One round trip; the order is
    /// TAKEN later, inside the stake's transaction.
    /// </summary>
    private async Task<SessionRig> ReadRigAsync(long playerId, long stake, int mines, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT f.id, f.gold, coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = $4), 0)
              FROM (VALUES (1)) AS one (x)
              LEFT JOIN game.daovang_force AS f
                     ON f.player_id = $1 AND f.status = 1
                    AND (f.mines IS NULL OR f.mines = $2) AND (f.stake IS NULL OR f.stake = $3)
                    AND (f.gold IS NULL OR f.gold <= $5)
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint((short)mines));
        command.Parameters.Add(Bigint(stake));
        command.Parameters.Add(Smallint(DaoVangOptions.GameId));
        command.Parameters.Add(Smallint((short)Board.GoldOf(mines)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The Đào Vàng lever answered no row at all.");
        }

        if (!reader.IsDBNull(0))
        {
            // The order's own gold, or the whole board when it names none: "let them clear it" needs no bomb count.
            var gold = reader.IsDBNull(1) ? Board.GoldOf(mines) : reader.GetInt16(1);
            return new SessionRig(gold, reader.GetInt64(0), ResultSource.Order);
        }

        // coalesce(smallint, 0) comes back as int4 (the literal 0 is int4).
        var percent = Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture);
        return Rigging.Strikes(percent, randomSource.NextBelow(100))
            ? new SessionRig(0, null, ResultSource.AutoLose)
            : new SessionRig(null, null, ResultSource.Natural);
    }

    /// <summary>
    /// The order taken, in the same transaction as the stake and the session's row, on the condition that it still waits
    /// (CLAUDE.md rule 18): one order is one session's, never two. Gone in between — the admin cancelled it between the read and
    /// the stake — nothing at all is written, and the next click opens an ordinary session.
    /// </summary>
    private static async Task TakeOrderAsync(LedgerTransactionContext context, SessionRig rig, long sessionId, CancellationToken cancellationToken)
    {
        if (rig.OrderId is not { } orderId)
        {
            return;
        }

        await using var take = context.CreateCommand(
            """
            UPDATE game.daovang_force
               SET status = 2, applied_session_id = $2, applied_at = clock_timestamp()
             WHERE id = $1 AND status = 1
            """);
        take.Parameters.Add(Bigint(orderId));
        take.Parameters.Add(Bigint(sessionId));
        if (await take.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new OpenRefusedException(DaoVangRefusal.Stale);
        }
    }

    private Task<SessionRow?> ReadOpenAsync(long playerId, CancellationToken cancellationToken) =>
        ReadAsync($"s.player_id = $1 AND s.status = {(short)SessionStatus.Open}", playerId, cancellationToken);

    private Task<SessionRow?> ReadRowAsync(long sessionId, CancellationToken cancellationToken) =>
        ReadAsync("s.id = $1", sessionId, cancellationToken);

    private async Task<SessionRow?> ReadAsync(string where, long value, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.id, s.player_id, s.stake, s.mines, s.layout, s.opened, s.gold, s.status, s.held, s.auto_taken, s.watch_token,
                   clock_timestamp() >= s.deadline_at + $2 * interval '1 millisecond',
                   s.ended_at IS NOT NULL AND clock_timestamp() < s.ended_at + $3 * interval '1 millisecond',
                   s.rig_gold
              FROM game.daovang_session AS s
             WHERE {where}
            """);
        command.Parameters.Add(Bigint(value));
        command.Parameters.Add(Bigint(Milliseconds(options.SweepMargin)));
        command.Parameters.Add(Bigint(Milliseconds(options.Quiet)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new SessionRow(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.GetInt16(3),
                reader.GetInt32(4),
                CellsOf(reader.GetFieldValue<short[]>(5)),
                reader.GetInt16(6),
                (SessionStatus)reader.GetInt16(7),
                reader.GetInt64(8),
                reader.GetBoolean(9),
                reader.GetGuid(10),
                reader.GetBoolean(11),
                reader.GetBoolean(12),
                reader.IsDBNull(13) ? null : reader.GetInt16(13))
            : null;
    }

    /// <summary>
    /// The same NHẬN sent twice (the second after the first had already ended the session): answered with the frame the first
    /// one was answered with, not with an error that would reset the player's board.
    /// </summary>
    private async Task<DaoVangTurn> RepeatedTakeAsync(long playerId, Guid watch, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT s.id, s.stake, s.mines, s.layout, s.opened, s.gold, s.held, s.auto_taken
              FROM game.daovang_session AS s
             WHERE s.player_id = $1 AND s.status = {(short)SessionStatus.Taken} AND s.watch_token = $2
               AND s.ended_at IS NOT NULL AND clock_timestamp() < s.ended_at + $3 * interval '1 millisecond'
             ORDER BY s.id DESC
             LIMIT 1
            """);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Uuid(watch));
        command.Parameters.Add(Bigint(Milliseconds(options.Quiet)));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new DaoVangTurn(null, DaoVangRefusal.Stale);
        }

        var held = reader.GetInt64(6);
        return new DaoVangTurn(
            new DaoVangMove(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt16(2),
                CellsOf(reader.GetFieldValue<short[]>(4)),
                reader.GetInt16(5),
                held,
                Ended: true,
                Blown: false,
                held,
                Board.CellsOf(reader.GetInt32(3)),
                RemainingMs: 0,
                reader.GetBoolean(7)),
            DaoVangRefusal.None);
    }

    private async Task<long> NextSessionIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.daovang_session_id_seq')");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private DaoVangMove MoveOf(SessionRow row, int layout, Breaking breaking, long held, bool ended, long paid, bool autoTaken) => new(
        row.Id,
        row.Stake,
        row.Mines,
        breaking.Opened,
        breaking.Gold,
        held,
        ended,
        breaking.Blown,
        paid,
        ended ? Board.CellsOf(layout) : null,
        ended ? 0 : Milliseconds(options.Hold),
        autoTaken);

    /// <summary>
    /// The ledger's "retry with the SAME key" (<see cref="ILedger"/>; CLAUDE.md rule 10): a few times, the same request. Still not
    /// known: the exception goes to the caller, who tells the player nothing it does not know, and reads the session — the row is
    /// the only thing that says whether the move applied.
    /// </summary>
    private async Task<PostingResult> WithSameKeyAsync(Func<CancellationToken, Task<PostingResult>> post, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await post(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < UnknownOutcomeAttempts && ex is LedgerOutcomeUnknownException or LedgerUnavailableException)
            {
                LogRetry(logger, attempt);
                await Task.Delay(UnknownOutcomePause, time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static int[] CellsOf(short[] cells)
    {
        var opened = new int[cells.Length];
        for (var at = 0; at < cells.Length; at++)
        {
            opened[at] = cells[at];
        }

        return opened;
    }

    private static long Milliseconds(TimeSpan span) => (long)span.TotalMilliseconds;

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Boolean(bool value) => new() { NpgsqlDbType = NpgsqlDbType.Boolean, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter NullableSmallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter NullableBigint(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter NullableUuid(Guid? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value is { } known ? known : DBNull.Value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Cells(IReadOnlyList<int> cells)
    {
        var values = new short[cells.Count];
        for (var at = 0; at < cells.Count; at++)
        {
            values[at] = (short)cells[at];
        }

        return new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Đào Vàng: a session's money came back unknown on attempt {Attempt}; the same key is sent again")]
    private static partial void LogRetry(ILogger logger, int attempt);

    /// <param name="IsDue">Its deadline has passed, by the sweep's margin: the game may take its money.</param>
    /// <param name="EndedJustNow">It ended within <see cref="DaoVangOptions.Quiet"/>: a frame answered again, not an error.</param>
    /// <param name="RigGold">How many rocks of gold the admin's lever gives before the bomb; null for a session nobody set.</param>
    private sealed record SessionRow(
        long Id,
        long PlayerId,
        long Stake,
        int Mines,
        int Layout,
        IReadOnlyList<int> Opened,
        int Gold,
        SessionStatus Status,
        long Held,
        bool AutoTaken,
        Guid Watch,
        bool IsDue,
        bool EndedJustNow,
        int? RigGold);

    /// <summary>
    /// What the admin's lever makes of a session about to open: how many rocks of gold it gives before the bomb (null: nobody
    /// set it), the order it came from (null: the auto-lose dial, or nobody), and what the round detail will say.
    /// </summary>
    private sealed record SessionRig(int? Gold, long? OrderId, ResultSource Source);

    private sealed class StaleSessionException : Exception;

    private sealed class OpenRefusedException(DaoVangRefusal refusal) : Exception($"The session was refused: {refusal}.")
    {
        public DaoVangRefusal Refusal { get; } = refusal;
    }
}
