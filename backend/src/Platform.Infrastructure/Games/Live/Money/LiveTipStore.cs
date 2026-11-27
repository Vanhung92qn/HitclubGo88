using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>One tip as the host asks it: its ids are the host's, chosen once a frame and kept for every attempt.</summary>
/// <param name="RequestId">The host's own, one a frame: the ledger's idempotency key is made from it.</param>
/// <param name="TipId">The tip's <c>game.live_tip</c> id, taken before the transaction (<see cref="LiveTipStore.NextTipIdAsync"/>): the ledger reference's.</param>
/// <param name="SenderName">The tipper's display name, as the chat line of the tip shows it.</param>
/// <param name="DealerSessionId">The Dealer round the table showed, if any: what the pages show of the tip, nothing of its money.</param>
/// <param name="DealerName">That round's dealer, as the table read it.</param>
public sealed record LiveTipOrder(
    Guid RequestId,
    long TipId,
    short GameId,
    long PlayerId,
    long LoginId,
    string SenderName,
    long Amount,
    long? DealerSessionId,
    string? DealerName);

/// <summary>Why a tip was refused: nothing was written, no coin moved.</summary>
public enum LiveTipRefusal
{
    /// <summary>The amount is not one a tip may be (1 … <see cref="LiveTipStore.MostAmount"/>), or the order is not whole.</summary>
    Malformed = 1,

    /// <summary>The login that tipped is not live any more.</summary>
    SessionEnded = 2,

    /// <summary>The game's switch is closed (or the game has none).</summary>
    GameClosed = 3,

    /// <summary>The player's main account, read under its lock, holds less than the tip.</summary>
    InsufficientFunds = 4,
}

/// <summary>A tip taken: its id, its amount and the tipper's main balance after it (the posting's own, never read again).</summary>
public sealed record LiveTipTaken(long TipId, long Amount, long Balance);

/// <summary>What became of a tip whose outcome is known: taken, or refused with nothing written.</summary>
public sealed record LiveTipResult(LiveTipTaken? Taken, LiveTipRefusal? Refusal)
{
    public static LiveTipResult Of(LiveTipTaken taken) => new(taken, null);

    public static LiveTipResult Refused(LiveTipRefusal refusal) => new(null, refusal);
}

/// <summary>One of a game's top tippers of a business day: what they tipped in all over it.</summary>
public sealed record LiveTipper(long PlayerId, string DisplayName, long Amount);

/// <summary>The live games' tips as the desk asks them (<see cref="LiveTipStore"/>).</summary>
public interface ILiveTipStore
{
    /// <inheritdoc cref="LiveTipStore.NextTipIdAsync"/>
    Task<long> NextTipIdAsync(CancellationToken cancellationToken);

    /// <inheritdoc cref="LiveTipStore.TipAsync"/>
    Task<LiveTipResult> TipAsync(LiveTipOrder order, CancellationToken cancellationToken);

    /// <inheritdoc cref="LiveTipStore.ReadTopTippersAsync"/>
    Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken);
}

/// <summary>
/// The live games' tips in the database (docs/THIET-KE-LIVE.md §5.13; the owner, 2026-11-13) — ONE store for the nine games, the game id
/// a parameter. A tip is ONE ledger transaction: a transfer of the tip from the tipper's main account to the house's live tips account
/// (<see cref="AccountKind.LiveTips"/>), referenced as <see cref="LedgerReferenceKind.LiveTip"/> by its <c>game.live_tip</c> row, written in
/// the same transaction — and so is the tip's line in the game's chat room (<c>game.live_chat</c>). Decided under the locks of both
/// accounts (ascending ids: the main account, then the singleton), on the balance the lock found: the login live, the game's switch open,
/// the balance enough. Answered only after the COMMIT. Never compacted: a standalone transaction, like a safe move.
/// </summary>
/// <remarks>
/// The error contract is <see cref="PostgresLedger.PostWithinLockedAsync"/>'s (<see cref="ILedger"/>): on an outcome not known, ask again
/// with the SAME order — the key finds the tip if it was applied, and answers it as it was (the original entries, their balance).
/// </remarks>
public sealed class LiveTipStore(NpgsqlDataSource dataSource, PostgresLedger ledger, TimeProvider time) : ILiveTipStore
{
    /// <summary>The largest tip: the largest gift of any live page, 20M (the owner, 2026-11-13). A brake — each lane checks its page's gifts.</summary>
    public const long MostAmount = 20_000_000;

    /// <summary>The longest dealer or sender name kept: display only (V385, V386), cut — never a reason to refuse a tip.</summary>
    public const int MostNameLength = 100;

    /// <summary>The most tippers a ranking reads.</summary>
    public const int MostTippers = 100;

    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    /// <summary>The id of the next tip: the ledger reference's, stated before the transaction. One a frame, whatever its attempts.</summary>
    public async Task<long> NextTipIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('game.live_tip_id_seq')", QuickStatement);
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <remarks>Throws as <see cref="PostgresLedger.PostWithinLockedAsync"/> does: on an outcome not known, ask again with the SAME order.</remarks>
    public async Task<LiveTipResult> TipAsync(LiveTipOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Amount is < 1 or > MostAmount || string.IsNullOrWhiteSpace(order.SenderName))
        {
            return LiveTipResult.Refused(LiveTipRefusal.Malformed);
        }

        var mains = await ledger.FindAccountsAsync(AccountKind.PlayerMain, [order.PlayerId], cancellationToken).ConfigureAwait(false);
        if (!mains.TryGetValue(order.PlayerId, out var main))
        {
            throw new InvalidOperationException($"Player {order.PlayerId} has no main account.");
        }

        var tips = await ledger.EnsureAccountAsync(AccountKind.LiveTips, null, cancellationToken).ConfigureAwait(false);
        var key = IdempotencyKey.From($"live:tip:{order.RequestId.ToString("N", CultureInfo.InvariantCulture)}");
        var now = time.GetUtcNow();
        try
        {
            var result = await ledger.PostWithinLockedAsync(
                    key,
                    TransactionKind.Transfer,
                    new LedgerReference(LedgerReferenceKind.LiveTip, order.TipId),
                    Intent(order),
                    [main, tips],
                    async (context, balances, ct) =>
                    {
                        await TakeAsync(context, order, now, balances[main], ct).ConfigureAwait(false);
                        return [new Posting(main, -order.Amount), new Posting(tips, order.Amount)];
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // Applied now, or earlier under the same key and intent: either way the entries are the tip's own, with their balance.
            var balance = result.Entries.Single(entry => entry.Account == main).BalanceAfter;
            return LiveTipResult.Of(new LiveTipTaken(order.TipId, order.Amount, balance));
        }
        catch (TipRefusedException refused)
        {
            return LiveTipResult.Refused(refused.Refusal);
        }
    }

    /// <summary>
    /// A game's top tippers over [<paramref name="from"/>, <paramref name="until"/>) — a business day's bounds (BusinessCalendar) — most first,
    /// ties by player id, at most <paramref name="count"/>: what each tipped in all, with their display name; test accounts and the crowd
    /// (kind 3) left out, as every ranking (the owner, 2026-11-13).
    /// </summary>
    public async Task<IReadOnlyList<LiveTipper>> ReadTopTippersAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostTippers);
        await using var command = dataSource.CreateCommand(
            """
            SELECT w.player_id, pl.display_name, w.amount
              FROM (SELECT t.player_id, sum(t.amount)::bigint AS amount
                      FROM game.live_tip AS t
                     WHERE t.game_id = $1 AND t.tipped_at >= $2 AND t.tipped_at < $3
                       AND NOT EXISTS (SELECT FROM identity.player AS p WHERE p.id = t.player_id AND (p.is_test_account OR p.kind = 3 OR p.status = 3))
                     GROUP BY t.player_id) AS w
              JOIN identity.player AS pl ON pl.id = w.player_id
             ORDER BY w.amount DESC, w.player_id
             LIMIT $4
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Timestamp(from));
        command.Parameters.Add(Timestamp(until));
        command.Parameters.Add(Integer(count));
        var tippers = new List<LiveTipper>(count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tippers.Add(new LiveTipper(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }

        return tippers;
    }

    /// <summary>The tip's own rows, once it may be taken: its <c>game.live_tip</c> row and its chat line. Refuses by throwing.</summary>
    private static async Task TakeAsync(LedgerTransactionContext context, LiveTipOrder order, DateTimeOffset now, long balance, CancellationToken cancellationToken)
    {
        await using (var login = context.CreateCommand(
            $"""
            SELECT 1
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = $1 AND l.player_id = $2 AND {LoginStateSql.IsLive("$3", "$4")}
            """))
        {
            login.Parameters.Add(Bigint(order.LoginId));
            login.Parameters.Add(Bigint(order.PlayerId));
            login.Parameters.Add(Timestamp(now));
            login.Parameters.Add(Timestamp(now - LoginPolicy.IdleLimit));
            if (await login.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
            {
                throw new TipRefusedException(LiveTipRefusal.SessionEnded);
            }
        }

        await using (var open = context.CreateCommand($"SELECT {GameSwitchStore.IsOpen("$1")}"))
        {
            open.Parameters.Add(Smallint(order.GameId));
            if (await open.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not true)
            {
                throw new TipRefusedException(LiveTipRefusal.GameClosed);
            }
        }

        // The balance the main account's lock found: no other move of the player's money comes between it and the transfer.
        if (balance < order.Amount)
        {
            throw new TipRefusedException(LiveTipRefusal.InsufficientFunds);
        }

        await using var rows = context.CreateCommand(
            """
            WITH tip AS (
                INSERT INTO game.live_tip (id, request_id, game_id, player_id, login_id, amount, dealer_session_id, dealer_name)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
                RETURNING id, game_id, player_id
            )
            INSERT INTO game.live_chat (game_id, kind, player_id, sender_name, tip_id)
            SELECT tip.game_id, 2, tip.player_id, $9, tip.id FROM tip
            """);
        rows.Parameters.Add(Bigint(order.TipId));
        rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = order.RequestId });
        rows.Parameters.Add(Smallint(order.GameId));
        rows.Parameters.Add(Bigint(order.PlayerId));
        rows.Parameters.Add(Bigint(order.LoginId));
        rows.Parameters.Add(Bigint(order.Amount));
        rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)order.DealerSessionId ?? DBNull.Value });
        rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)Cut(order.DealerName) ?? DBNull.Value });
        rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = Cut(order.SenderName)! });
        if (await rows.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException($"The tip {order.TipId} wrote no chat line.");
        }
    }

    /// <summary>
    /// Every value the tip writes, as the ledger hashes its intent: a resend must say the same. The names JSON-encoded — quoted and
    /// escaped — so that no two splittings of one text read as one intent (review of live-core-3, L4).
    /// </summary>
    private static string Intent(LiveTipOrder order) => string.Create(
        CultureInfo.InvariantCulture,
        $"live tip {order.RequestId:N}: id {order.TipId} game {order.GameId} player {order.PlayerId} login {order.LoginId} amount {order.Amount} dealer {order.DealerSessionId} {JsonSerializer.Serialize(Cut(order.DealerName))} sender {JsonSerializer.Serialize(Cut(order.SenderName))}");

    /// <summary>At most <see cref="MostNameLength"/> UTF-16 units — so at most as many characters as V385/V386 count — never half a pair.</summary>
    private static string? Cut(string? name) =>
        name is { Length: > MostNameLength } ? name[..(char.IsHighSurrogate(name[MostNameLength - 1]) ? MostNameLength - 1 : MostNameLength)] : name;

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Integer(int value) => new() { NpgsqlDbType = NpgsqlDbType.Integer, Value = value };

    private static NpgsqlParameter Timestamp(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    /// <summary>A refusal from inside the transaction: it rolls back whole, nothing written.</summary>
    private sealed class TipRefusedException(LiveTipRefusal refusal) : Exception($"The tip was refused: {refusal}.")
    {
        public LiveTipRefusal Refusal { get; } = refusal;
    }
}
