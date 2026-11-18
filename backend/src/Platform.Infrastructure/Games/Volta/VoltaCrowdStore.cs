using Npgsql;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.Volta;

/// <summary>A name of the crowd (kind 3, P7c): no wallet, no login — a name, and since when it exists.</summary>
public sealed record VoltaCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt)
{
    /// <summary>The name as the bot layer shares the crowd out (CrowdNames).</summary>
    public CrowdIdentity Identity => new(PlayerId, CreatedAt);
}

/// <summary>
/// The crowd's names the Volta pages' virtual table, chat and top use (docs/THIET-KE-VOLTA.md §B.5.9): the players of kind 3, test accounts and
/// every game's pool left out — the query every virtual table reads (SicboHistoryStore.CrowdNamesSql). Reads only <c>identity.player</c> and
/// <c>game.crowd_pool</c>: never money, never a live round.
/// </summary>
public sealed class VoltaCrowdStore(NpgsqlDataSource dataSource)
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

    public async Task<IReadOnlyList<VoltaCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(CrowdNamesSql);
        var names = new List<VoltaCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new VoltaCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }
}
