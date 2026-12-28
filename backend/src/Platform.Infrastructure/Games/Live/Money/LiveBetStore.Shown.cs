using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>
/// One bet of a round as anyone at the table may see it (Tài Xỉu Live 1965, TaiXiuLiveStreamSessionAnalyticsView.ts:151-228): one request's
/// line on one gate. <see cref="PlayerId"/> is for the lane (its own bets marked, guests mixed in); on the wire a lane shows the display name
/// alone.
/// </summary>
public sealed record LiveRoundBet(long BetId, long PlayerId, string DisplayName, short Gate, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// A round's bets (<see cref="LiveBetStore.ReadRoundBetsAsync"/>): the round, where it stands, its bets in the order they were taken, and
/// whether more were taken than were read.
/// </summary>
public sealed record LiveRoundBets(long RoundId, LiveBetRoundStatus Status, IReadOnlyList<LiveRoundBet> Bets, bool More);

public sealed partial class LiveBetStore
{
    /// <summary>The most bets a read of one round returns.</summary>
    public const int MostRoundBets = 1_000;

    /// <summary>The most winners a ranking reads.</summary>
    public const int MostWinners = LiveWinnersReader.MostWinners;

    /// <summary>
    /// The bets of OUR round on the Dealer's round <paramref name="sessionId"/> of <paramref name="gameId"/>, in the order they were taken, at
    /// most <paramref name="limit"/> (1 … <see cref="MostRoundBets"/>) — <see cref="LiveRoundBets.More"/> says whether there are others. Null
    /// when we have no round on it, or while it still takes bets: who bet what is shown once betting is over, never during it (the client asks
    /// for a past session's analytics and draws it only with its result, TaiXiuLiveStreamSessionAnalyticsView.ts:151-152). Every player's bets,
    /// test accounts too — this is what the round holds, not a ranking. Read on <c>uq_live_bet_round_session</c> and <c>ix_live_bet_round</c>.
    /// </summary>
    public async Task<LiveRoundBets?> ReadRoundBetsAsync(short gameId, long sessionId, int limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MostRoundBets);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.status, b.id, b.player_id, b.display_name, b.gate, b.amount, b.placed_at
              FROM game.live_bet_round AS r
              LEFT JOIN LATERAL (SELECT x.id, x.player_id, pl.display_name, x.gate, x.amount, x.placed_at
                                   FROM game.live_bet AS x
                                   JOIN identity.player AS pl ON pl.id = x.player_id
                                  WHERE x.round_id = r.id
                                  ORDER BY x.id
                                  LIMIT $3) AS b ON true
             WHERE r.game_id = $1 AND r.session_id = $2 AND r.status <> {(short)LiveBetRoundStatus.Open}
             ORDER BY b.id
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(gameId));
        command.Parameters.Add(Bigint(sessionId));
        // One more than asked: whether there are others.
        command.Parameters.Add(Integer(limit + 1));

        long? roundId = null;
        var status = LiveBetRoundStatus.Open;
        var bets = new List<LiveRoundBet>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            roundId = reader.GetInt64(0);
            status = (LiveBetRoundStatus)reader.GetInt16(1);
            if (!reader.IsDBNull(2))
            {
                bets.Add(new LiveRoundBet(
                    reader.GetInt64(2),
                    reader.GetInt64(3),
                    reader.GetString(4),
                    reader.GetInt16(5),
                    reader.GetInt64(6),
                    reader.GetFieldValue<DateTimeOffset>(7)));
            }
        }

        if (roundId is null)
        {
            return null;
        }

        var more = bets.Count > limit;
        return new LiveRoundBets(roundId.Value, status, more ? bets[..limit] : bets, more);
    }

    /// <summary>The players who won most at the game over the caller's business day, most first (<see cref="LiveWinnersReader.ReadAsync"/>).</summary>
    public Task<IReadOnlyList<LiveWinner>> ReadTopWinnersAsync(
        short gameId, DateTimeOffset from, DateTimeOffset until, int count, CancellationToken cancellationToken) =>
        new LiveWinnersReader(dataSource).ReadAsync(gameId, from, until, count, cancellationToken);
}
