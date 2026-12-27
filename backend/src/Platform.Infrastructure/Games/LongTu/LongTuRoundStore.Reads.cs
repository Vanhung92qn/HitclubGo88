using Games.LongTu;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.LongTu;

/// <summary>
/// The reads the narrator and the road live on, apart from the transitions: what the newest round is at this instant on the database's
/// clock, and the settled rounds behind it. Both hand rounds over through <see cref="RoundColumns"/> — a card not yet turned over is in
/// no read (contract §7).
/// </summary>
public sealed partial class LongTuRoundStore
{
    /// <summary>
    /// The game's newest round and the database's clock IN ONE statement: the narrator sets its next step by the difference, so the two
    /// must come from one reading of the clock — two statements would put a round's time beside another instant.
    /// </summary>
    public async Task<LongTuRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {RoundColumns}, clock_timestamp()
              FROM (SELECT newest.* FROM game.longtu_round AS newest
                     WHERE newest.game_id = $1
                     ORDER BY newest.counter DESC LIMIT 1) AS r
            UNION ALL
            SELECT {NoRound}, clock_timestamp()
             WHERE NOT EXISTS (SELECT 1 FROM game.longtu_round AS any_round WHERE any_round.game_id = $1)
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Reading Long Tu's newest round and the clock returned no row.");
        }

        return new LongTuRoundSeen(
            reader.IsDBNull(0) ? null : ReadRound(reader), reader.GetFieldValue<DateTimeOffset>(RoundColumnCount));
    }

    /// <summary>
    /// The newest settled rounds, newest first, as the road shows them (<c>15000 htr</c>): each side's four cards as SCORES. A settled
    /// round has them all, so this reads the cards the result turned over — never a round still running.
    /// </summary>
    public async Task<IReadOnlyList<LongTuPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT r.id, r.counter, r.result, r.shown_blue, r.shown_red
              FROM game.longtu_round AS r
             WHERE r.game_id = $1 AND r.status = {(short)LongTuRoundStatus.Settled}
             ORDER BY r.counter DESC
             LIMIT $2
            """,
            QuickStatement);
        command.Parameters.Add(Smallint(GameId));
        command.Parameters.Add(Integer(count));
        var rounds = new List<LongTuPaidRound>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rounds.Add(new LongTuPaidRound(
                reader.GetInt64(0),
                reader.GetInt64(1),
                (RoundOutcome)reader.GetInt16(2),
                Scores(reader, 3),
                Scores(reader, 4)));
        }

        return rounds;
    }

    /// <summary>A side's cards as the road reads them: their scores, in the order they were turned over.</summary>
    private static int[] Scores(NpgsqlDataReader reader, int ordinal) => [.. Cards(reader, ordinal).Select(Deck.ScoreOf)];

    /// <summary>
    /// The columns of <see cref="RoundColumns"/> as a row of nulls, so one statement answers whether the game has a round at all and what
    /// the clock says: the types are named, since a UNION takes them from the first branch and <c>NULL</c> alone has none.
    /// </summary>
    private const string NoRound =
        "NULL::bigint, NULL::bigint, NULL::smallint, NULL::timestamptz, NULL::timestamptz, NULL::timestamptz, NULL::timestamptz,"
        + " NULL::timestamptz, NULL::timestamptz, NULL::timestamptz, NULL::text, NULL::smallint[], NULL::smallint[],"
        + " NULL::smallint[], NULL::smallint[], NULL::smallint, NULL::smallint, NULL::text, NULL::smallint[], NULL::smallint[]";
}
