using System.Collections.Immutable;
using Games.Chan;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Chan;

// The admin's levers (docs/THIET-KE-CHAN.md §15, owner-approved 2026-11-07), read and applied at a round's flip inside the flip's own
// transaction: nobody has seen a card before it, so the deck may be chosen again there, and the stock policy with it. The steer row,
// the order applied (1 -> 2, conditionally) and the flip itself commit together or not at all.
public sealed partial class ChanRoundStore
{
    // Effective labels (coalesce(identity.player.label, kind), V034): the bias ranks these three; every other is "other".
    private const short TestLabel = 6;
    private const short BotLabel = 2;
    private const short VipLabel = 7;

    // A bot of the card reserve is a player of kind 2 (identity.player.kind): the auto-lose feeds them and starves the people.
    private const short BotKind = 2;

    /// <summary>
    /// Whether the admin's levers play: the lab gate (sign-up closed), the host's to say. Off, every round deals the deck drawn at its
    /// start and draws from the top, whatever orders wait.
    /// </summary>
    public Func<bool> LeversOn { get; init; } = static () => false;

    /// <summary>The source of the levers' choices: the bias's and the auto-lose's rolls, the candidate decks (cryptographic, rule 15).</summary>
    public IRandomSource Random { get; init; } = new CryptoRandomSource();

    /// <summary>The game's settings the bots read: whether they play (the admin page's switch, V322).</summary>
    public async Task<bool> ReadBotsOnAsync(CancellationToken cancellationToken)
    {
        await using var read = dataSource.CreateCommand("SELECT bots FROM game.chan_settings WHERE game_id = $1", QuickStatement);
        read.Parameters.Add(Smallint(GameId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    /// <summary>
    /// One step on a round — a seat's move or the clock's. When it deals (the flip) and a lever plays, the deck and the stock policy are
    /// chosen and written first (<c>game.chan_steer</c>, an order applied), and the step is taken again on the round they make: the same
    /// state but for its setup, which nothing has read yet.
    /// </summary>
    private async Task<RoundChange> StepAsync(Sql sql, ChanRoundRead read, Round round, Func<Round, RoundChange> step, CancellationToken token)
    {
        var change = step(round);
        if (!change.Accepted || round.Stage != Stage.DealerDraw || change.Round.Stage == Stage.DealerDraw || read.Steer is not null || !LeversOn()
            || change.Events.OfType<RoundEvent.DealerFound>().FirstOrDefault() is not { } found)
        {
            return change;
        }

        if (await ChooseSteerAsync(sql, read, round.Setup, found.StockGroup, found.FlipGroup, token).ConfigureAwait(false) is not { } steer)
        {
            return change;
        }

        var again = step(round with { Setup = round.Setup with { Deck = steer.Deck, Policy = steer.Policy } });
        if (!again.Accepted || again.Round.Stage == Stage.DealerDraw)
        {
            throw new InvalidOperationException($"Chan round {read.Id}: the steered deck does not deal as the drawn one did.");
        }

        await WriteSteerAsync(sql, read.Id, steer, token).ConfigureAwait(false);
        return again;
    }

    // The lever of a flip: a seated player's pending order first (its row locked: a cancel waits for the flip), else the auto-lose in its
    // percent of the rounds bots and people play together, else the bias in its percent of rounds; none without them.
    private async Task<ChanSteer?> ChooseSteerAsync(Sql sql, ChanRoundRead read, RoundSetup setup, int stockGroup, int flipGroup, CancellationToken token)
    {
        await using (var order = sql(
            """
            SELECT id, player_id, kind FROM game.chan_hand_order
             WHERE game_id = $1 AND status = 1 AND player_id = ANY ($2)
             ORDER BY id
             LIMIT 1
               FOR UPDATE
            """))
        {
            order.Parameters.Add(Smallint(GameId));
            order.Parameters.Add(Bigints(read.PlayerIds));
            await using var reader = await order.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                var player = reader.GetInt64(1);
                var target = read.PlaceOf(player);
                var others = Enumerable.Range(0, setup.Seats).Where(place => place != target).ToImmutableArray();
                // A heaven win that could not be built (no try of DealSteering.HeavenAttempts passed) steers nothing: its order waits for the next round.
                return (ChanOrderKind)reader.GetInt16(2) switch
                {
                    ChanOrderKind.HeavenWin => DealSteering.HeavenWin(setup, stockGroup, flipGroup, target, Random) is { } heaven
                        ? new ChanSteer(ChanLever.HeavenWin, id, player, heaven, StockPolicy.None)
                        : null,
                    ChanOrderKind.WinEarly => new ChanSteer(
                        ChanLever.WinEarly, id, player, DealSteering.Strongest(setup, stockGroup, flipGroup, target, Random), new StockPolicy([target], others)),
                    _ => new ChanSteer(
                        ChanLever.NeverWin, id, player, DealSteering.Weakest(setup, stockGroup, flipGroup, target, Random), new StockPolicy([], [target])),
                };
            }
        }

        var kinds = new Dictionary<long, (short Kind, short Label)>();
        await using (var players = sql("SELECT id, kind, coalesce(label, kind) FROM identity.player WHERE id = ANY ($1)"))
        {
            players.Parameters.Add(Bigints(read.PlayerIds));
            await using var reader = await players.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                kinds[reader.GetInt64(0)] = (reader.GetInt16(1), reader.GetInt16(2));
            }
        }

        var bots = Enumerable.Range(0, setup.Seats).Where(place => kinds.GetValueOrDefault(read.PlayerIds[place]).Kind == BotKind).ToImmutableArray();
        if (!bots.IsEmpty && bots.Length < setup.Seats)
        {
            await using var percent = sql("SELECT coalesce((SELECT auto_lose_percent FROM game.result_control WHERE game_id = $1), 0)");
            percent.Parameters.Add(Smallint(GameId));
            var autoLose = Convert.ToInt32(await percent.ExecuteScalarAsync(token).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
            if (autoLose > 0 && Random.NextBelow(100) < autoLose)
            {
                var people = Enumerable.Range(0, setup.Seats).Where(place => !bots.Contains(place)).ToImmutableArray();
                return new ChanSteer(ChanLever.AutoLose, null, null, setup.Deck, new StockPolicy(bots, people));
            }
        }

        short biasPercent;
        short[] ranks;
        await using (var bias = sql("SELECT bias_percent, rank_test, rank_bot, rank_vip, rank_other FROM game.chan_settings WHERE game_id = $1"))
        {
            bias.Parameters.Add(Smallint(GameId));
            await using var reader = await bias.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
            {
                return null;
            }

            biasPercent = reader.GetInt16(0);
            ranks = [reader.GetInt16(1), reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4)];
        }

        if (biasPercent <= 0 || Random.NextBelow(100) >= biasPercent)
        {
            return null;
        }

        var byPlace = read.PlayerIds
            .Select(player => (int)(kinds.GetValueOrDefault(player).Label switch { TestLabel => ranks[0], BotLabel => ranks[1], VipLabel => ranks[2], _ => ranks[3] }))
            .ToArray();
        return DealSteering.Bias(setup, stockGroup, flipGroup, byPlace, Random) is { } biased
            ? new ChanSteer(ChanLever.Bias, null, null, biased, StockPolicy.None)
            : null;
    }

    // The flip's lever written with it: its order applied (locked above, so it moves), its steer row.
    private static async Task WriteSteerAsync(Sql sql, long roundId, ChanSteer steer, CancellationToken token)
    {
        if (steer.OrderId is { } orderId)
        {
            await using var apply = sql("UPDATE game.chan_hand_order SET status = 2, round_id = $2, applied_at = clock_timestamp() WHERE id = $1 AND status = 1");
            apply.Parameters.Add(Bigint(orderId));
            apply.Parameters.Add(Bigint(roundId));
            if (await apply.ExecuteNonQueryAsync(token).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException($"Chan hand order {orderId} moved under its lock.");
            }
        }

        await using var insert = sql(
            "INSERT INTO game.chan_steer (round_id, lever, order_id, target_player, deck, fed, starved) VALUES ($1, $2, $3, $4, $5, $6, $7)");
        insert.Parameters.Add(Bigint(roundId));
        insert.Parameters.Add(Smallint((short)steer.Lever));
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)steer.OrderId ?? DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)steer.TargetPlayer ?? DBNull.Value });
        insert.Parameters.Add(Smallints(steer.Deck.Select(card => (short)card.Id)));
        insert.Parameters.Add(Smallints(steer.Policy.Fed.Select(seat => (short)seat)));
        insert.Parameters.Add(Smallints(steer.Policy.Starved.Select(seat => (short)seat)));
        await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }
}
