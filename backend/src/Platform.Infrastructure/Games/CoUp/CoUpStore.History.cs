using Games.CoUp;

namespace Platform.Infrastructure.Games.CoUp;

/// <summary>A round in a player's history list: its result for that player and what it moved for it.</summary>
public sealed record CoUpHistoryLine(long RoundId, long Gn, DateTimeOffset EndedAt, long Stake, short Minutes, Side Side, Side? Winner, long Net);

/// <summary>A settled round as a player's history detail shows it (the public round — no arrangement), with the opponent's name.</summary>
public sealed record CoUpPlayed(CoUpRoundRow Round, short Minutes, long PlayerId, long OpponentId, string OpponentName, string PlayerName);

public sealed partial class CoUpStore
{
    /// <summary>
    /// The player's settled rounds, newest first, a page of <paramref name="size"/> (the history popup's five, PH:198-207), and how many
    /// there are. A voided round moved nothing and is not listed.
    /// </summary>
    public Task<(IReadOnlyList<CoUpHistoryLine> Lines, int Total)> ReadHistoryAsync(long playerId, int page, int size, CancellationToken cancellationToken) =>
        PlainAsync<(IReadOnlyList<CoUpHistoryLine>, int)>(
            async (sql, token) =>
            {
                await using (var count = sql("SELECT count(*)::int FROM game.coup_round WHERE game_id = $1 AND status = 3 AND (red_player = $2 OR black_player = $2)"))
                {
                    count.Parameters.Add(Smallint(GameId));
                    count.Parameters.Add(Bigint(playerId));
                    var total = (int)(await count.ExecuteScalarAsync(token).ConfigureAwait(false))!;
                    await using var read = sql(
                        """
                        SELECT id, gn, ended_at, stake, bank_ms, red_player, winner, gainer, amount, rake
                          FROM game.coup_round
                         WHERE game_id = $1 AND status = 3 AND (red_player = $2 OR black_player = $2)
                         ORDER BY id DESC
                         LIMIT $3 OFFSET $4
                        """);
                    read.Parameters.Add(Smallint(GameId));
                    read.Parameters.Add(Bigint(playerId));
                    read.Parameters.Add(Integer(size));
                    read.Parameters.Add(Integer(Math.Max(0, page - 1) * size));
                    var lines = new List<CoUpHistoryLine>();
                    await using var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        var side = reader.GetInt64(5) == playerId ? Side.Red : Side.Black;
                        Side? gainer = reader.IsDBNull(7) ? null : (Side)reader.GetInt16(7);
                        var amount = reader.GetInt64(8);
                        var net = gainer is null ? 0 : gainer == side ? amount - reader.GetInt64(9) : -amount;
                        lines.Add(new CoUpHistoryLine(
                            reader.GetInt64(0),
                            reader.GetInt64(1),
                            reader.GetFieldValue<DateTimeOffset>(2),
                            reader.GetInt64(3),
                            reader.GetInt64(4) == ClockRules.TenMinutes.BankMs ? (short)10 : (short)5,
                            side,
                            reader.IsDBNull(6) ? null : (Side)reader.GetInt16(6),
                            net));
                    }

                    return (lines, total);
                }
            },
            cancellationToken);

    /// <summary>A settled round the player played, for its history detail and replay; null when it is not one.</summary>
    public Task<CoUpPlayed?> ReadPlayedAsync(long playerId, long roundId, CancellationToken cancellationToken) =>
        PlainAsync<CoUpPlayed?>(
            async (sql, token) =>
            {
                await using (var find = sql("SELECT 1 FROM game.coup_round WHERE id = $1 AND game_id = $2 AND status = 3 AND (red_player = $3 OR black_player = $3)"))
                {
                    find.Parameters.Add(Bigint(roundId));
                    find.Parameters.Add(Smallint(GameId));
                    find.Parameters.Add(Bigint(playerId));
                    if (await find.ExecuteScalarAsync(token).ConfigureAwait(false) is null)
                    {
                        return null;
                    }
                }

                // The public round: its moves name what turned over and what was taken — the arrangement is not read.
                await using var read = sql($"SELECT {RoundColumns} FROM game.coup_round AS r WHERE r.id = $1");
                read.Parameters.Add(Bigint(roundId));
                CoUpRoundRow head;
                await using (var reader = await read.ExecuteReaderAsync(token).ConfigureAwait(false))
                {
                    await reader.ReadAsync(token).ConfigureAwait(false);
                    head = ReadRoundHead(reader);
                }

                var round = head with { Moves = await ReadMovesAsync(sql, roundId, token).ConfigureAwait(false) };
                var opponent = round.RedPlayer == playerId ? round.BlackPlayer : round.RedPlayer;
                var players = await ReadPlayersAsync(sql, [playerId, opponent], null, token).ConfigureAwait(false);
                return new CoUpPlayed(
                    round,
                    round.Clock.BankMs == ClockRules.TenMinutes.BankMs ? (short)10 : (short)5,
                    playerId,
                    opponent,
                    players.TryGetValue(opponent, out var other) ? other.Name : string.Empty,
                    players.TryGetValue(playerId, out var me) ? me.Name : string.Empty);
            },
            cancellationToken);
}
