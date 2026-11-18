using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia.Live;

/// <summary>A crowd name as Xóc Đĩa Live's virtual table shows it: its id, when it was made (CrowdNames draws by it), its name.</summary>
public sealed record XocDiaLiveCrowdName(long Id, DateTimeOffset CreatedAt, string DisplayName)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>
/// The crowd's names for Xóc Đĩa Live's virtual table (docs/THIET-KE-XOC-DIA-LIVE.md §9.2): the family's read
/// (XocDiaRoundStore.ReadCrowdNamesAsync), without the family's round store — the live version keeps no round of the family's. Reads only.
/// </summary>
public sealed class XocDiaLiveCrowdStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    public async Task<IReadOnlyList<XocDiaLiveCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        // As Tài Xỉu's crowd reads them: kind 3, no test account, none of Tài Xỉu's pools (docs/THIET-KE-BOT-CHUNG.md §2.1).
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
        var names = new List<XocDiaLiveCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new XocDiaLiveCrowdName(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2)));
        }

        return names;
    }
}
