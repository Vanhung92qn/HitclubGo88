using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Roulette.Live;

/// <summary>A crowd name as Roulette C5's virtual table shows it: its id, its name, when it was made (CrowdNames draws by it).</summary>
public sealed record RouletteLiveCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// The crowd's names for Roulette C5's virtual table and its top (kind 3): no test account, no game's crowd pool — as Sicbo's and
/// Baccarat's read them. The live version keeps no round of the family's: it reads only identity.player. Reads only.
/// </summary>
public sealed class RouletteLiveCrowdStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan ReadStatement = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyList<RouletteLiveCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.display_name, p.created_at
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            ReadStatement);
        var names = new List<RouletteLiveCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new RouletteLiveCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }
}
