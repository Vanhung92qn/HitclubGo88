using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A seat of a round: who, what it held, and — once the round is settled — what it did there and what it took.</summary>
/// <param name="Kind">1 a player · 2 a bot · 3 the crowd (identity.player.kind).</param>
/// <param name="Label">identity.player.label: 4 marketing · 5 admin · 6 test · 7 vip; null for none.</param>
/// <param name="Net">What the seat took (+) or gave (−) after the rake; null until the round is settled.</param>
/// <param name="BalanceAfter">The main balance right after the settlement; null until then.</param>
/// <param name="Turns">The turns it played; null until the round is settled. <paramref name="MachineTurns"/> of them the server played for it.</param>
/// <param name="ChipsAfter">A table-stack game: the seat's chips right after the settlement; null otherwise.</param>
public sealed record CardRoundSeatLine(
    int Seat,
    long PlayerId,
    string Username,
    string DisplayName,
    short Kind,
    short? Label,
    long Hold,
    long? Net,
    long? Rake,
    long? BalanceAfter,
    int? Turns,
    int? MachineTurns,
    long? ChipsAfter);

/// <summary>A round as the history lists it.</summary>
/// <param name="Status">1 playing · 2 settled · 3 voided · 4 quarantined (game.card_round.status).</param>
/// <param name="VoidReason">Voided: 1 host died · 2 retire limit · 3 table fault · 4 stop · 5 operator · 6 not dealt.</param>
/// <param name="MoneyModel">1 a hold per round · 2 a table stack (chips bought in).</param>
/// <param name="Peopled">A seat of it is not a bot.</param>
public sealed record CardRoundLine(
    long RoundId,
    long TableId,
    short GameId,
    long Stake,
    short Status,
    short Dealt,
    DateTimeOffset HeldAt,
    DateTimeOffset? EndedAt,
    long? Rake,
    short? VoidReason,
    short MoneyModel,
    bool Peopled,
    IReadOnlyList<CardRoundSeatLine> Seats);

/// <summary>What a page of the history asks for. Every filter is optional; the page is the rounds below <paramref name="Before"/>, newest first.</summary>
/// <param name="Player">A player's id, username or display name (ignoring case): rounds with that player in a seat.</param>
/// <param name="PeopleOnly">Only rounds a person (not a bot) was dealt into.</param>
public sealed record CardRoundQuery(short? GameId, long? TableId, short? Status, string? Player, bool PeopleOnly, long? Before, int Limit);

/// <summary>One round in full: its line, its rules and parameters, how it ended, and its record (the deal and every move).</summary>
/// <param name="RecordFormat">How <paramref name="Record"/> is encoded; null when the round is not settled (it has no record).</param>
/// <param name="Parameters">What the game was told at the deal, as JSON text (Tiến Lên: whether it was the table's opening round).</param>
/// <param name="HousePaid">What the house paid into the round (V761: Cào Rùa's bonus); 0 at every other game and on a round not settled.</param>
public sealed record CardRoundDetail(
    CardRoundLine Line,
    long Hold,
    int RakeBasisPoints,
    int RulesVersion,
    string Parameters,
    long? Collected,
    DateTimeOffset? QuarantinedAt,
    string? VoidedBy,
    string? VoidNote,
    short? RecordFormat,
    byte[]? Record,
    long HousePaid);

/// <summary>
/// The card games' round history (docs/THIET-KE-ADMIN-GAME-BAI.md, step 3), connected as backoffice_app and reading only
/// (V210): a page of rounds by any filter, and one round in full with its record.
/// </summary>
public sealed class CardRoundsAdmin(NpgsqlDataSource dataSource)
{
    public const int MostPerPage = 200;

    // A seat that is not a bot: what "a round with people" means on every page of the section.
    private const string Peopled =
        "EXISTS (SELECT 1 FROM game.card_round_seat AS o JOIN identity.player AS op ON op.id = o.player_id WHERE o.round_id = r.id AND op.kind <> 2)";

    /// <summary>The rounds the query names, newest first, each with its seats.</summary>
    public async Task<IReadOnlyList<CardRoundLine>> RoundsAsync(CardRoundQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var limit = Math.Clamp(query.Limit, 1, MostPerPage);
        var player = string.IsNullOrWhiteSpace(query.Player) ? null : query.Player.Trim();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        var rounds = new List<(long Id, long Table, short Game, long Stake, short Status, short Dealt, DateTimeOffset Held, DateTimeOffset? Ended, long? Rake, short? Void, short Model, bool Peopled)>();
        await using (var read = new NpgsqlCommand(
            $"""
            SELECT r.id, r.table_id, r.game_id, r.stake, r.status, r.dealt, r.held_at, r.ended_at, r.rake, r.void_reason, r.money_model, {Peopled}
              FROM game.card_round AS r
             WHERE ($1::smallint IS NULL OR r.game_id = $1)
               AND ($2::bigint IS NULL OR r.table_id = $2)
               AND ($3::smallint IS NULL OR r.status = $3)
               AND ($4::bigint IS NULL OR r.id < $4)
               AND (NOT $5 OR {Peopled})
               AND ($6::text IS NULL OR EXISTS (SELECT 1
                                                  FROM game.card_round_seat AS ps
                                                  JOIN identity.player AS pp ON pp.id = ps.player_id
                                                 WHERE ps.round_id = r.id
                                                   AND (pp.id::text = $6 OR lower(pp.username) = lower($6) OR lower(pp.display_name) = lower($6))))
             ORDER BY r.id DESC
             LIMIT $7
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)query.GameId ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)query.TableId ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (object?)query.Status ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (object?)query.Before ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = query.PeopleOnly });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)player ?? DBNull.Value });
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = limit });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt16(2),
                    reader.GetInt64(3),
                    reader.GetInt16(4),
                    reader.GetInt16(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                    reader.IsDBNull(8) ? null : reader.GetInt64(8),
                    reader.IsDBNull(9) ? null : reader.GetInt16(9),
                    reader.GetInt16(10),
                    reader.GetBoolean(11)));
            }
        }

        var seats = await SeatsAsync(connection, transaction, [.. rounds.Select(r => r.Id)], cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return [.. rounds.Select(r => new CardRoundLine(
            r.Id, r.Table, r.Game, r.Stake, r.Status, r.Dealt, r.Held, r.Ended, r.Rake, r.Void, r.Model, r.Peopled,
            seats.TryGetValue(r.Id, out var list) ? list : []))];
    }

    /// <summary>One round in full, or null when there is no round of that id.</summary>
    public async Task<CardRoundDetail?> RoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);

        CardRoundDetail? detail = null;
        await using (var read = new NpgsqlCommand(
            $"""
            SELECT r.id, r.table_id, r.game_id, r.stake, r.status, r.dealt, r.held_at, r.ended_at, r.rake, r.void_reason, r.money_model, {Peopled},
                   r.hold, r.rake_bp, r.rules_version, r.parameters::text, r.collected, r.quarantined_at, r.voided_by, r.void_note,
                   r.record_format, r.record, r.house_paid
              FROM game.card_round AS r
             WHERE r.id = $1
            """,
            connection,
            transaction))
        {
            read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var line = new CardRoundLine(
                    reader.GetInt64(0),
                    reader.GetInt64(1),
                    reader.GetInt16(2),
                    reader.GetInt64(3),
                    reader.GetInt16(4),
                    reader.GetInt16(5),
                    reader.GetFieldValue<DateTimeOffset>(6),
                    reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                    reader.IsDBNull(8) ? null : reader.GetInt64(8),
                    reader.IsDBNull(9) ? null : reader.GetInt16(9),
                    reader.GetInt16(10),
                    reader.GetBoolean(11),
                    []);
                detail = new CardRoundDetail(
                    line,
                    reader.GetInt64(12),
                    reader.GetInt32(13),
                    reader.GetInt32(14),
                    reader.GetString(15),
                    reader.IsDBNull(16) ? null : reader.GetInt64(16),
                    reader.IsDBNull(17) ? null : reader.GetFieldValue<DateTimeOffset>(17),
                    reader.IsDBNull(18) ? null : reader.GetString(18),
                    reader.IsDBNull(19) ? null : reader.GetString(19),
                    reader.IsDBNull(20) ? null : reader.GetInt16(20),
                    reader.IsDBNull(21) ? null : reader.GetFieldValue<byte[]>(21),
                    reader.GetInt64(22));
            }
        }

        if (detail is null)
        {
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        var seats = await SeatsAsync(connection, transaction, [roundId], cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return detail with { Line = detail.Line with { Seats = seats.TryGetValue(roundId, out var list) ? list : [] } };
    }

    private static async Task<Dictionary<long, List<CardRoundSeatLine>>> SeatsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long[] roundIds, CancellationToken cancellationToken)
    {
        var seats = new Dictionary<long, List<CardRoundSeatLine>>();
        if (roundIds.Length == 0)
        {
            return seats;
        }

        await using var read = new NpgsqlCommand(
            """
            SELECT rs.round_id, rs.seat, p.id, p.username, p.display_name, p.kind, p.label,
                   rs.hold, rs.net, rs.rake, rs.balance_after, rs.turns, rs.machine_turns, rs.chips_after
              FROM game.card_round_seat AS rs
              JOIN identity.player AS p ON p.id = rs.player_id
             WHERE rs.round_id = ANY($1)
             ORDER BY rs.round_id, rs.seat
            """,
            connection,
            transaction);
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = roundIds });
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var roundId = reader.GetInt64(0);
            if (!seats.TryGetValue(roundId, out var list))
            {
                seats[roundId] = list = [];
            }

            list.Add(new CardRoundSeatLine(
                reader.GetInt16(1),
                reader.GetInt64(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt16(5),
                reader.IsDBNull(6) ? null : reader.GetInt16(6),
                reader.GetInt64(7),
                reader.IsDBNull(8) ? null : reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetInt64(9),
                reader.IsDBNull(10) ? null : reader.GetInt64(10),
                reader.IsDBNull(11) ? null : reader.GetInt32(11),
                reader.IsDBNull(12) ? null : reader.GetInt32(12),
                reader.IsDBNull(13) ? null : reader.GetInt64(13)));
        }

        return seats;
    }
}
