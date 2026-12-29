using System.Data;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Tables;

namespace Platform.Infrastructure.Backoffice;

/// <summary>A card game's bias dial and the rank it gives each label: 0 and <see cref="CardLabelRanks.TestFirst"/> when it has no row.</summary>
public sealed record CardBiasAdminRow(short GameId, short Percent, string? UpdatedBy, DateTimeOffset? UpdatedAt, CardLabelRanks Ranks);

public enum CardRanksSetResult
{
    Ok,
    NotACardGame,

    /// <summary>A rank outside 0–4: the database's CHECK refused it, and nothing changed.</summary>
    OutOfBounds,
}

/// <summary>A one-round set hand, pending or done. Status: 1 pending · 2 applied · 3 cancelled.</summary>
public sealed record CardSetHandAdminRow(
    long Id, short GameId, long PlayerId, string Username, string Kind, short Status, string CreatedBy, DateTimeOffset CreatedAt, string? Note,
    long? AppliedRoundId, DateTimeOffset? AppliedAt);

/// <summary>One seat of a steered round: its rank as its game's bias gave it (by default 3 TEST, 2 BOT, 0 others), its strength, and its net once settled.</summary>
public sealed record CardSteeredSeat(int Seat, long PlayerId, string? Username, int Rank, long Strength, long? Net);

/// <summary>A steered round as the journal has it. Lever: 1 the bias · 2 a set hand · 3 a bot's recovery (V096). RoundStatus: 1 playing · 2 settled · 3 voided · 4 quarantined; null once compacted.</summary>
public sealed record CardSteeredRound(
    long RoundId, short GameId, short Lever, long? SetHandId, string Goal, int Candidates, bool Reached, DateTimeOffset At, short? RoundStatus,
    IReadOnlyList<CardSteeredSeat> Seats);

public enum CardSetHandResult
{
    Ok,
    Disabled,
    NoSuchPlayer,
    NotACardGame,
    UnknownHand,
}

/// <summary>
/// The admin panel's card-game intervention (P8, LAB; docs/THIET-KE-CAN-THIEP-GAME-BAI.md), connected as backoffice_app:
/// a per-game bias dial (0–100: the share of deals steered by the seats' labels) with the rank it gives each label (V097:
/// TEST > BOT > the rest by default, BOT first, or any ranks), and the one-round set hand for a player (strongest /
/// weakest / a named hand of the game). The game host reads both every two
/// seconds and applies them only while public sign-up is closed (the lab gate): a set hand is refused while it is open, a
/// bias may be set any time and does nothing until then — as auto-thua. Every change writes an audit.event row in its own
/// transaction; the journal of steered rounds is read-only here.
/// </summary>
public sealed class CardDealAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// The named hands each card game knows, every version by its own id — the game host's own lists
    /// (<c>ISteerableDeal.NamedHands</c>; a test holds the two equal). A game without a line here is refused a set hand
    /// (<see cref="CardSetHandResult.NotACardGame"/>). Tiến Lên and Sâm "instant_win" (the seat wins at the deal), Mậu Binh "natural",
    /// Liêng "triple" (Sáp) and "straight" (Liêng), Poker "four_of_a_kind" and "straight_flush", Xì Tố "straight_flush" and
    /// "four_of_a_kind", Phỏm none, Catte (603) its three instant wins "four_of_a_kind", "same_suit" and "all_below_six", Cào
    /// Rùa (604) "three_faces" (Ba Tây) and "jqk_hearts" (J♥ Q♥ K♥, the house's bonus).
    /// </summary>
    public static IReadOnlyDictionary<short, IReadOnlyList<string>> NamedHands { get; } = new Dictionary<short, IReadOnlyList<string>>
    {
        [1] = ["instant_win"],
        [2] = ["instant_win"],
        [4] = ["natural"],
        [5] = ["triple", "straight"],
        [6] = ["four_of_a_kind", "straight_flush"],
        [7] = ["straight_flush", "four_of_a_kind"],
        [8] = [],
        [603] = ["four_of_a_kind", "same_suit", "all_below_six"],
        [604] = ["three_faces", "jqk_hearts"],

        // Hitclub's and Go88's versions: 2001 Tiến Lên Đếm Lá, 3001 Miền Nam, 2002 Sâm, 2004 Mậu Binh, 2005 Liêng, 2007 Xì Tố, 2008 Phỏm.
        [2001] = ["instant_win"],
        [2002] = ["instant_win"],
        [2004] = ["natural"],
        [2005] = ["triple", "straight"],
        [2007] = ["straight_flush", "four_of_a_kind"],
        [2008] = [],
        [3001] = ["instant_win"],
    };

    /// <summary>Whether the game host applies the levers now: public sign-up is closed.</summary>
    public bool LabClosed => IdentityOptions.RegistrationClosed(configuration);

    /// <summary>Every card game's bias and ranks: 0 and <see cref="CardLabelRanks.TestFirst"/> for a game without a row.</summary>
    public async Task<IReadOnlyList<CardBiasAdminRow>> BiasAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT g.game_id, coalesce(b.percent, 0::smallint), b.updated_by, b.updated_at, b.rank_test, b.rank_bot, b.rank_vip, b.rank_other
              FROM game.card_game AS g LEFT JOIN game.card_deal_bias AS b ON b.game_id = g.game_id
             ORDER BY g.game_id
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBiasAdminRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var hasRow = !await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false);
            rows.Add(new CardBiasAdminRow(
                reader.GetInt16(0), reader.GetInt16(1),
                hasRow ? reader.GetString(2) : null,
                hasRow ? reader.GetFieldValue<DateTimeOffset>(3) : null,
                hasRow ? new CardLabelRanks(reader.GetInt16(4), reader.GetInt16(5), reader.GetInt16(6), reader.GetInt16(7)) : CardLabelRanks.TestFirst));
        }

        return rows;
    }

    /// <summary>
    /// Sets the rank a card game's bias gives each label (upsert: a new row's bias is 0) and audits it. A rank outside 0–4 is
    /// refused by the database and nothing changes.
    /// </summary>
    public async Task<CardRanksSetResult> SetRanksAsync(short gameId, CardLabelRanks ranks, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!await IsCardGameAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false))
        {
            return CardRanksSetResult.NotACardGame;
        }

        await using (var upsert = new NpgsqlCommand(
            """
            INSERT INTO game.card_deal_bias (game_id, percent, updated_by, rank_test, rank_bot, rank_vip, rank_other) VALUES ($1, 0, $2, $3, $4, $5, $6)
            ON CONFLICT (game_id) DO UPDATE
               SET rank_test = EXCLUDED.rank_test, rank_bot = EXCLUDED.rank_bot, rank_vip = EXCLUDED.rank_vip, rank_other = EXCLUDED.rank_other,
                   updated_by = EXCLUDED.updated_by, updated_at = now()
            """,
            connection,
            transaction))
        {
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            foreach (var rank in new[] { ranks.Test, ranks.Bot, ranks.Vip, ranks.Other })
            {
                upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = rank });
            }

            try
            {
                await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
            {
                return CardRanksSetResult.OutOfBounds;
            }
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.ranks.set", $"game:{gameId}",
            $"{{\"test\":{ranks.Test},\"bot\":{ranks.Bot},\"vip\":{ranks.Vip},\"other\":{ranks.Other}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return CardRanksSetResult.Ok;
    }

    /// <summary>Sets a card game's bias (clamped 0–100, upsert) and audits it. False for a game that is not a card game.</summary>
    public async Task<bool> SetBiasAsync(short gameId, int percent, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        percent = Math.Clamp(percent, 0, 100);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        if (!await IsCardGameAsync(connection, transaction, gameId, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await using (var upsert = new NpgsqlCommand(
            """
            INSERT INTO game.card_deal_bias (game_id, percent, updated_by) VALUES ($1, $2, $3)
            ON CONFLICT (game_id) DO UPDATE SET percent = EXCLUDED.percent, updated_by = EXCLUDED.updated_by, updated_at = now()
            """,
            connection,
            transaction))
        {
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)percent });
            upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.bias.set", $"game:{gameId}", $"{{\"percent\":{percent}}}", ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>The latest set hands, newest first: pending, applied and cancelled.</summary>
    public async Task<IReadOnlyList<CardSetHandAdminRow>> SetHandsAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(
            """
            SELECT o.id, o.game_id, o.player_id, p.username, o.kind, o.status, o.created_by, o.created_at, o.note, o.applied_round_id, o.applied_at
              FROM game.card_deal_override AS o JOIN identity.player AS p ON p.id = o.player_id
             ORDER BY o.id DESC
             LIMIT $1
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, 200) });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardSetHandAdminRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(new CardSetHandAdminRow(
                reader.GetInt64(0), reader.GetInt16(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4), reader.GetInt16(5),
                reader.GetString(6), reader.GetFieldValue<DateTimeOffset>(7),
                await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(8),
                await reader.IsDBNullAsync(9, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(9),
                await reader.IsDBNullAsync(10, cancellationToken).ConfigureAwait(false) ? null : reader.GetFieldValue<DateTimeOffset>(10)));
        }

        return rows;
    }

    /// <summary>
    /// Sets the one-round set hand of a player at a card game — replacing one that waits — for the player's next deal
    /// there. <paramref name="kind"/>: <c>strongest</c>, <c>weakest</c> or <c>named:&lt;hand&gt;</c> of the game's list.
    /// Refused (and audited) while public sign-up is open.
    /// </summary>
    public async Task<CardSetHandResult> SetHandAsync(
        short gameId, string username, string kind, string? note, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(kind);
        if (!NamedHands.TryGetValue(gameId, out var named))
        {
            return CardSetHandResult.NotACardGame;
        }

        if (kind is not ("strongest" or "weakest") && !(kind.StartsWith("named:", StringComparison.Ordinal) && named.Contains(kind["named:".Length..])))
        {
            return CardSetHandResult.UnknownHand;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        var detail = JsonSerializer.Serialize(new Dictionary<string, string> { ["username"] = username, ["kind"] = kind });
        if (!LabClosed)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "card.sethand.set.refused", $"game:{gameId}", detail, ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return CardSetHandResult.Disabled;
        }

        long playerId;
        await using (var find = new NpgsqlCommand("SELECT id FROM identity.player WHERE username = $1", connection, transaction))
        {
            find.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = username });
            if (await find.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long found)
            {
                return CardSetHandResult.NoSuchPlayer;
            }

            playerId = found;
        }

        await using (var cancel = new NpgsqlCommand(
            "UPDATE game.card_deal_override SET status = 3 WHERE game_id = $1 AND player_id = $2 AND status = 1", connection, transaction))
        {
            cancel.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            cancel.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var insert = new NpgsqlCommand(
            "INSERT INTO game.card_deal_override (game_id, player_id, kind, created_by, note) VALUES ($1, $2, $3, $4, $5)", connection, transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = kind });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = $"admin:{actorUsername}" });
            insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, "card.sethand.set", $"game:{gameId}:player:{playerId}", detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return CardSetHandResult.Ok;
    }

    /// <summary>Cancels a set hand that still waits, and audits it. False when it no longer waits.</summary>
    public async Task<bool> CancelSetHandAsync(long id, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int cancelled;
        await using (var cancel = new NpgsqlCommand("UPDATE game.card_deal_override SET status = 3 WHERE id = $1 AND status = 1", connection, transaction))
        {
            cancel.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = id });
            cancelled = await cancel.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (cancelled > 0)
        {
            await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "card.sethand.cancel", $"set_hand:{id}", null, ip, cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return cancelled > 0;
    }

    /// <summary>The latest steered rounds, newest first, each seat with its player's name and — once settled — its net.</summary>
    public async Task<IReadOnlyList<CardSteeredRound>> SteeredAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rounds = new List<(long Id, short Game, short Lever, long? SetHand, string Goal, int Candidates, bool Reached, DateTimeOffset At, short? Status, string Seats)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT r.round_id, r.game_id, r.lever, r.set_hand_id, r.goal, r.candidates, r.reached, r.created_at, c.status, r.seats::text
              FROM game.card_deal_rigging AS r LEFT JOIN game.card_round AS c ON c.id = r.round_id
             ORDER BY r.created_at DESC
             LIMIT $1
            """,
            connection))
        {
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, 200) });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rounds.Add((
                    reader.GetInt64(0), reader.GetInt16(1), reader.GetInt16(2),
                    await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt64(3),
                    reader.GetString(4), reader.GetInt32(5), reader.GetBoolean(6), reader.GetFieldValue<DateTimeOffset>(7),
                    await reader.IsDBNullAsync(8, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt16(8),
                    reader.GetString(9)));
            }
        }

        var seats = rounds.ToDictionary(round => round.Id, round => ParseSeats(round.Seats));
        var players = seats.Values.SelectMany(list => list).Select(seat => seat.PlayerId).Distinct().ToArray();
        var names = new Dictionary<long, string>();
        var nets = new Dictionary<(long Round, int Seat), long>();
        if (rounds.Count > 0)
        {
            await using (var command = new NpgsqlCommand("SELECT id, username FROM identity.player WHERE id = ANY ($1)", connection))
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = players });
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    names[reader.GetInt64(0)] = reader.GetString(1);
                }
            }

            await using (var command = new NpgsqlCommand("SELECT round_id, seat, net FROM game.card_round_seat WHERE round_id = ANY ($1) AND net IS NOT NULL", connection))
            {
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = rounds.Select(round => round.Id).ToArray() });
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    nets[(reader.GetInt64(0), reader.GetInt16(1))] = reader.GetInt64(2);
                }
            }
        }

        return
        [
            .. rounds.Select(round => new CardSteeredRound(
                round.Id, round.Game, round.Lever, round.SetHand, round.Goal, round.Candidates, round.Reached, round.At, round.Status,
                [.. seats[round.Id].Select(seat => seat with
                {
                    Username = names.GetValueOrDefault(seat.PlayerId),
                    Net = nets.TryGetValue((round.Id, seat.Seat), out var net) ? net : null,
                })])),
        ];
    }

    private static List<CardSteeredSeat> ParseSeats(string json)
    {
        using var document = JsonDocument.Parse(json);
        return
        [
            .. document.RootElement.EnumerateArray().Select(seat => new CardSteeredSeat(
                seat.GetProperty("seat").GetInt32(), seat.GetProperty("player").GetInt64(), null,
                seat.GetProperty("rank").GetInt32(), seat.GetProperty("strength").GetInt64(), null)),
        ];
    }

    private static async Task<bool> IsCardGameAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, short gameId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM game.card_game WHERE game_id = $1)", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
