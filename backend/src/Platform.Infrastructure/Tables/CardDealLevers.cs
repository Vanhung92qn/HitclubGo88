using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// A card game's standing bias (<c>game.card_deal_bias</c>, V093): the share of its deals steered by the seats' labels, and
/// the rank it gives each label (V097).
/// </summary>
public sealed record CardDealBiasRow(short GameId, short Percent, CardLabelRanks Ranks);

/// <summary>
/// The rank a card game's bias gives each effective label (V097, docs/THIET-KE-BOT-GAME-BAI.md §7.2): 0 to 4, the higher
/// steered the better; <see cref="Other"/> for every label but TEST, BOT and VIP — a user, the admin, no label.
/// </summary>
public readonly record struct CardLabelRanks(short Test, short Bot, short Vip, short Other)
{
    /// <summary>The highest rank a label may have (<c>ck_card_deal_bias_ranks</c>).</summary>
    public const short Highest = 4;

    /// <summary>"TEST trước": TEST 3 > BOT 2 > a VIP and everybody else 0 — the columns' defaults, the order until V097, and a game's without a row.</summary>
    public static CardLabelRanks TestFirst { get; } = new(3, 2, 0, 0);

    /// <summary>"BOT trước": BOT 3 > TEST 2 > a VIP and everybody else 0.</summary>
    public static CardLabelRanks BotFirst { get; } = new(2, 3, 0, 0);
}

/// <summary>A one-round set hand waiting for its player's next deal at its game (<c>game.card_deal_override</c>, status 1).</summary>
/// <param name="Kind"><c>strongest</c>, <c>weakest</c> or <c>named:&lt;hand&gt;</c>.</param>
public sealed record CardSetHandRow(long Id, short GameId, long PlayerId, string Kind);

/// <summary>The levers as one read found them: every bias above 0, every set hand waiting.</summary>
public sealed record CardDealLeverRows(IReadOnlyList<CardDealBiasRow> Bias, IReadOnlyList<CardSetHandRow> SetHands);

/// <summary>A steered deal as it is written down (<c>game.card_deal_rigging</c>).</summary>
/// <param name="Lever">1 the bias, 2 a set hand, 3 a bot's recovery (V096), 4 a round given away (V098).</param>
/// <param name="SeatsJson">Every seat of the deal, a JSON array of <c>{seat, player, rank, strength}</c>: strengths only, never a card.</param>
public sealed record CardDealSteeredRow(long RoundId, short GameId, short Lever, long? SetHandId, string Goal, int Candidates, bool Reached, string SeatsJson);

/// <summary>
/// What the GAME HOST reads of the admin's levers over the card deals and writes of the deals they steered
/// (docs/THIET-KE-CAN-THIEP-GAME-BAI.md), connected as platform_app. Never on a table's loop: the host reads it every
/// period, and writes behind the deals.
/// </summary>
public interface ICardDealLevers
{
    Task<CardDealLeverRows> ReadAsync(CancellationToken cancellationToken);

    /// <summary>The effective label (<c>coalesce(label, kind)</c>, V034) of each of <paramref name="players"/> that exists.</summary>
    Task<IReadOnlyDictionary<long, short>> LabelsAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    /// <summary>
    /// The nets of the card rounds each of <paramref name="players"/> sat in that were SETTLED at or after
    /// <paramref name="since"/>, in the order they ended — the ledger's own figures (docs/THIET-KE-BOT-GAME-BAI.md §12.2). Only
    /// rounds that dealt a person in: a round of bots alone, staged for a person (§4.7, part E), is no bot's loss to recover
    /// (the owner 2026-10-29). A player with no such round is left out.
    /// </summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> NetsSinceAsync(IReadOnlyCollection<long> players, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>
    /// One transaction: the journal line (once — a line written before for the round is kept), and the set hand it applied
    /// stamped applied with the round, only if it is still pending. Sending it again is harmless.
    /// </summary>
    Task WriteSteeredAsync(CardDealSteeredRow row, CancellationToken cancellationToken);
}

public sealed class CardDealLeverStore(NpgsqlDataSource dataSource) : ICardDealLevers
{
    public async Task<CardDealLeverRows> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var bias = new List<CardDealBiasRow>();
        await using (var command = new NpgsqlCommand(
            "SELECT game_id, percent, rank_test, rank_bot, rank_vip, rank_other FROM game.card_deal_bias WHERE percent > 0", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bias.Add(new CardDealBiasRow(
                    reader.GetInt16(0), reader.GetInt16(1), new CardLabelRanks(reader.GetInt16(2), reader.GetInt16(3), reader.GetInt16(4), reader.GetInt16(5))));
            }
        }

        var setHands = new List<CardSetHandRow>();
        await using (var command = new NpgsqlCommand("SELECT id, game_id, player_id, kind FROM game.card_deal_override WHERE status = 1 ORDER BY id", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                setHands.Add(new CardSetHandRow(reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetString(3)));
            }
        }

        return new CardDealLeverRows(bias, setHands);
    }

    public async Task<IReadOnlyDictionary<long, short>> LabelsAsync(IReadOnlyCollection<long> players, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        var labels = new Dictionary<long, short>(players.Count);
        if (players.Count == 0)
        {
            return labels;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT id, coalesce(label, kind) FROM identity.player WHERE id = ANY ($1)", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = players.ToArray() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            labels[reader.GetInt64(0)] = reader.GetInt16(1);
        }

        return labels;
    }

    /// <summary>
    /// The nets of <c>$1</c>'s settled rounds since <c>$2</c>. The first round that ended since then — the smallest id among them, not
    /// the first to end: a round opened earlier can end later — bounds each player's walk down its own rounds (ix_card_round_seat_player)
    /// to the day's. That bound is read from the rounds that ended since <c>$2</c> alone (ix_card_round_ended), behind OFFSET 0: written as
    /// a plain <c>min(id)</c>, the planner took it as "the first by the primary key whose end is late enough" and, those being the newest
    /// ids, walked every older round first — 113,640 buffers and 233 ms of a 254 ms read on production, every 2 s of a bot's recovery
    /// (docs/THIET-KE-VONG-DOI-DU-LIEU.md §8 #4). A settled seat always has its net (ck_card_round_seat_net), and a NULL one fails the
    /// read. A round counts when a seat of it is not a bot's (identity.player.kind 2): a person was dealt in.
    /// </summary>
    internal const string NetsSinceSql =
        """
        WITH day AS (SELECT min(t.id) AS first
                       FROM (SELECT id FROM game.card_round WHERE status IN (2, 3) AND ended_at >= $2 OFFSET 0) AS t)
        SELECT s.player_id, s.net
          FROM day, game.card_round_seat AS s
          JOIN game.card_round AS r ON r.id = s.round_id
         WHERE s.player_id = ANY ($1) AND s.round_id >= day.first AND r.status = 2 AND r.ended_at >= $2
           AND EXISTS (SELECT 1
                         FROM game.card_round_seat AS o
                         JOIN identity.player AS p ON p.id = o.player_id
                        WHERE o.round_id = r.id AND p.kind <> 2)
         ORDER BY s.player_id, r.ended_at, r.id
        """;

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> NetsSinceAsync(
        IReadOnlyCollection<long> players, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(players);
        var nets = new Dictionary<long, IReadOnlyList<long>>(players.Count);
        if (players.Count == 0)
        {
            return nets;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(NetsSinceSql, connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = players.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = since.ToUniversalTime() });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new Dictionary<long, List<long>>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var player = reader.GetInt64(0);
            if (!rows.TryGetValue(player, out var own))
            {
                rows[player] = own = [];
            }

            own.Add(reader.GetInt64(1));
        }

        foreach (var (player, own) in rows)
        {
            nets[player] = own;
        }

        return nets;
    }

    public async Task WriteSteeredAsync(CardDealSteeredRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO game.card_deal_rigging (round_id, game_id, lever, set_hand_id, goal, candidates, reached, seats)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            ON CONFLICT (round_id) DO NOTHING
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = row.RoundId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = row.GameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = row.Lever });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)row.SetHandId ?? DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = row.Goal });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = row.Candidates });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = row.Reached });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb, Value = row.SeatsJson });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (row.SetHandId is { } setHand)
        {
            await using var applied = new NpgsqlCommand(
                "UPDATE game.card_deal_override SET status = 2, applied_round_id = $1, applied_at = now() WHERE id = $2 AND status = 1",
                connection,
                transaction);
            applied.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = row.RoundId });
            applied.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = setHand });
            await applied.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}
