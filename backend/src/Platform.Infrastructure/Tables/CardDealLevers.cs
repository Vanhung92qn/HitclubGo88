using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Tables;

/// <summary>A card game's standing bias (<c>game.card_deal_bias</c>, V093): the share of its deals steered by the seats' labels.</summary>
public sealed record CardDealBiasRow(short GameId, short Percent);

/// <summary>A one-round set hand waiting for its player's next deal at its game (<c>game.card_deal_override</c>, status 1).</summary>
/// <param name="Kind"><c>strongest</c>, <c>weakest</c> or <c>named:&lt;hand&gt;</c>.</param>
public sealed record CardSetHandRow(long Id, short GameId, long PlayerId, string Kind);

/// <summary>The levers as one read found them: every bias above 0, every set hand waiting.</summary>
public sealed record CardDealLeverRows(IReadOnlyList<CardDealBiasRow> Bias, IReadOnlyList<CardSetHandRow> SetHands);

/// <summary>A steered deal as it is written down (<c>game.card_deal_rigging</c>).</summary>
/// <param name="Lever">1 the bias, 2 a set hand.</param>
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
        await using (var command = new NpgsqlCommand("SELECT game_id, percent FROM game.card_deal_bias WHERE percent > 0", connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bias.Add(new CardDealBiasRow(reader.GetInt16(0), reader.GetInt16(1)));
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
