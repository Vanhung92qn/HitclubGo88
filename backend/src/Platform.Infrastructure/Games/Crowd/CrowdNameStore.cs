using Npgsql;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>A name of the crowd (kind 3, P7c): no wallet, no login — a name, and since when it exists.</summary>
public sealed record CrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt)
{
    /// <summary>The name as the bot layer shares the crowd out (<see cref="CrowdNames"/>).</summary>
    public CrowdIdentity Identity => new(PlayerId, CreatedAt);
}

/// <summary>
/// The crowd's names for what a game shows of them: the players of kind 3, test accounts and every game's pool left out. Reads only
/// <c>identity.player</c> and <c>game.crowd_pool</c>: never money, never a round.
/// </summary>
public sealed class CrowdNameStore(NpgsqlDataSource dataSource)
{
    private const string FromCrowdSql =
        """
          FROM identity.player AS p
         WHERE p.kind = 3
           AND NOT p.is_test_account
           AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
        """;

    private const string NamesSql = "SELECT p.id, p.display_name, p.created_at\n" + FromCrowdSql + "\n ORDER BY p.id";

    private const string CountSql = "SELECT count(*), coalesce(max(p.id), 0)\n" + FromCrowdSql;

    /// <summary>Every name, by id.</summary>
    public async Task<IReadOnlyList<CrowdName>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(NamesSql);
        var names = new List<CrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new CrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }

    /// <summary>
    /// How many names <see cref="ReadAsync"/> would read, and the newest's id: a reader that keeps the names reads them again only when these
    /// move (names are made and retired, not renamed one by one).
    /// </summary>
    public async Task<(long Count, long NewestId)> CountAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(CountSql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (reader.GetInt64(0), reader.GetInt64(1))
            : throw new InvalidOperationException("The crowd's count came back without a row.");
    }
}
