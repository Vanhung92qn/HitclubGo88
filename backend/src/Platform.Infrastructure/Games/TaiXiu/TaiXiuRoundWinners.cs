using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>What one name won in one settled round: its net, the coins it got back less those it staked (a loss is below 0).</summary>
public sealed record TaiXiuRoundWinner(string DisplayName, long Net);

/// <summary>Who won what in a settled round of Tài Xỉu, by the name each is shown under: what the lobby's ticker tells (TaiXiuBigWins).</summary>
public interface ITaiXiuRoundWinners
{
    /// <summary>
    /// Every name of round <paramref name="roundId"/> and its net, in no order; empty while the round is not settled — or not of this
    /// game.
    /// </summary>
    Task<IReadOnlyList<TaiXiuRoundWinner>> ReadAsync(long roundId, CancellationToken cancellationToken);
}

/// <summary>
/// A settled round's names and what each won, read the way the round's other readers count them:
/// <list type="bullet">
/// <item>A person or a bot (game.round_player): <c>refund + payout − stake</c>, the books' own sum — what the day's ranking adds up
///   (TaiXiuRankingStore). Test accounts, the crowd's pools (kind 3) and players with status 3 are left out, as the ranking leaves them.</item>
/// <item>The crowd (game.crowd_chunk, P7c/P7d): every share of every chunk whose bet landed, under its own name, as the round's session
///   detail (1007) shows it — the bet's refund spread over its shares from the last (<see cref="CrowdDisplay.RefundShares"/>), and what the
///   share won or lost by <see cref="CrowdDisplay.ShareNet"/>, the function the ranking follows. Big names and ordinary names alike (the
///   lead of the portals, 17/12: "kể cả đám đông"). A chunk whose shares are not its bet is shown nowhere (CrowdDisplay.Expand refuses it),
///   so it is left out here.</item>
/// </list>
/// Names are summed per name: a name in several chunks, or a person with several bets, is one line. Names are joined now, never copied (T13).
/// Tài Xỉu MD5 (2100) reads the same: its settlement writes each position's refund 0 and its whole return as the payout, and it has neither
/// bots betting nor crowd chunks (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.11).
/// </summary>
/// <param name="gameId">The game whose round is read: a round of another game reads as no round.</param>
public sealed class TaiXiuRoundWinners(NpgsqlDataSource dataSource, short gameId) : ITaiXiuRoundWinners
{
    public async Task<IReadOnlyList<TaiXiuRoundWinner>> ReadAsync(long roundId, CancellationToken cancellationToken)
    {
        // One statement, so one snapshot: the round's dice and rake, its people's nets, and its chunks with their bets. Settled only
        // (status 3): the money has moved. `r` is one row joined to every line, and alone when the round has none.
        await using var command = dataSource.CreateCommand(
            """
            WITH r AS (
                SELECT id, die1, die2, die3, rake_bp FROM game.round WHERE id = $1 AND game_id = $2 AND status = 3)
            SELECT r.die1, r.die2, r.die3, r.rake_bp, w.name, w.net, w.side, w.amount, w.refund, w.names, w.amounts
              FROM r
              LEFT JOIN (SELECT pl.display_name AS name, (p.refund + p.payout - p.stake)::bigint AS net,
                                NULL::smallint AS side, NULL::bigint AS amount, NULL::bigint AS refund,
                                NULL::text[] AS names, NULL::bigint[] AS amounts
                           FROM game.round_player AS p
                           JOIN identity.player AS pl ON pl.id = p.player_id
                          WHERE p.round_id = $1 AND NOT (pl.is_test_account OR pl.kind = 3 OR pl.status = 3)
                         UNION ALL
                         SELECT NULL, NULL, b.side, b.amount, b.refund,
                                ARRAY(SELECT n.display_name
                                        FROM unnest(c.identity_ids) WITH ORDINALITY AS u (id, k)
                                        JOIN identity.player AS n ON n.id = u.id
                                       ORDER BY u.k),
                                c.amounts
                           FROM game.crowd_chunk AS c
                           JOIN game.bet AS b ON b.request_id = c.request_id AND b.round_id = c.round_id
                          WHERE c.round_id = $1) AS w ON true
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        var nets = new Dictionary<string, long>(StringComparer.Ordinal);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!reader.IsDBNull(4))
            {
                Add(nets, reader.GetString(4), reader.GetInt64(5));
                continue;
            }

            if (reader.IsDBNull(6))
            {
                // The round alone: nobody played it.
                continue;
            }

            var winner = new Dice(reader.GetInt16(0), reader.GetInt16(1), reader.GetInt16(2)).Winner;
            var rake = reader.GetInt32(3);
            var won = (Side)reader.GetInt16(6) == winner;
            var amount = reader.GetInt64(7);
            var refund = reader.IsDBNull(8)
                ? throw new InvalidOperationException($"Round {roundId} is settled and holds a crowd bet without its refund.")
                : reader.GetInt64(8);
            var names = reader.GetFieldValue<string[]>(9);
            var amounts = reader.GetFieldValue<long[]>(10);
            if (names.Length != amounts.Length || amounts.Length == 0 || amounts.Sum() != amount)
            {
                continue;
            }

            var refunds = CrowdDisplay.RefundShares(amounts, refund);
            for (var i = 0; i < amounts.Length; i++)
            {
                Add(nets, names[i], CrowdDisplay.ShareNet(amounts[i], refunds[i], won, rake));
            }
        }

        return [.. nets.Select(net => new TaiXiuRoundWinner(net.Key, net.Value))];
    }

    private static void Add(Dictionary<string, long> nets, string name, long net) =>
        nets[name] = checked((nets.TryGetValue(name, out var known) ? known : 0) + net);
}
