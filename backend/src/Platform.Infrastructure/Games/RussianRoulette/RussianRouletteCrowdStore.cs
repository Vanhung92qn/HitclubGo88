using Npgsql;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>A crowd name Russian Roulette's table may show, with when it was made: the bot layer shares the crowd out by that.</summary>
public sealed record RussianRouletteCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt)
{
    /// <summary>The name as the bot layer shares the crowd out (CrowdNames).</summary>
    public CrowdIdentity Identity => new(PlayerId, CreatedAt);
}

/// <summary>
/// The crowd's names Russian Roulette's virtual table shows betting (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5): the players of kind 3, test
/// accounts and every game's pool left out — the query every virtual table reads, Bát Môn's copied (CLAUDE.md §2: a family's parts are its own).
/// Reads only <c>identity.player</c> and <c>game.crowd_pool</c>: never money, never a round.
/// </summary>
public sealed class RussianRouletteCrowdStore(NpgsqlDataSource dataSource)
{
    private const string CrowdNamesSql =
        """
        SELECT p.id, p.display_name, p.created_at
          FROM identity.player AS p
         WHERE p.kind = 3
           AND NOT p.is_test_account
           AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
         ORDER BY p.id
        """;

    public async Task<IReadOnlyList<RussianRouletteCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        await using var command = dataSource.CreateCommand(CrowdNamesSql);
        var names = new List<RussianRouletteCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new RussianRouletteCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }
}
