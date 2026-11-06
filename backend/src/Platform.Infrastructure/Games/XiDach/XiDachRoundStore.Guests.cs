using System.Globalization;
using Games.XiDach;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Games.XiDach;

/// <summary>
/// The public tables' virtual guests (docs/THIET-KE-XI-HOANG-GIA.md §19, the owner's Q23–Q29): crowd names the driver seats at a round's
/// opening, that bet for show and play real cards — a hand dealt with the players', its draws decided by <see cref="GuestBrain"/> under the
/// lease, checked by the dealer, a cross bet's target — and hold no money: nothing here posts to the ledger, and the database refuses a
/// crowd name any seat, position or bet of a player (V264).
/// </summary>
public sealed partial class XiDachRoundStore
{
    /// <summary>The most guests at a table (V264's trigger holds it too).</summary>
    public const int MostGuests = 3;

    /// <summary>What a round's opening rolls its guests back to when the database refuses them: the round opens without them.</summary>
    private const string GuestSavepoint = "xidach_guests";

    private static readonly Action<ILogger, long, long, Exception?> GuestsRefused = LoggerMessage.Define<long, long>(
        LogLevel.Error, default, "Xi Dach: the guests of table {TableId} were refused at the opening of round {RoundId}: it opened with its guests as they were");

    /// <summary>What a guest's shown wallet gains or loses on its shown bet: as a player's main stake would, a double loss's extra counted.</summary>
    public static long ShownNet(long amount, HandResult result) =>
        checked(Paytable.MainReturned(amount, result) - amount - Paytable.MainExtra(amount, result));

    /// <summary>The guests seated at a table now, in the order they came.</summary>
    public Task<IReadOnlyList<XiDachGuestRow>> ReadGuestsAsync(long tableId, CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlyList<XiDachGuestRow>>((sql, token) => ReadGuestsAsync(sql, tableId, token), cancellationToken);

    /// <summary>The names seated as guests at any table of the game now: a name sits at one table at a time.</summary>
    public Task<IReadOnlySet<long>> ReadSeatedGuestsAsync(CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlySet<long>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT g.player_id FROM game.xidach_guest AS g JOIN game.xidach_table AS t ON t.id = g.table_id
                     WHERE t.game_id = $1 AND g.left_at IS NULL
                    """);
                read.Parameters.Add(Smallint(GameId));
                return (await ReadLongsAsync(read, token).ConfigureAwait(false)).ToHashSet();
            },
            cancellationToken);

    /// <summary>
    /// The crowd's names (kind 3: a name, no wallet, no login) the tables may seat as guests and the virtual top may race: not test accounts,
    /// not Tài Xỉu's pools (as Keno's and Baccarat's crowds read them).
    /// </summary>
    public Task<IReadOnlyList<XiDachCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken) =>
        PlainAsync<IReadOnlyList<XiDachCrowdName>>(
            async (sql, token) =>
            {
                await using var read = sql(
                    """
                    SELECT p.id, p.display_name, p.created_at
                      FROM identity.player AS p
                     WHERE p.kind = 3
                       AND NOT p.is_test_account
                       AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
                     ORDER BY p.id
                    """);
                var names = new List<XiDachCrowdName>();
                await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    names.Add(new XiDachCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
                }

                return names;
            },
            cancellationToken);

    /// <summary>
    /// A guest's decision in the draw phase (§19.3, Q28): under the lease and the table's lock, the round drawing and its "chống non" not yet
    /// due, the guest's hand open — <see cref="GuestBrain"/> decides from the guest's own cards alone; the card or the stand is written as a
    /// player's is, its command id <c>g</c> + d (a card) or s (a stand) + the hand's count of cards: a hand decides once at each count, so no
    /// two moves of a guest share an id; a step taken again after one that committed unseen decides afresh on the hand as it now stands. What it
    /// did.
    /// </summary>
    public Task<XiDachGuestAct> GuestMoveAsync(XiDachLease lease, long roundId, long guestId, IRandomSource random, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(random);
        return PlainAsync(
            async (sql, token) =>
            {
                var table = await LockRoundTableAsync(sql, roundId, token).ConfigureAwait(false);
                if (table is null || !await LeaseHeldAsync(sql, lease, token).ConfigureAwait(false))
                {
                    return XiDachGuestAct.None;
                }

                var (round, clock) = await ReadRoundAsync(sql, roundId, token).ConfigureAwait(false);
                if (round is not { Status: XiDachRoundStatus.Drawing, Solo: false, DrawAt: { } drawAt, AutoDrawAt: { } autoDrawAt, HostAt: { } hostAt }
                    || clock < drawAt || clock >= autoDrawAt || clock >= hostAt)
                {
                    return XiDachGuestAct.None;
                }

                // A hand fixed at the deal (a natural on either side: nobody had a turn, R6, Q5) decides nothing.
                var key = new HandKey(guestId, 0);
                if (!round.IsGuest(key) || round.Hands.SingleOrDefault(hand => hand.Key == key) is not { IsDone: false, DealerCount: null } hand)
                {
                    return XiDachGuestAct.None;
                }

                var draws = GuestBrain.Draws(hand.Cards, random);
                var commandId = string.Create(CultureInfo.InvariantCulture, $"g{(draws ? 'd' : 's')}{hand.Cards.Count}");
                var after = draws ? hand with { Cards = [.. hand.Cards, Deck.Draw(AllCards(round), random)] } : hand with { Stood = true };
                await WriteHandAsync(sql, roundId, hand, after, token).ConfigureAwait(false);
                await WriteMoveAsync(sql, roundId, guestId, commandId, draws ? MoveDraw : MoveStand, 0, token).ConfigureAwait(false);
                await AfterHandAsync(sql, round, Replace(round.Hands, after), clock, TimeSpan.Zero, token).ConfigureAwait(false);
                await BumpAsync(sql, table.Id, token).ConfigureAwait(false);
                return draws ? XiDachGuestAct.Drew : XiDachGuestAct.Stood;
            },
            cancellationToken);
    }

    /// <summary>
    /// A public table's guests at its round's opening (§19.3, Q24), under the table's lock: <paramref name="planner"/> is asked its plan from what
    /// the opening sees; those the plan sends away leave; the table keeps a seat free, at most <see cref="MostGuests"/> guests, and none while no
    /// player sits — the newest beyond go —; those coming sit while there is room (a name seated elsewhere meanwhile is passed over); then each
    /// guest seated now that the plan bets for shows its bet from the betting's opening plus its delay, within the betting. No plan sends every
    /// guest away. A planner that fails, or guests the database refuses, roll the guests back to their savepoint: the round opens with them as
    /// they were.
    /// </summary>
    private async Task SeatGuestsAsync(
        Sql sql,
        XiDachTableRow table,
        long roundId,
        DateTimeOffset bettingAt,
        DateTimeOffset closesAt,
        Func<XiDachGuestSight, XiDachGuestPlan?>? planner,
        CancellationToken cancellationToken)
    {
        await using (var save = sql($"SAVEPOINT {GuestSavepoint}"))
        {
            await save.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            long players;
            await using (var count = sql("SELECT count(*) FROM game.xidach_seat WHERE table_id = $1 AND left_at IS NULL"))
            {
                count.Parameters.Add(Bigint(table.Id));
                players = (long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }

            XiDachGuestPlan? plan = null;
            if (planner is not null)
            {
                IReadOnlySet<long> elsewhere;
                await using (var read = sql(
                    """
                    SELECT g.player_id FROM game.xidach_guest AS g JOIN game.xidach_table AS t ON t.id = g.table_id
                     WHERE t.game_id = $1 AND g.left_at IS NULL AND g.table_id <> $2
                    """))
                {
                    read.Parameters.Add(Smallint(GameId));
                    read.Parameters.Add(Bigint(table.Id));
                    elsewhere = (await ReadLongsAsync(read, cancellationToken).ConfigureAwait(false)).ToHashSet();
                }

                var sight = new XiDachGuestSight(
                    table, (int)players, await ReadGuestsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false), elsewhere,
                    await ReadClockAsync(sql, cancellationToken).ConfigureAwait(false));
                try
                {
                    plan = planner(sight);
                }
                catch (Exception failed) when (failed is not OperationCanceledException)
                {
                    throw new GuestPlanFailedException(failed);
                }
            }

            if (plan is { Leaving.Count: > 0 })
            {
                await using var leave = sql("UPDATE game.xidach_guest SET left_at = clock_timestamp() WHERE table_id = $1 AND left_at IS NULL AND player_id = ANY ($2)");
                leave.Parameters.Add(Bigint(table.Id));
                leave.Parameters.Add(Bigints(plan.Leaving));
                await leave.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var room = plan is null || players == 0 ? 0 : (int)Math.Max(0, Math.Min(MostGuests, table.Capacity - 1 - players));
            await using (var beyond = sql(
                """
                UPDATE game.xidach_guest SET left_at = clock_timestamp()
                 WHERE id IN (SELECT g.id FROM game.xidach_guest AS g WHERE g.table_id = $1 AND g.left_at IS NULL ORDER BY g.joined_at, g.id OFFSET $2)
                """))
            {
                beyond.Parameters.Add(Bigint(table.Id));
                beyond.Parameters.Add(Integer(room));
                await beyond.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var seated = await ReadGuestsAsync(sql, table.Id, cancellationToken).ConfigureAwait(false);
            var guests = seated.Count;
            foreach (var coming in plan?.Coming ?? [])
            {
                if (guests >= room)
                {
                    break;
                }

                await using var sit = sql(
                    """
                    INSERT INTO game.xidach_guest (table_id, player_id, joined_at, wallet_shown) VALUES ($1, $2, clock_timestamp(), $3)
                    ON CONFLICT (player_id) WHERE left_at IS NULL DO NOTHING
                    """);
                sit.Parameters.Add(Bigint(table.Id));
                sit.Parameters.Add(Bigint(coming.PlayerId));
                sit.Parameters.Add(Bigint(Math.Clamp(coming.WalletShown, 0, MoneyLimits.MaxAbsoluteAmount)));
                guests += await sit.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach (var bet in plan?.Bets ?? [])
            {
                var shownAt = bettingAt + (bet.ShownAfter < TimeSpan.Zero ? TimeSpan.Zero : bet.ShownAfter);
                if (bet.Amount <= 0 || bet.Amount > MoneyLimits.MaxAbsoluteAmount || shownAt >= closesAt)
                {
                    continue;
                }

                await using var write = sql(
                    """
                    INSERT INTO game.xidach_guest_bet (round_id, player_id, amount, shown_at)
                    SELECT $1, $2, $3, $4
                     WHERE EXISTS (SELECT 1 FROM game.xidach_guest AS g WHERE g.table_id = $5 AND g.player_id = $2 AND g.left_at IS NULL)
                    ON CONFLICT (round_id, player_id) DO NOTHING
                    """);
                write.Parameters.Add(Bigint(roundId));
                write.Parameters.Add(Bigint(bet.PlayerId));
                write.Parameters.Add(Bigint(bet.Amount));
                write.Parameters.Add(At(shownAt));
                write.Parameters.Add(Bigint(table.Id));
                await write.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception refused) when (refused is PostgresException or GuestPlanFailedException)
        {
            await using (var rollback = sql($"ROLLBACK TO SAVEPOINT {GuestSavepoint}"))
            {
                await rollback.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            GuestsRefused(Logger, table.Id, roundId, refused);
        }
    }

    /// <summary>The guests' planner failed at a round's opening: the guests roll back, the round opens.</summary>
    private sealed class GuestPlanFailedException(Exception inner) : Exception("The Xi Dach guests' planner failed.", inner);

    /// <summary>
    /// The guests of tables no player sits at leave (§19.3, Q24: guests only while a player sits) — the driver's tidy step, since such a table
    /// opens no round to send them away. A guest whose bet stands in the table's live round stays until it ends. The tables are locked first,
    /// in ascending order, as every other writer of a table's guests locks them. How many guests left.
    /// </summary>
    public Task<int> EndIdleGuestsAsync(CancellationToken cancellationToken) =>
        PlainAsync(
            async (sql, token) =>
            {
                long[] tables;
                await using (var idle = sql(
                    """
                    SELECT t.id FROM game.xidach_table AS t
                     WHERE t.game_id = $1 AND t.kind = 1
                       AND EXISTS (SELECT 1 FROM game.xidach_guest AS g WHERE g.table_id = t.id AND g.left_at IS NULL)
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
                     ORDER BY t.id
                       FOR UPDATE
                    """))
                {
                    idle.Parameters.Add(Smallint(GameId));
                    tables = await ReadLongsAsync(idle, token).ConfigureAwait(false);
                }

                if (tables.Length == 0)
                {
                    return 0;
                }

                long[] ended;
                await using (var leave = sql(
                    """
                    UPDATE game.xidach_guest AS g SET left_at = clock_timestamp()
                     WHERE g.table_id = ANY ($1) AND g.left_at IS NULL
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = g.table_id AND s.left_at IS NULL)
                       AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r JOIN game.xidach_guest_bet AS b ON b.round_id = r.id
                                        WHERE r.table_id = g.table_id AND r.status IN (1, 2, 3) AND b.player_id = g.player_id)
                    RETURNING g.table_id
                    """))
                {
                    leave.Parameters.Add(Bigints(tables));
                    ended = await ReadLongsAsync(leave, token).ConfigureAwait(false);
                }

                foreach (var table in ended.Distinct())
                {
                    await BumpAsync(sql, table, token).ConfigureAwait(false);
                }

                return ended.Length;
            },
            cancellationToken);

    /// <summary>
    /// A player comes to a public table its guests fill: the newest guest without a bet in the live round gives its seat up — a guest never
    /// keeps a player standing while it can leave (§19.3, Q24). Nothing when the table has a seat free.
    /// </summary>
    private static async Task MakeRoomForAPlayerAsync(Sql sql, XiDachTableRow table, CancellationToken cancellationToken)
    {
        await using var leave = sql(
            """
            UPDATE game.xidach_guest AS g SET left_at = clock_timestamp()
             WHERE g.id = (SELECT x.id FROM game.xidach_guest AS x
                            WHERE x.table_id = $1 AND x.left_at IS NULL
                              AND NOT EXISTS (SELECT 1 FROM game.xidach_round AS r JOIN game.xidach_guest_bet AS b ON b.round_id = r.id
                                               WHERE r.table_id = x.table_id AND r.status IN (1, 2, 3) AND b.player_id = x.player_id)
                            ORDER BY x.joined_at DESC, x.id DESC
                            LIMIT 1)
               AND (SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = $1 AND s.left_at IS NULL)
                 + (SELECT count(*) FROM game.xidach_guest AS q WHERE q.table_id = $1 AND q.left_at IS NULL) >= $2
            """);
        leave.Parameters.Add(Bigint(table.Id));
        leave.Parameters.Add(Integer(table.Capacity));
        await leave.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The settled round's guests, as their seats show them (§19.3): each wallet still at the table gains or loses its shown bet by its hand's
    /// result — <see cref="ShownNet"/>, kept within 0 and 2^53 − 1 — in the settlement's own transaction. No money: a display row.
    /// </summary>
    private static async Task ShowGuestResultsAsync(Sql sql, XiDachRoundRow round, RoundSettlement settlement, CancellationToken cancellationToken)
    {
        foreach (var bet in round.GuestBets)
        {
            if (!settlement.Results.TryGetValue(new HandKey(bet.PlayerId, 0), out var result))
            {
                continue;
            }

            var net = ShownNet(bet.Amount, result);
            if (net == 0)
            {
                continue;
            }

            await using var show = sql(
                """
                UPDATE game.xidach_guest SET wallet_shown = least(greatest(wallet_shown + $3, 0), 9007199254740991)
                 WHERE table_id = $1 AND player_id = $2 AND left_at IS NULL
                """);
            show.Parameters.Add(Bigint(round.TableId));
            show.Parameters.Add(Bigint(bet.PlayerId));
            show.Parameters.Add(Bigint(net));
            await show.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<XiDachGuestRow>> ReadGuestsAsync(Sql sql, long tableId, CancellationToken cancellationToken)
    {
        await using var read = sql(
            "SELECT g.player_id, g.joined_at, g.wallet_shown FROM game.xidach_guest AS g WHERE g.table_id = $1 AND g.left_at IS NULL ORDER BY g.joined_at, g.id");
        read.Parameters.Add(Bigint(tableId));
        var guests = new List<XiDachGuestRow>();
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            guests.Add(new XiDachGuestRow(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2)));
        }

        return guests;
    }
}
