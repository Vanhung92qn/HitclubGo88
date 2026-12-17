using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The daily golden board in the worker (News &amp; Mail lane, Phase 2c; V481, V485): whether a day has its board, the board of a day —
/// Tài Xỉu's ranking of it and every real player's wins at the other games, read person by person from the ledger
/// (<see cref="GameHistory.ReadRoundsAsync"/>, the one scan the big-win mail uses too) — and its publication, exactly once by its day's
/// marker (game.lobby_golden_board) written in the news's transaction.
/// </summary>
public sealed class LobbyGoldenBoardStore(NpgsqlDataSource dataSource, ITaiXiuRanking taiXiu, GameHistory history)
{
    /// <summary>lobby.news.source for the golden board (V485).</summary>
    public const short GoldenBoardSource = 3;

    /// <summary>Whether <paramref name="day"/>'s board has been published.</summary>
    public async Task<bool> HasAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM game.lobby_golden_board WHERE business_day = $1)");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The board of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>): Tài Xỉu's ranking of it, and each real
    /// player's net at every other game summed over the day — Tài Xỉu's own rounds are in its ranking already, never counted twice, and
    /// its jackpot shares are a line of their own (<see cref="GoldenBoard.TaiXiuJackpot"/>), never a second "Tài Xỉu" for one person.
    /// </summary>
    public async Task<IReadOnlyList<GoldenEntry>> BuildAsync(DateTimeOffset dayStart, DateTimeOffset dayEnd, CancellationToken cancellationToken)
    {
        var entries = new List<GoldenEntry>();
        foreach (var winner in await GoldenBoard.TaiXiuTopAsync(taiXiu, dayStart, dayEnd, GoldenBoard.Lines, cancellationToken).ConfigureAwait(false))
        {
            entries.Add(new GoldenEntry(winner.DisplayName, GoldenBoard.TaiXiu, winner.Net));
        }

        foreach (var (playerId, name) in await PeopleAsync(cancellationToken).ConfigureAwait(false))
        {
            var rounds = await history.ReadRoundsAsync(playerId, dayStart, dayEnd, cancellationToken).ConfigureAwait(false);
            foreach (var game in rounds.Where(round => round.Kind != LedgerReferenceKind.GameRound).GroupBy(BoardGame, StringComparer.Ordinal))
            {
                var net = game.Sum(round => round.Net);
                if (net > 0)
                {
                    entries.Add(new GoldenEntry(name, game.Key, net));
                }
            }
        }

        return GoldenBoard.Rank(entries);
    }

    /// <summary>
    /// Publishes <paramref name="day"/>'s board and records its marker in the same transaction — exactly once. False when the day has its
    /// board already (the marker conflicts: no commit, the news and its notify roll back). The item retracts at <paramref name="retractAt"/>.
    /// </summary>
    public async Task<bool> PublishAsync(DateOnly day, string title, string content, DateTimeOffset retractAt, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var newsId = await LobbyNews.PublishAutoAsync(connection, transaction, title, content, null, "auto-golden", retractAt, GoldenBoardSource, cancellationToken)
            .ConfigureAwait(false);

        await using (var marker = new NpgsqlCommand(
            "INSERT INTO game.lobby_golden_board (business_day, news_id) VALUES ($1, $2) ON CONFLICT (business_day) DO NOTHING", connection, transaction))
        {
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = day });
            marker.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = newsId });
            if (await marker.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false; // the day has its board: no commit, the dispose rolls this news and its notify back.
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    // A round's game on the board: its service, but a Tài Xỉu jackpot share's is its own — the ranking's line is "Tài Xỉu".
    private static string BoardGame(DayRound round) =>
        round.Kind == LedgerReferenceKind.JackpotPop && round.Service == GoldenBoard.TaiXiu ? GoldenBoard.TaiXiuJackpot : round.Service;

    // The real players (kind 1), never a test account: the people whose wins the board may name — in public, as Tài Xỉu's ranking does.
    private async Task<List<(long Id, string Name)>> PeopleAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT p.id, p.display_name FROM identity.player AS p WHERE p.kind = 1 AND NOT p.is_test_account AND p.status <> 3 ORDER BY p.id");
        var people = new List<(long, string)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            people.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        return people;
    }
}
