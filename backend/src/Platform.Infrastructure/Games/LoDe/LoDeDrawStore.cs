using System.Data;
using System.Globalization;
using Games.LoDe;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LoDe;

/// <summary>
/// Lô Đề's draws and tickets in the database — the family's store, for both games (302, 303; the game is a parameter, the
/// lease row is the game's). A draw IS its row (docs/THIET-KE-LO-DE.md §6–7), on the pattern of Sicbo's store: every
/// transition is an UPDATE conditional on the status it leaves, checked to touch one row (CLAUDE.md rule 18), fenced by the
/// lease epoch the driver holds; transitions that move money do it in the same ledger transaction
/// (<see cref="PostgresLedger.PostWithinLockedAsync"/>). A transition that does not apply returns false and changes
/// nothing: the caller reads the draw again and decides from what it finds. Times that decide a draw are the database's
/// (<c>clock_timestamp()</c>); V130's triggers hold the same lines whatever this code does.
/// </summary>
/// <remarks>
/// A sale is ONE ledger transaction (the buyer's main account → the draw's escrow) with its ticket row; a settlement is
/// ONE (the escrow → the winners, the rest to or from house_capital) with every ticket's result, computed by
/// <see cref="Settlement.Settle"/> from the stored sheet; a void is ONE (the escrow → every buyer, cost for cost).
/// </remarks>
public sealed partial class LoDeDrawStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time, ILogger<LoDeDrawStore>? logger = null)
{
    /// <summary>The lease's statements and the driver's reads: one row by its key, bounded as Sicbo's are (two seconds).</summary>
    public static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    // The close's reading of the admin's levers: undone alone when it fails (as Rồng Hổ's "result_control").
    private const string LeversSavepoint = "levers";

    // ---------------------------------------------------------------------------------------------------------------------
    // The lease (as SicboRoundStore's, for the game's own row)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes the game's lease when it is free — expired, offered by a draining holder while no open draw is past its
    /// close, or held by this same host — and bumps the epoch. Null when another host holds it.
    /// </summary>
    public async Task<LoDeLease?> TryAcquireLeaseAsync(short gameId, string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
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
             WHERE l.game_id = $1
               AND (l.expires_at <= clock.at OR l.holder_host = $2
                    OR (l.offered AND NOT EXISTS (SELECT 1 FROM game.lode_draw AS due
                                                   WHERE due.game_id = l.game_id AND due.status = 1 AND due.closes_at < clock.at)))
            RETURNING l.epoch
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(host));
        command.Parameters.Add(Uuid(holderId));
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long epoch
            ? new LoDeLease(gameId, host, holderId, epoch)
            : null;
    }

    /// <summary>Extends a lease the row still gives this holder under this epoch, expired or not; false once it was taken.</summary>
    public async Task<bool> RenewLeaseAsync(LoDeLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET expires_at = clock_timestamp() + $4 * interval '1 millisecond' WHERE {OwnLeaseRow}",
            QuickStatement);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(Milliseconds(lifetime)));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>A draining holder offers its lease; false when it is no longer held.</summary>
    public async Task<bool> OfferLeaseAsync(LoDeLease lease, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var command = dataSource.CreateCommand(
            $"UPDATE game.lease AS l SET offered = true WHERE {OwnLeaseRow} AND l.expires_at > clock_timestamp()",
            QuickStatement);
        AddLease(command, lease);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Draws
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Opens a draw of the lease's game as <paramref name="plan"/> lays it out. Null when it cannot: the lease is not held,
    /// the switch is closed, the draw's opening is still to come or its close has already come on the database's clock,
    /// the draw exists, or — Lô Đề Nhanh — its stream already has an open draw. A draw is opened once its time to take
    /// tickets has begun, so whatever ends it later (a close, a void) does so after its opening. No escrow account is
    /// opened here: the first sale opens it.
    /// </summary>
    public async Task<LoDeDrawRecord?> OpenAsync(LoDeLease lease, LoDeDrawPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(plan);
        await using var command = dataSource.CreateCommand(
            $"""
            INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at)
            SELECT $3, $4, $5, $6, $7, $8, $9, $10
             WHERE {HeldBy(null, "$1", "$2", "$3")}
               AND {GameSwitchStore.IsOpen("$3")}
               AND $8 <= clock_timestamp() AND $9 > clock_timestamp()
            ON CONFLICT DO NOTHING
            RETURNING {DrawColumns.Replace("d.", string.Empty, StringComparison.Ordinal)}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Text(plan.Stream));
        command.Parameters.Add(Text(plan.DrawKey));
        command.Parameters.Add(Date(plan.BusinessDay));
        command.Parameters.Add(Smallint((short)plan.Region));
        command.Parameters.Add(Timestamp(plan.OpensAt));
        command.Parameters.Add(Timestamp(plan.ClosesAt));
        command.Parameters.Add(Timestamp(plan.SettlesAt));
        return await ReadDrawAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The game's draws still to end — open or closed, every stream or station — oldest first, and the database's clock as
    /// the same statement read it: what the driver steps from. A closed draw left behind (its settlement refused) is in it as
    /// much as the newest.
    /// </summary>
    public async Task<LoDeLiveDraws> ReadLiveDrawsAsync(short gameId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            WITH clock AS (SELECT clock_timestamp() AS at)
            SELECT {DrawColumns}, clock.at
              FROM clock
              LEFT JOIN game.lode_draw AS d
                ON d.game_id = $1 AND d.status IN ({(short)LoDeDrawStatus.Open}, {(short)LoDeDrawStatus.Closed})
             ORDER BY d.id
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        var draws = new List<LoDeDrawRecord>();
        DateTimeOffset? now = null;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            now = reader.GetFieldValue<DateTimeOffset>(DrawColumnCount);
            if (!reader.IsDBNull(0))
            {
                draws.Add(ReadDraw(reader));
            }
        }

        return new LoDeLiveDraws(now ?? throw new InvalidOperationException("The clock row was not read."), draws);
    }

    public async Task<LoDeDrawRecord?> ReadDrawAsync(long drawId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectDraw} WHERE d.id = $1", QuickStatement);
        command.Parameters.Add(Bigint(drawId));
        return await ReadDrawAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<LoDeDrawRecord?> ReadDrawAsync(short gameId, string stream, string drawKey, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"{SelectDraw} WHERE d.game_id = $1 AND d.stream = $2 AND d.draw_key = $3",
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Text(stream));
        command.Parameters.Add(Text(drawKey));
        return await ReadDrawAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Closes a draw (1 → 2) once its close has come on the database's clock. The draw's row is locked FOR UPDATE first: a
    /// sale in flight holds it FOR SHARE and is waited for, and none can follow — the tickets read next are every ticket the
    /// draw will ever have. With <paramref name="chooser"/> (Lô Đề Nhanh) the sheet is decided from them and written by the
    /// same statement: drawn at the close, never before a ticket. Without one (Lô Đề) the draw waits for the state's
    /// results (<see cref="WriteSheetAsync"/>). False when the draw is not open, not yet due, or the lease is not held.
    /// </summary>
    public async Task<bool> CloseAsync(LoDeLease lease, long drawId, ILoDeSheetChooser? chooser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        LoDeDrawRecord draw;
        await using (var due = new NpgsqlCommand(
            $"""
            {SelectDraw}
             WHERE d.id = $4 AND d.status = {(short)LoDeDrawStatus.Open} AND d.closes_at <= clock_timestamp()
               AND {HeldBy("d", "$1", "$2", "$3")}
               FOR UPDATE
            """,
            connection,
            transaction))
        {
            AddLease(due, lease);
            due.Parameters.Add(Bigint(drawId));
            if (await ReadDrawAsync(due, cancellationToken).ConfigureAwait(false) is not { } found)
            {
                return false;
            }

            draw = found;
        }

        IReadOnlyList<LoDeTicketRecord> tickets;
        await using (var read = new NpgsqlCommand($"{SelectTicket} WHERE t.draw_id = $1 ORDER BY t.id", connection, transaction))
        {
            read.Parameters.Add(Bigint(drawId));
            tickets = await ReadTicketsAsync(read, cancellationToken).ConfigureAwait(false);
        }

        IReadOnlyList<Ticket> ruled = [.. tickets.Select(ticket => ticket.ToTicket())];
        LoDeLevers? levers = null;
        if (chooser is ILoDeLeveredChooser { LeversOn: true })
        {
            await transaction.SaveAsync(LeversSavepoint, cancellationToken).ConfigureAwait(false);
            try
            {
                levers = await ReadLeversAsync(connection, transaction, draw, ruled.Count > 0, cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException error)
            {
                // A lever that cannot be read forces nothing: the draw is drawn, a set result for it stays pending (the next close
                // of its stream cancels it, saying so), and what the reading did is undone with it. Said as an error: one that
                // lasts (a grant lost) silences every lever of every draw.
                await transaction.RollbackAsync(LeversSavepoint, cancellationToken).ConfigureAwait(false);
                levers = null;
                if (logger is not null)
                {
                    Log.LeversUnread(logger, error, draw.DrawKey, draw.Stream, error.SqlState);
                }
            }
        }

        var chosen = chooser is ILoDeLeveredChooser levered ? levered.Choose(draw, ruled, levers) : chooser?.Choose(draw, ruled);
        if (chosen is { } decided && !ReferenceEquals(decided.Sheet.Layout, draw.Layout))
        {
            throw new InvalidOperationException($"Lô Đề draw {drawId} is a {draw.Layout} draw; the chooser gave a {decided.Sheet.Layout} sheet.");
        }

        await using (var close = new NpgsqlCommand(
            chosen is null
                ? $"UPDATE game.lode_draw AS d SET status = {(short)LoDeDrawStatus.Closed}, closed_at = clock_timestamp() WHERE d.id = $1 AND d.status = {(short)LoDeDrawStatus.Open}"
                : $"""
                  UPDATE game.lode_draw AS d
                     SET status = {(short)LoDeDrawStatus.Closed}, closed_at = clock_timestamp(),
                         sheet = $2, sheet_from = $3, drawn_at = clock_timestamp()
                   WHERE d.id = $1 AND d.status = {(short)LoDeDrawStatus.Open}
                  """,
            connection,
            transaction))
        {
            close.Parameters.Add(Bigint(drawId));
            if (chosen is { } sheet)
            {
                close.Parameters.Add(Texts(sheet.Sheet.Numbers));
                close.Parameters.Add(Smallint((short)sheet.From));
            }

            if (await close.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Lô Đề draw {drawId} was locked open and did not close.");
            }
        }

        if (levers?.SetResult is { } set)
        {
            await EndSetResultAsync(connection, transaction, set, applied: chosen is { From: LoDeSheetSource.Set }, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// A Lô Đề Nhanh draw's levers, in its close's transaction (docs/THIET-KE-LO-DE.md §11): a set result left pending for an
    /// earlier draw of the stream (its close did not apply it) is cancelled, saying so; this draw's is locked; the auto-lose
    /// lever's percent is read only when nothing is set and the draw has a ticket (auto-lose on nobody's ticket forces nothing).
    /// </summary>
    private static async Task<LoDeLevers> ReadLeversAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, LoDeDrawRecord draw, bool ticketed, CancellationToken cancellationToken)
    {
        await using (var stale = new NpgsqlCommand(
            """
            UPDATE game.lode_result_override AS o
               SET status = 3,
                   reason = 'Kỳ ' || coalesce((SELECT d.draw_key FROM game.lode_draw AS d WHERE d.id = o.draw_id), '?')
                            || ' đã đóng khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.'
             WHERE o.id IN (SELECT s.id FROM game.lode_result_override AS s
                             WHERE s.game_id = $1 AND s.stream = $2 AND s.status = 1 AND s.draw_id <> $3
                               FOR UPDATE SKIP LOCKED)
            """,
            connection,
            transaction))
        {
            stale.Parameters.Add(Smallint(draw.GameId));
            stale.Parameters.Add(Text(draw.Stream));
            stale.Parameters.Add(Bigint(draw.Id));
            await stale.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        LoDeSetResult? set = null;
        await using (var read = new NpgsqlCommand(
            """
            SELECT o.id, o.special, o.numbers FROM game.lode_result_override AS o
             WHERE o.game_id = $1 AND o.stream = $2 AND o.draw_id = $3 AND o.status = 1
               FOR UPDATE SKIP LOCKED
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(Smallint(draw.GameId));
            read.Parameters.Add(Text(draw.Stream));
            read.Parameters.Add(Bigint(draw.Id));
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                set = new LoDeSetResult(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<string[]>(2));
            }
        }

        if (set is not null || !ticketed)
        {
            return new LoDeLevers(set, 0);
        }

        await using var dial = new NpgsqlCommand(
            "SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)", connection, transaction);
        dial.Parameters.Add(Smallint(draw.GameId));
        var percent = Convert.ToInt32(await dial.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        return new LoDeLevers(null, percent);
    }

    /// <summary>The draw's set result after its close: applied when its sheet was laid, else cancelled — its sheet did not read.</summary>
    private static async Task EndSetResultAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, LoDeSetResult set, bool applied, CancellationToken cancellationToken)
    {
        await using var end = new NpgsqlCommand(
            applied
                ? "UPDATE game.lode_result_override SET status = 2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1"
                : "UPDATE game.lode_result_override SET status = 3, reason = 'Bảng giải của lệnh không đọc được — lệnh bị huỷ, kỳ quay bằng máy.' WHERE id = $1 AND status = 1",
            connection,
            transaction);
        end.Parameters.Add(Bigint(set.Id));
        if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"Lô Đề set result {set.Id} was locked pending and did not end.");
        }
    }

    /// <summary>
    /// Writes the sheet of a closed draw that has none (Lô Đề: the state's results, once two sources agree on them, or an
    /// operator confirmed them) — once: false when the draw is not closed, already has a sheet, or the lease is not held.
    /// </summary>
    public async Task<bool> WriteSheetAsync(LoDeLease lease, long drawId, PrizeSheet sheet, LoDeSheetSource from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(sheet);
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE game.lode_draw AS d
               SET sheet = $5, sheet_from = $6, drawn_at = clock_timestamp()
             WHERE d.id = $4 AND d.status = {(short)LoDeDrawStatus.Closed} AND d.sheet IS NULL
               AND {HeldBy("d", "$1", "$2", "$3")}
            """);
        AddLease(command, lease);
        command.Parameters.Add(Bigint(drawId));
        command.Parameters.Add(Texts(sheet.Numbers));
        command.Parameters.Add(Smallint((short)from));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Settles a closed draw that has its sheet (2 → 3), not before its settlement time on the database's clock, in ONE
    /// ledger transaction: the escrow pays every winning ticket, house_capital takes what is left or pays what is missing,
    /// and each ticket's result is written. The money is computed here, from the frozen tickets and the stored sheet
    /// (<see cref="Settlement.Settle"/>), after checking that the escrow holds every ticket's cost. True when this call —
    /// or an earlier attempt under the same key — settled it; false when it is not due, the lease is not held, or the
    /// draw's buyers changed after this call first looked (nothing is applied; the next call settles it).
    /// </summary>
    public Task<bool> SettleAsync(LoDeLease lease, long drawId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, drawId, settle: true, cancellationToken);

    /// <summary>
    /// Voids an open or closed draw (→ 4) and refunds every ticket its cost, in ONE ledger transaction, with the same escrow
    /// check: a station that did not draw, sources that never agreed, an operator's order. Never a Lô Đề draw whose station's
    /// sheet of its day is kept (game.lode_sheet): that one is settled on it — false, as for a draw no longer open or closed.
    /// </summary>
    public Task<bool> VoidAsync(LoDeLease lease, long drawId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, drawId, settle: false, cancellationToken);

    /// <summary>
    /// Voids a SCHEDULED draw (Siêu Tốc MD5's, V680; 0 → 4) once its time to open has come, and refunds every ticket bought ahead
    /// for it, in ONE ledger transaction with the same escrow check: a draw that could not open — its game closed by its switch,
    /// nobody driving until its close had passed. Only a scheduled one: a draw a host opened meanwhile (0 → 1, its sheet drawn and
    /// committed) is never this void's. When its row was held by that opening, the transition reads it again after the commit,
    /// finds it open, and refuses — false — so the winning tickets of an opened draw are paid at its settlement, not refunded.
    /// </summary>
    public Task<bool> VoidScheduledAsync(LoDeLease lease, long drawId, CancellationToken cancellationToken) =>
        PayOutAsync(lease, drawId, settle: false, cancellationToken, scheduled: true);

    private async Task<bool> PayOutAsync(LoDeLease lease, long drawId, bool settle, CancellationToken cancellationToken, bool scheduled = false)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var transition = settle
            ? $"""
              UPDATE game.lode_draw AS d SET status = {(short)LoDeDrawStatus.Settled}, settled_at = clock_timestamp()
               WHERE d.id = $4 AND d.status = {(short)LoDeDrawStatus.Closed} AND d.sheet IS NOT NULL
                 AND d.settles_at <= clock_timestamp() AND {HeldBy("d", "$1", "$2", "$3")}
              """
            : scheduled
                ? $"""
                  UPDATE game.lode_draw AS d
                     SET status = {(short)LoDeDrawStatus.Voided}, voided_at = clock_timestamp(), closed_at = clock_timestamp()
                   WHERE d.id = $4 AND d.status = {(short)LoDeDrawStatus.Scheduled} AND d.opens_at <= clock_timestamp()
                     AND {HeldBy("d", "$1", "$2", "$3")}
                  """
                : $"""
                  UPDATE game.lode_draw AS d
                     SET status = {(short)LoDeDrawStatus.Voided}, voided_at = clock_timestamp(), closed_at = coalesce(d.closed_at, clock_timestamp())
                   WHERE d.id = $4 AND d.status IN ({(short)LoDeDrawStatus.Open}, {(short)LoDeDrawStatus.Closed})
                     AND NOT EXISTS (SELECT FROM game.lode_sheet AS s WHERE d.game_id = 302 AND s.station = d.stream AND s.day = d.business_day)
                     AND {HeldBy("d", "$1", "$2", "$3")}
                  """;

        // "Not yet" is answered by a look that locks nothing; the transition keeps the condition and decides.
        if (settle && await NotYetDueAsync(drawId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        // Which accounts to lock, read before and outside the transaction — nothing more: the transaction reads again.
        var seen = await ReadBuyersAsync(drawId, cancellationToken).ConfigureAwait(false);
        if (seen.Count == 0)
        {
            return await EndWithoutTicketsAsync(lease, drawId, transition, cancellationToken).ConfigureAwait(false);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, seen, cancellationToken).ConfigureAwait(false);
        if (mains.Count != seen.Count)
        {
            throw new InvalidOperationException(
                $"Lô Đề draw {drawId}: buyers without a main account: {string.Join(", ", seen.Where(p => !mains.ContainsKey(p)))}.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.LoDeDrawEscrow, drawId, cancellationToken).ConfigureAwait(false);
        var house = settle
            ? await ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, cancellationToken).ConfigureAwait(false)
            : (AccountId?)null;
        var toLock = mains.Values.Append(escrow).ToList();
        if (house is { } houseAccount)
        {
            toLock.Add(houseAccount);
        }

        var draw = drawId.ToString(CultureInfo.InvariantCulture);
        var key = IdempotencyKey.From($"ld:{(settle ? "settle" : "void")}:{draw}");
        var reference = new LedgerReference(LedgerReferenceKind.LoDeDraw, drawId);
        var intent = $"lode draw {draw} {(settle ? "settle" : "void")}";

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
                            command.Parameters.Add(Bigint(drawId));
                            if (await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
                            {
                                throw new TransitionRefusedException();
                            }
                        }

                        // The transition holds the draw's row and no sale can follow: THIS read is what the draw ends with.
                        IReadOnlyList<LoDeTicketRecord> tickets;
                        await using (var read = context.CreateCommand($"{SelectTicket} WHERE t.draw_id = $1 ORDER BY t.id"))
                        {
                            read.Parameters.Add(Bigint(drawId));
                            tickets = await ReadTicketsAsync(read, ct).ConfigureAwait(false);
                        }

                        if (tickets.Any(ticket => !mains.ContainsKey(ticket.PlayerId)))
                        {
                            throw new LockListOutdatedException();
                        }

                        var staked = tickets.Sum(ticket => ticket.Cost);
                        if (balances[escrow] != staked)
                        {
                            throw new LoDeEscrowMismatchException(drawId, $"the escrow holds {balances[escrow]} for {staked} sold");
                        }

                        return settle
                            ? await SettlementPostingsAsync(context, drawId, tickets, staked, mains, escrow, house ?? throw new InvalidOperationException("A settlement locks the house capital."), ct).ConfigureAwait(false)
                            : VoidPostings(tickets, mains, escrow);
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
        long drawId,
        IReadOnlyList<LoDeTicketRecord> tickets,
        long staked,
        IReadOnlyDictionary<long, AccountId> mains,
        AccountId escrow,
        AccountId house,
        CancellationToken cancellationToken)
    {
        LoDeDrawRecord draw;
        await using (var command = context.CreateCommand($"{SelectDraw} WHERE d.id = $1"))
        {
            command.Parameters.Add(Bigint(drawId));
            draw = await ReadDrawAsync(command, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Lô Đề draw {drawId} does not exist.");
        }

        var sheet = draw.Sheet ?? throw new InvalidOperationException($"Lô Đề draw {drawId} is settled without a sheet.");
        var outcome = Settlement.Settle(sheet, [.. tickets.Select(ticket => ticket.ToTicket())]);
        if (outcome.TotalCost != staked)
        {
            throw new LoDeEscrowMismatchException(drawId, $"the tickets cost {staked}, the settlement counts {outcome.TotalCost}");
        }

        await using (var write = context.CreateCommand(
            """
            UPDATE game.lode_ticket AS t
               SET hits = v.hits, returned = v.returned
              FROM unnest($2::bigint[], $3::integer[], $4::bigint[]) AS v(id, hits, returned)
             WHERE t.draw_id = $1 AND t.id = v.id
            """))
        {
            write.Parameters.Add(Bigint(drawId));
            write.Parameters.Add(Bigints(outcome.Tickets.Select(t => t.TicketId)));
            write.Parameters.Add(Integers(outcome.Tickets.Select(t => t.Hits)));
            write.Parameters.Add(Bigints(outcome.Tickets.Select(t => t.Returned)));
            var written = await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (written != outcome.Tickets.Count)
            {
                throw new InvalidOperationException($"Lô Đề draw {drawId}: {written} results written for {outcome.Tickets.Count} tickets.");
            }
        }

        var postings = new List<Posting>(outcome.Players.Count + 2) { new(escrow, -outcome.TotalCost) };
        postings.AddRange(outcome.Players.Where(p => p.Returned > 0).Select(p => new Posting(mains[p.PlayerId], p.Returned)));
        if (outcome.HouseNet != 0)
        {
            // What the draw did not pay out goes to the house; what it paid beyond its tickets comes from the house.
            postings.Add(new Posting(house, outcome.HouseNet));
        }

        return postings;
    }

    private static List<Posting> VoidPostings(IReadOnlyList<LoDeTicketRecord> tickets, IReadOnlyDictionary<long, AccountId> mains, AccountId escrow)
    {
        var postings = tickets
            .GroupBy(ticket => ticket.PlayerId)
            .Select(buyer => new Posting(mains[buyer.Key], buyer.Sum(ticket => ticket.Cost)))
            .ToList();
        postings.Add(new Posting(escrow, -tickets.Sum(ticket => ticket.Cost)));
        return postings;
    }

    /// <summary>
    /// Ends a draw nobody had bought a ticket of when <see cref="PayOutAsync"/> looked: no money to move. But a FIRST sale may
    /// be in flight — it holds the draw FOR SHARE from its read to its commit, its ticket not yet visible — and one statement
    /// would not see it: its snapshot is taken before it waits for the sale's lock, and a lock (not an update) is not
    /// rechecked after the wait, so the draw would end with a ticket whose money sits in its escrow for ever (review round 1,
    /// HIGH). So the draw is locked FOR UPDATE first — that waits for every such sale and lets no new one in — and a SECOND
    /// statement, with a snapshot of its own, looks again: no ticket, the transition; a ticket, false — the next call goes
    /// through the ledger with its buyers.
    /// </summary>
    private async Task<bool> EndWithoutTicketsAsync(LoDeLease lease, long drawId, string transition, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var hold = new NpgsqlCommand("SELECT 1 FROM game.lode_draw AS d WHERE d.id = $1 FOR UPDATE", connection, transaction))
        {
            hold.Parameters.Add(Bigint(drawId));
            await hold.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var end = new NpgsqlCommand(
            $"{transition} AND NOT EXISTS (SELECT 1 FROM game.lode_ticket AS t WHERE t.draw_id = d.id)",
            connection,
            transaction))
        {
            AddLease(end, lease);
            end.Parameters.Add(Bigint(drawId));
            if (await end.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> NotYetDueAsync(long drawId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM game.lode_draw AS d
                            WHERE d.id = $1 AND d.status = {(short)LoDeDrawStatus.Closed}
                              AND (d.sheet IS NULL OR d.settles_at > clock_timestamp()))
            """,
            QuickStatement);
        command.Parameters.Add(Bigint(drawId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    private async Task<List<long>> ReadBuyersAsync(long drawId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT DISTINCT t.player_id FROM game.lode_ticket AS t WHERE t.draw_id = $1 ORDER BY t.player_id");
        command.Parameters.Add(Bigint(drawId));
        var buyers = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            buyers.Add(reader.GetInt64(0));
        }

        return buyers;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Tickets
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Sells one ticket as ONE ledger transaction: the buyer's main account and the draw's escrow are locked; the draw is
    /// read FOR SHARE (a close waits for this sale, or this sale for the close) and must still take tickets on the
    /// database's clock — open, or scheduled (Siêu Tốc MD5's draws ahead, V680: its opening waits for this sale the same way); the catalog gives the price; <see cref="TicketAdmission"/> decides the ticket; the login must live
    /// and the balance, read under the lock, cover the cost — then the ticket row and its two postings. Refused: nothing is
    /// written. Asked again with the same request id after an outcome that was not known: the ticket that attempt sold is
    /// read back, never a second one; with the same id but another ticket: <see cref="IdempotencyConflictException"/>.
    /// </summary>
    public async Task<LoDeSale> SellAsync(LoDeTicketOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(order.Numbers);

        // A draw that is not there — or another game's — opens no escrow account: refused before any account is touched.
        if (await ReadDrawAsync(order.DrawId, cancellationToken).ConfigureAwait(false) is not { } known || known.GameId != order.GameId)
        {
            return LoDeSale.Refused(LoDeSaleRefusal.NoSuchDraw);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var escrow = await ledger.EnsureAccountAsync(AccountKind.LoDeDrawEscrow, order.DrawId, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"ld:bet:{order.RequestId.ToString("N", CultureInfo.InvariantCulture)}");
        var now = time.GetUtcNow();
        LoDeSale? sold = null;

        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Bet,
                    new LedgerReference(LedgerReferenceKind.LoDeDraw, order.DrawId),
                    Intent(order),
                    [main, escrow],
                    async (context, balances, ct) =>
                    {
                        // The work may run again (a deadlock retries the whole transaction): nothing of a run survives it.
                        sold = null;
                        var (postings, sale) = await TakeAsync(context, order, now, main, escrow, balances, ct).ConfigureAwait(false);
                        sold = sale;
                        return postings;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (result.Status == PostingStatus.Applied)
            {
                return sold ?? throw new InvalidOperationException("An applied sale left no ticket.");
            }

            var found = await ReadTicketAsync(order.RequestId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The sale {order.RequestId} is applied in the ledger and has no ticket.");
            return LoDeSale.Sold(found.Id, found.Cost, null);
        }
        catch (SaleRefusedException refused)
        {
            return refused.Sale;
        }
    }

    private static async Task<(IEnumerable<Posting> Postings, LoDeSale Sale)> TakeAsync(
        LedgerTransactionContext context,
        LoDeTicketOrder order,
        DateTimeOffset now,
        AccountId main,
        AccountId escrow,
        IReadOnlyDictionary<AccountId, long> balances,
        CancellationToken cancellationToken)
    {
        short region;
        await using (var draw = context.CreateCommand(
            $"""
            SELECT d.game_id, d.region,
                   d.status IN ({(short)LoDeDrawStatus.Open}, {(short)LoDeDrawStatus.Scheduled}) AND clock_timestamp() < d.closes_at
              FROM game.lode_draw AS d
             WHERE d.id = $1
               FOR SHARE
            """))
        {
            draw.Parameters.Add(Bigint(order.DrawId));
            await using var reader = await draw.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false) || reader.GetInt16(0) != order.GameId)
            {
                throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.NoSuchDraw));
            }

            region = reader.GetInt16(1);
            if (!reader.GetBoolean(2))
            {
                throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.Closed));
            }
        }

        BetKind kind;
        Price price;
        await using (var category = context.CreateCommand(
            """
            SELECT c.bet_kind, c.pay_count, c.rate_bp
              FROM game.lode_category AS c
             WHERE c.game_id = $1 AND c.region = $2 AND c.id = $3 AND c.enabled
            """))
        {
            category.Parameters.Add(Smallint(order.GameId));
            category.Parameters.Add(Smallint(region));
            category.Parameters.Add(Smallint(order.CategoryId));
            await using var reader = await category.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.UnknownCategory));
            }

            kind = (BetKind)reader.GetInt16(0);
            price = new Price(reader.GetInt16(1), reader.GetInt64(2));
        }

        var verdict = TicketAdmission.Decide(kind, SheetLayout.Of((Region)region), order.Numbers, order.UnitStake, price, order.StatedTotal);
        if (verdict.Refusal is { } broken)
        {
            throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.Ticket, broken, verdict.Count));
        }

        await using (var login = context.CreateCommand(
            $"""
            SELECT EXISTS (SELECT 1
                             FROM identity.login AS l
                             JOIN identity.player AS p ON p.id = l.player_id
                            WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")})
            """))
        {
            login.Parameters.Add(Bigint(order.LoginId));
            login.Parameters.Add(Bigint(order.PlayerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.SessionEnded));
            }
        }

        if (balances[main] < verdict.Cost)
        {
            throw new SaleRefusedException(LoDeSale.Refused(LoDeSaleRefusal.InsufficientFunds));
        }

        long ticketId;
        await using (var insert = context.CreateCommand(
            """
            INSERT INTO game.lode_ticket (request_id, draw_id, player_id, login_id, category_id, bet_kind, numbers,
                                          unit_stake, pay_count, rate_bp, cost)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            RETURNING id
            """))
        {
            insert.Parameters.Add(Uuid(order.RequestId));
            insert.Parameters.Add(Bigint(order.DrawId));
            insert.Parameters.Add(Bigint(order.PlayerId));
            insert.Parameters.Add(Bigint(order.LoginId));
            insert.Parameters.Add(Smallint(order.CategoryId));
            insert.Parameters.Add(Smallint((short)kind));
            insert.Parameters.Add(Texts(order.Numbers));
            insert.Parameters.Add(Bigint(order.UnitStake));
            insert.Parameters.Add(Smallint((short)price.PayCount));
            insert.Parameters.Add(Bigint(price.RateBp));
            insert.Parameters.Add(Bigint(verdict.Cost));
            ticketId = await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?
                ?? throw new InvalidOperationException("The ticket was inserted without an id.");
        }

        Posting[] postings = [new(main, -verdict.Cost), new(escrow, verdict.Cost)];
        return (postings, LoDeSale.Sold(ticketId, verdict.Cost, balances[main] - verdict.Cost));
    }

    /// <summary>Every value the sale writes that the request states — a request id reused for another ticket is a conflict.</summary>
    private static string Intent(LoDeTicketOrder order) => string.Create(
        CultureInfo.InvariantCulture,
        $"lode ticket {order.RequestId:N}: game {order.GameId} draw {order.DrawId} player {order.PlayerId} login {order.LoginId} "
        + $"category {order.CategoryId} numbers {string.Join(',', order.Numbers)} stake {order.UnitStake} total {order.StatedTotal}");

    /// <summary>A draw's tickets in sale order, with their results once it is settled.</summary>
    public async Task<IReadOnlyList<LoDeTicketRecord>> ReadTicketsAsync(long drawId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectTicket} WHERE t.draw_id = $1 ORDER BY t.id");
        command.Parameters.Add(Bigint(drawId));
        return await ReadTicketsAsync(command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The ticket a sale of this request id sold; null when none was.</summary>
    public async Task<LoDeTicketRecord?> ReadTicketAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"{SelectTicket} WHERE t.request_id = $1", QuickStatement);
        command.Parameters.Add(Uuid(requestId));
        var tickets = await ReadTicketsAsync(command, cancellationToken).ConfigureAwait(false);
        return tickets.Count == 0 ? null : tickets[0];
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The catalog
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>What a game sells in a region, groups and sub-modes in the order the client shows them.</summary>
    public async Task<IReadOnlyList<LoDeCategory>> ReadCatalogAsync(short gameId, Region region, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT c.game_id, c.region, c.id, c.type, c.type_ord, c.group_name, c.code, c.name, c.ord, c.bet_kind, c.pay_count,
                   c.rate_bp, c.guide, c.enabled
              FROM game.lode_category AS c
             WHERE c.game_id = $1 AND c.region = $2
             ORDER BY c.type_ord, c.ord
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Smallint((short)region));
        var catalog = new List<LoDeCategory>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            catalog.Add(new LoDeCategory(
                reader.GetInt16(0),
                (Region)reader.GetInt16(1),
                reader.GetInt16(2),
                reader.GetString(3),
                reader.GetInt16(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt16(8),
                (BetKind)reader.GetInt16(9),
                new Price(reader.GetInt16(10), reader.GetInt64(11)),
                reader.GetString(12),
                reader.GetBoolean(13)));
        }

        return catalog;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A draw's columns, alias <c>d</c>, in the order <see cref="ReadDraw"/> reads them.</summary>
    internal const string DrawColumns =
        "d.id, d.game_id, d.stream, d.draw_key, d.business_day, d.region, d.status, d.opens_at, d.closes_at, d.settles_at, "
        + "d.closed_at, d.settled_at, d.voided_at, d.sheet, d.sheet_from, d.drawn_at";

    /// <summary>How many columns <see cref="DrawColumns"/> is: the first column after them.</summary>
    internal const int DrawColumnCount = 16;

    /// <summary>A ticket's columns, alias <c>t</c>, in the order <see cref="ReadTicket"/> reads them.</summary>
    internal const string TicketColumns =
        "t.id, t.request_id, t.draw_id, t.player_id, t.login_id, t.category_id, t.bet_kind, t.numbers, t.unit_stake, "
        + "t.pay_count, t.rate_bp, t.cost, t.placed_at, t.hits, t.returned";

    /// <summary>How many columns <see cref="TicketColumns"/> is.</summary>
    internal const int TicketColumnCount = 15;

    private const string SelectDraw = $"SELECT {DrawColumns} FROM game.lode_draw AS d";

    private const string SelectTicket = $"SELECT {TicketColumns} FROM game.lode_ticket AS t";

    private static async Task<LoDeDrawRecord?> ReadDrawAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadDraw(reader) : null;
    }

    /// <summary>The draw of the row, its <see cref="DrawColumns"/> from column <paramref name="at"/>; a sheet that does not fit its region throws.</summary>
    internal static LoDeDrawRecord ReadDraw(NpgsqlDataReader reader, int at = 0)
    {
        var region = (Region)reader.GetInt16(at + 5);
        return new LoDeDrawRecord(
            reader.GetInt64(at),
            reader.GetInt16(at + 1),
            reader.GetString(at + 2),
            reader.GetString(at + 3),
            reader.GetFieldValue<DateOnly>(at + 4),
            region,
            (LoDeDrawStatus)reader.GetInt16(at + 6),
            reader.GetFieldValue<DateTimeOffset>(at + 7),
            reader.GetFieldValue<DateTimeOffset>(at + 8),
            reader.GetFieldValue<DateTimeOffset>(at + 9),
            reader.IsDBNull(at + 10) ? null : reader.GetFieldValue<DateTimeOffset>(at + 10),
            reader.IsDBNull(at + 11) ? null : reader.GetFieldValue<DateTimeOffset>(at + 11),
            reader.IsDBNull(at + 12) ? null : reader.GetFieldValue<DateTimeOffset>(at + 12),
            reader.IsDBNull(at + 13) ? null : new PrizeSheet(SheetLayout.Of(region), reader.GetFieldValue<string[]>(at + 13)),
            reader.IsDBNull(at + 14) ? null : (LoDeSheetSource)reader.GetInt16(at + 14),
            reader.IsDBNull(at + 15) ? null : reader.GetFieldValue<DateTimeOffset>(at + 15));
    }

    private static async Task<IReadOnlyList<LoDeTicketRecord>> ReadTicketsAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var tickets = new List<LoDeTicketRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tickets.Add(ReadTicket(reader));
        }

        return tickets;
    }

    /// <summary>The ticket of the row, its <see cref="TicketColumns"/> from column <paramref name="at"/>.</summary>
    internal static LoDeTicketRecord ReadTicket(NpgsqlDataReader reader, int at = 0) => new(
        reader.GetInt64(at),
        reader.GetGuid(at + 1),
        reader.GetInt64(at + 2),
        reader.GetInt64(at + 3),
        reader.GetInt64(at + 4),
        reader.GetInt16(at + 5),
        (BetKind)reader.GetInt16(at + 6),
        reader.GetFieldValue<string[]>(at + 7),
        reader.GetInt64(at + 8),
        new Price(reader.GetInt16(at + 9), reader.GetInt64(at + 10)),
        reader.GetInt64(at + 11),
        reader.GetFieldValue<DateTimeOffset>(at + 12),
        reader.IsDBNull(at + 13) ? null : reader.GetInt32(at + 13),
        reader.IsDBNull(at + 14) ? null : reader.GetInt64(at + 14));

    // ---------------------------------------------------------------------------------------------------------------------
    // The fence and parameters
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lease named by the parameters is still this game's, under that epoch, and not expired — on the database's clock.
    /// <paramref name="draw"/> is the alias of a game.lode_draw row whose game it fences, or null for the lease's game.
    /// </summary>
    internal static string HeldBy(string? draw, string holder, string epoch, string game) => $"""
        EXISTS (SELECT 1 FROM game.lease AS held
                 WHERE held.game_id = {(draw is null ? game : $"{draw}.game_id")} AND held.game_id = {game}
                   AND held.holder_id = {holder} AND held.epoch = {epoch} AND held.expires_at > clock_timestamp())
        """;

    private const string OwnLeaseRow = "l.game_id = $3 AND l.holder_id = $1 AND l.epoch = $2";

    /// <summary>$1 holder, $2 epoch, $3 game: the parameters <see cref="HeldBy"/> and the lease rows name.</summary>
    internal static void AddLease(NpgsqlCommand command, LoDeLease lease)
    {
        command.Parameters.Add(Uuid(lease.HolderId));
        command.Parameters.Add(Bigint(lease.Epoch));
        command.Parameters.Add(Smallint(lease.GameId));
    }

    private static int Milliseconds(TimeSpan span) => checked((int)span.TotalMilliseconds);

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Date(DateOnly value) => new() { NpgsqlDbType = NpgsqlDbType.Date, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private static NpgsqlParameter Texts(IEnumerable<string> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = values.ToArray() };

    private static NpgsqlParameter Bigints(IEnumerable<long> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = values.ToArray() };

    private static NpgsqlParameter Integers(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer, Value = values.ToArray() };

    /// <summary>A transition inside a ledger transaction did not apply: the work rolls everything back.</summary>
    private sealed class TransitionRefusedException() : Exception("The lode draw transition did not apply.");

    /// <summary>The draw names a buyer the settlement or void did not lock: everything rolls back.</summary>
    private sealed class LockListOutdatedException() : Exception("The lode draw changed after its accounts to lock were read.");

    /// <summary>The sale was refused before it wrote anything: the work rolls back, the ledger applies nothing.</summary>
    private sealed class SaleRefusedException(LoDeSale sale) : Exception($"The sale was refused: {sale.Refusal}.")
    {
        public LoDeSale Sale { get; } = sale;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề draw {DrawKey} (stream {Stream}): its levers could not be read ({SqlState}); drawn by the generator — a set result for it waits, and the stream's next close cancels it")]
        public static partial void LeversUnread(ILogger logger, Exception exception, string drawKey, string stream, string sqlState);
    }
}
