using Npgsql;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.XocDia.C5;

/// <summary>A crowd name as Xóc Đĩa's C5 virtual table shows it: its id, when it was made (CrowdNames draws by it), its name.</summary>
public sealed record XocDiaC5CrowdName(long Id, DateTimeOffset CreatedAt, string DisplayName)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>
/// The crowd's names for the virtual tables of Xóc Đĩa's two C5 versions (docs/THIET-KE-XOC-DIA-C5.md §6): as every live table reads them
/// (Tài Xỉu's crowd, Xóc Đĩa Live's, Bầu Cua Live's) — kind 3, no test account, none of Tài Xỉu's pools, which hold real money
/// (docs/THIET-KE-BOT-CHUNG.md §2.1). Names only: a guest's money at the table is the table's own. Reads only.
/// </summary>
public sealed class XocDiaC5CrowdStore(NpgsqlDataSource dataSource)
{
    private static readonly TimeSpan QuickStatement = TimeSpan.FromSeconds(2);

    public async Task<IReadOnlyList<XocDiaC5CrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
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
        var names = new List<XocDiaC5CrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new XocDiaC5CrowdName(reader.GetInt64(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetString(2)));
        }

        return names;
    }
}
