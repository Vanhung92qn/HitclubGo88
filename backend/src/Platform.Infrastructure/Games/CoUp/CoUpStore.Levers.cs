using Games.CoUp;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>What played on a round (<c>game.coup_rigging.lever</c>, V333).</summary>
public enum CoUpLever : short
{
    /// <summary>The bias by label: the strongest of 64 arrangements for the higher rank.</summary>
    Bias = 1,

    /// <summary>An order: the strongest of 64 for its player.</summary>
    Strong = 2,

    /// <summary>An order: the weakest of 64 for its player.</summary>
    Weak = 3,

    /// <summary>An order: the thirty digits the admin wrote, for the next round of its table.</summary>
    Exact = 4,

    /// <summary>A bot plays the round to lose (step D2).</summary>
    Give = 5,
}

/// <summary>What an admin's order asks (<c>game.coup_arrangement_order.kind</c>, V333).</summary>
public enum CoUpOrderKind : short
{
    /// <summary>The player's next round starts with the strongest of 64 arrangements for its side.</summary>
    Strong = 1,

    /// <summary>The player's next round starts with the weakest of 64 for its side.</summary>
    Weak = 2,

    /// <summary>The table's next round starts with the arrangement written in the order.</summary>
    Exact = 3,
}

/// <summary>A lever that chose a round's arrangement: its order (if one), the player it was for, Red's edge in what it chose.</summary>
internal sealed record CoUpRigging(CoUpLever Lever, long? OrderId, long? PlayerId, int Edge);

// The admin's levers on a round's arrangement (docs/THIET-KE-CO-UP.md §11, owner-approved 2026-11-10): chosen when the round starts, in
// the start's own transaction and under the table's lock — nobody has seen a piece of it yet. The order applied (1 -> 2, conditionally),
// the log line and the round commit together or not at all; the round stores the arrangement it plays, whatever chose it, so its moves,
// its replay, its settlement and its reconciliation never need to know a lever played.
public sealed partial class CoUpStore
{
    // Effective labels (coalesce(identity.player.label, kind), V034): the bias ranks these three; every other is "other".
    private const short TestLabel = 6;
    private const short BotLabel = 2;
    private const short VipLabel = 7;

    /// <summary>
    /// Whether the admin's levers play: the lab gate (sign-up closed), the host's to say. Off, every round starts with an arrangement
    /// shuffled at random, whatever orders wait.
    /// </summary>
    public Func<bool> LeversOn { get; init; } = static () => false;

    // The arrangement a round starts with: the table's exact order first, else either player's order (the older first; its row locked, so
    // a cancel waits for the start), else the bias in its percent of the rounds whose players rank differently; the plain shuffle without.
    private async Task<(Arrangement Arrangement, CoUpRigging? Rigging)> ChooseArrangementAsync(
        Sql sql, long tableId, long red, long black, CancellationToken token)
    {
        if (!LeversOn())
        {
            return (Arrangement.Shuffle(random), null);
        }

        await using (var exact = sql(
            """
            SELECT id, arrangement FROM game.coup_arrangement_order
             WHERE game_id = $1 AND status = 1 AND kind = 3 AND table_id = $2
             ORDER BY id
             LIMIT 1
               FOR UPDATE
            """))
        {
            exact.Parameters.Add(Smallint(GameId));
            exact.Parameters.Add(Bigint(tableId));
            await using var reader = await exact.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                // The order's CHECK holds each side's exact set: what V333 let in parses.
                var written = Arrangement.Parse(reader.GetString(1));
                return (written, new CoUpRigging(CoUpLever.Exact, reader.GetInt64(0), null, ArrangementLevers.Edge(written, Side.Red)));
            }
        }

        await using (var order = sql(
            """
            SELECT id, player_id, kind FROM game.coup_arrangement_order
             WHERE game_id = $1 AND status = 1 AND kind IN (1, 2) AND player_id IN ($2, $3)
             ORDER BY id
             LIMIT 1
               FOR UPDATE
            """))
        {
            order.Parameters.Add(Smallint(GameId));
            order.Parameters.Add(Bigint(red));
            order.Parameters.Add(Bigint(black));
            await using var reader = await order.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var player = reader.GetInt64(1);
                var side = player == red ? Side.Red : Side.Black;
                var (chosen, lever) = (CoUpOrderKind)reader.GetInt16(2) == CoUpOrderKind.Strong
                    ? (ArrangementLevers.Strongest(side, random), CoUpLever.Strong)
                    : (ArrangementLevers.Weakest(side, random), CoUpLever.Weak);
                return (chosen, new CoUpRigging(lever, reader.GetInt64(0), player, ArrangementLevers.Edge(chosen, Side.Red)));
            }
        }

        short percent;
        short[] ranks;
        await using (var bias = sql("SELECT bias_percent, rank_test, rank_bot, rank_vip, rank_other FROM game.coup_bias WHERE game_id = $1"))
        {
            bias.Parameters.Add(Smallint(GameId));
            await using var reader = await bias.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
            {
                return (Arrangement.Shuffle(random), null);
            }

            percent = reader.GetInt16(0);
            ranks = [reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)];
        }

        if (percent <= 0)
        {
            return (Arrangement.Shuffle(random), null);
        }

        var labels = new Dictionary<long, short>();
        await using (var players = sql("SELECT id, coalesce(label, kind) FROM identity.player WHERE id IN ($1, $2)"))
        {
            players.Parameters.Add(Bigint(red));
            players.Parameters.Add(Bigint(black));
            await using var reader = await players.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                labels[reader.GetInt64(0)] = reader.GetInt16(1);
            }
        }

        int RankOf(long player) => labels.GetValueOrDefault(player) switch
        {
            TestLabel => ranks[0],
            BotLabel => ranks[1],
            VipLabel => ranks[2],
            _ => ranks[3],
        };

        if (ArrangementLevers.Favoured(RankOf(red), RankOf(black)) is not { } favoured || random.NextBelow(100) >= percent)
        {
            return (Arrangement.Shuffle(random), null);
        }

        var biased = ArrangementLevers.Strongest(favoured, random);
        return (biased, new CoUpRigging(CoUpLever.Bias, null, favoured == Side.Red ? red : black, ArrangementLevers.Edge(biased, Side.Red)));
    }

    // The lever written with the round it chose for (the round's row already in): its order applied (locked above, so it moves), its line.
    private static async Task WriteRiggingAsync(Sql sql, long roundId, CoUpRigging rigging, DateTimeOffset at, CancellationToken token)
    {
        if (rigging.OrderId is { } orderId)
        {
            await using var apply = sql("UPDATE game.coup_arrangement_order SET status = 2, round_id = $2, applied_at = $3 WHERE id = $1 AND status = 1");
            apply.Parameters.Add(Bigint(orderId));
            apply.Parameters.Add(Bigint(roundId));
            apply.Parameters.Add(At(at));
            if (await apply.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Co Up arrangement order {orderId} moved under its lock.");
            }
        }

        await using var insert = sql("INSERT INTO game.coup_rigging (round_id, lever, order_id, player_id, edge) VALUES ($1, $2, $3, $4, $5)");
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Smallint((short)rigging.Lever));
        insert.Parameters.Add(BigintOrNull(rigging.OrderId));
        insert.Parameters.Add(BigintOrNull(rigging.PlayerId));
        insert.Parameters.Add(Integer(rigging.Edge));
        await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }
}
