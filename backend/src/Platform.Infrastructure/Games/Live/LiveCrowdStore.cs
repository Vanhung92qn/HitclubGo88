using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Live;

/// <summary>A crowd name as a live table shows it: its id, when it was made (CrowdNames draws by it), its name.</summary>
public sealed record LiveCrowdName(CrowdIdentity Identity, string DisplayName);

/// <summary>
/// The crowd's names for the live tables' guests, as every game reads them: kind 3, no test account, none of Tài Xỉu's pools, which hold real
/// money (docs/THIET-KE-BOT-CHUNG.md §2.1). Names only. Reads only.
/// </summary>
public sealed class LiveCrowdStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    public async Task<IReadOnlyList<LiveCrowdName>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT p.id, p.created_at, p.display_name
              FROM identity.player AS p
             WHERE p.kind = 3
               AND NOT p.is_test_account
               AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
             ORDER BY p.id
            """,
            QuickStatement);
        var names = new List<LiveCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new LiveCrowdName(new CrowdIdentity(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1)), reader.GetString(2)));
        }

        return names;
    }
}
