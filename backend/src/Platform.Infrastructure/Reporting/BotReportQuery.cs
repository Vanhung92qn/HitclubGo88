using Npgsql;

namespace Platform.Infrastructure.Reporting;

/// <summary>
/// A read-only P&amp;L picture of the betting bots (<c>identity.player.kind = 2</c>) for reconciliation and a dashboard number
/// (P7a.4). Bots move money through the real ledger, so their turnover and losses are already in the books; this only reads
/// and groups them. <see cref="NetBotLoss"/> is <see cref="IssuedToBots"/> − <see cref="HeldByBots"/>: the coins minted to
/// the bots that the bots no longer hold — what they have bled into the house (rake, capital) and any other winners. A
/// positive number is the bots feeding the economy as intended; it can swing negative on short-run variance.
/// </summary>
public sealed record BotReport(
    int BotsTotal,
    int BotsWithLogin,
    long IssuedToBots,
    long HeldByBots,
    long Turnover,
    long LedgerSum,
    IReadOnlyList<BotTopRow> TopByTurnover)
{
    /// <summary>Coins minted to bots that the bots no longer hold — their net loss into the house and other winners.</summary>
    public long NetBotLoss => IssuedToBots - HeldByBots;

    /// <summary>The whole ledger sums to zero: the books balance (the authoritative check is the <c>reconcile</c> command).</summary>
    public bool BooksBalanced => LedgerSum == 0;
}

/// <summary>A bot that wagered the most, with what it has staked, holds now, and has net lost.</summary>
public sealed record BotTopRow(string Name, long Turnover, long Held, long NetLoss);

/// <summary>
/// The crowd tier (P7c, <c>kind = 3</c>), apart from the bots: how many crowd identities lend their names (a name and nothing
/// else — no money), and each crowd pool's money: what was issued to it (its starting balance and top-ups), what it holds,
/// what it wagered. <see cref="NetPoolLoss"/> is what the pools' rounds and rake have cost them — positive when the room has
/// won from the crowd, negative when the crowd, leaning against the room, has won from it.
/// </summary>
public sealed record CrowdReport(int Identities, IReadOnlyList<CrowdPoolRow> Pools)
{
    public long IssuedToPools => Pools.Sum(pool => pool.Issued);

    public long HeldByPools => Pools.Sum(pool => pool.Held);

    public long NetPoolLoss => IssuedToPools - HeldByPools;

    public long Turnover => Pools.Sum(pool => pool.Turnover);
}

/// <summary>A game's crowd pool for one side (game.crowd_pool), with what was issued to it, what it holds and what it wagered.</summary>
public sealed record CrowdPoolRow(short GameId, short Side, long PlayerId, long Issued, long Held, long Turnover)
{
    public long NetLoss => Issued - Held;
}

public static class BotReportQuery
{
    // What each player wagered over its whole history, one row per player and game (THIET-KE-P7B §6.3): at a card table the
    // table's stake of each round played (table_stake — `staked` is the HOLD there, what a seat may lose at most, and it
    // comes back), elsewhere the bets less what voids and balancing gave back. The table stack's rounds (V505) are in the
    // statistics once their day is supplemented, the rest in report.uncounted_stack_positions.
    private const string Wagered =
        """
        wagered AS (
            SELECT w.player_id,
                   CASE WHEN EXISTS (SELECT 1 FROM game.card_game AS g WHERE g.game_id = w.game_id) THEN w.table_stake
                        ELSE w.staked - w.voided - w.refunded END AS turnover
              FROM (SELECT d.player_id, d.game_id, d.staked, d.voided, d.refunded, d.table_stake FROM report.player_day AS d
                    UNION ALL
                    SELECT c.player_id, c.game_id, c.staked, c.voided, c.refunded, c.table_stake
                      FROM report.horizon() AS h
                     CROSS JOIN LATERAL report.round_contributions(coalesce(h.rolled_up_until, '-infinity'::timestamptz), 'infinity'::timestamptz) AS c
                    UNION ALL
                    SELECT u.player_id, u.game_id, u.staked, u.voided, u.refunded, u.table_stake
                      FROM report.uncounted_stack_positions() AS u) AS w)
        """;

    // One row of totals. Each slice counts ONLY kind = 2 (humans are excluded): issued is the coin_issue credits to bots'
    // main accounts (sign-up grants + refills — coin issues are never compacted), held is every bot account's balance,
    // turnover is what bots wagered in every game net of what voids and balancing gave back — over their whole history:
    // the statistics up to the horizon and the rounds since (docs/THIET-KE-P7B.md §6.3) — and ledger_sum is the whole book,
    // zero when it balances.
    private const string TotalsSql =
        $$"""
        WITH bots AS (SELECT id FROM identity.player WHERE kind = 2),
        {{Wagered}}
        SELECT
          (SELECT count(*) FROM bots),
          (SELECT count(*) FROM bots b WHERE EXISTS (SELECT 1 FROM identity.login l WHERE l.player_id = b.id AND l.revoked_at IS NULL)),
          (SELECT coalesce(sum(e.amount), 0)::bigint
             FROM ledger.entry e
             JOIN ledger.account a ON a.id = e.account_id
             JOIN ledger.transaction tx ON tx.id = e.transaction_id
            WHERE a.kind = 1 AND a.owner_id IN (SELECT id FROM bots) AND tx.kind = 10 AND e.amount > 0),
          (SELECT coalesce(sum(a.balance), 0)::bigint
             FROM ledger.account a WHERE a.kind IN (1, 2) AND a.owner_id IN (SELECT id FROM bots)),
          (SELECT coalesce(sum(w.turnover), 0)::bigint FROM wagered w WHERE w.player_id IN (SELECT id FROM bots)),
          (SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account)
        """;

    private const string TopSql =
        $$"""
        WITH {{Wagered}}
        SELECT p.display_name,
               coalesce(t.turnover, 0)::bigint,
               coalesce(h.held, 0)::bigint,
               coalesce(i.issued, 0)::bigint
          FROM identity.player p
          LEFT JOIN (SELECT player_id, sum(turnover) AS turnover FROM wagered GROUP BY player_id) t
            ON t.player_id = p.id
          LEFT JOIN (SELECT owner_id, sum(balance) AS held FROM ledger.account WHERE kind IN (1, 2) GROUP BY owner_id) h
            ON h.owner_id = p.id
          LEFT JOIN (SELECT a.owner_id, sum(e.amount) AS issued
                       FROM ledger.entry e
                       JOIN ledger.account a ON a.id = e.account_id
                       JOIN ledger.transaction tx ON tx.id = e.transaction_id
                      WHERE a.kind = 1 AND tx.kind = 10 AND e.amount > 0
                      GROUP BY a.owner_id) i
            ON i.owner_id = p.id
         WHERE p.kind = 2
         ORDER BY coalesce(t.turnover, 0) DESC, p.id
         LIMIT @top
        """;

    // The crowd (P7c): the identities are the kind-3 players that are no game's pool; each pool's issued, held and wagered are
    // counted as the bots' are above.
    private const string CrowdIdentitiesSql =
        """
        SELECT count(*)
          FROM identity.player AS p
         WHERE p.kind = 3
           AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
        """;

    private const string CrowdPoolsSql =
        $$"""
        WITH {{Wagered}}
        SELECT c.game_id, c.side, c.player_id,
               coalesce(i.issued, 0)::bigint,
               coalesce(h.held, 0)::bigint,
               coalesce(t.turnover, 0)::bigint
          FROM game.crowd_pool AS c
          LEFT JOIN (SELECT a.owner_id, sum(e.amount) AS issued
                       FROM ledger.entry e
                       JOIN ledger.account a ON a.id = e.account_id
                       JOIN ledger.transaction tx ON tx.id = e.transaction_id
                      WHERE a.kind = 1 AND tx.kind = 10 AND e.amount > 0 AND a.owner_id IN (SELECT player_id FROM game.crowd_pool)
                      GROUP BY a.owner_id) AS i
            ON i.owner_id = c.player_id
          LEFT JOIN (SELECT owner_id, sum(balance) AS held
                       FROM ledger.account
                      WHERE kind IN (1, 2) AND owner_id IN (SELECT player_id FROM game.crowd_pool)
                      GROUP BY owner_id) AS h
            ON h.owner_id = c.player_id
          LEFT JOIN (SELECT player_id, sum(turnover) AS turnover
                       FROM wagered
                      WHERE player_id IN (SELECT player_id FROM game.crowd_pool)
                      GROUP BY player_id) AS t
            ON t.player_id = c.player_id
         ORDER BY c.game_id, c.side
        """;

    public static async Task<BotReport> RunAsync(NpgsqlDataSource dataSource, int top, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        int botsTotal;
        int botsWithLogin;
        long issued;
        long held;
        long turnover;
        long ledgerSum;
        await using (var totals = dataSource.CreateCommand(TotalsSql))
        await using (var reader = await totals.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            botsTotal = (int)reader.GetInt64(0);
            botsWithLogin = (int)reader.GetInt64(1);
            issued = reader.GetInt64(2);
            held = reader.GetInt64(3);
            turnover = reader.GetInt64(4);
            ledgerSum = reader.GetInt64(5);
        }

        var topRows = new List<BotTopRow>();
        if (top > 0 && botsTotal > 0)
        {
            await using var command = dataSource.CreateCommand(TopSql);
            command.Parameters.AddWithValue("top", top);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                var botTurnover = reader.GetInt64(1);
                var botHeld = reader.GetInt64(2);
                var botIssued = reader.GetInt64(3);
                topRows.Add(new BotTopRow(name, botTurnover, botHeld, botIssued - botHeld));
            }
        }

        return new BotReport(botsTotal, botsWithLogin, issued, held, turnover, ledgerSum, topRows);
    }

    /// <summary>The crowd tier's picture (<see cref="CrowdReport"/>): read-only, like the bots'.</summary>
    public static async Task<CrowdReport> CrowdAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        int identities;
        await using (var count = dataSource.CreateCommand(CrowdIdentitiesSql))
        {
            identities = (int)(long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        var pools = new List<CrowdPoolRow>();
        await using var command = dataSource.CreateCommand(CrowdPoolsSql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new CrowdPoolRow(
                reader.GetInt16(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5)));
        }

        return new CrowdReport(identities, pools);
    }
}
