using Npgsql;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TaiXiu.Md5;

/// <summary>A name of the crowd (kind 3, P7c): no wallet, no login — a name, and since when it exists.</summary>
public sealed record TaiXiuMd5CrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt)
{
    /// <summary>The name as the bot layer shares the crowd out (CrowdNames).</summary>
    public CrowdIdentity Identity => new(PlayerId, CreatedAt);
}

/// <summary>
/// The crowd's names Tài Xỉu MD5's virtual table shows betting (Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13): the players
/// of kind 3, test accounts and every game's pool left out — the query every virtual table reads (SicboHistoryStore.CrowdNamesSql). Reads only
/// <c>identity.player</c> and <c>game.crowd_pool</c>: never money, never a round.
/// </summary>
public sealed class TaiXiuMd5CrowdStore(NpgsqlDataSource dataSource)
{
    private const string FromCrowdSql =
        """
          FROM identity.player AS p
         WHERE p.kind = 3
           AND NOT p.is_test_account
           AND NOT EXISTS (SELECT 1 FROM game.crowd_pool AS c WHERE c.player_id = p.id)
        """;

    private const string CrowdNamesSql = "SELECT p.id, p.display_name, p.created_at\n" + FromCrowdSql + "\n ORDER BY p.id";

    private const string CountSql = "SELECT count(*), coalesce(max(p.id), 0)\n" + FromCrowdSql;

    /// <summary>
    /// How many names <see cref="ReadCrowdNamesAsync"/> would read, and the newest's id: a reader that keeps the names reads them again only
    /// when these move (names are made and retired, never renamed one by one).
    /// </summary>
    public async Task<(long Count, long NewestId)> ReadCrowdCountAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(CountSql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? (reader.GetInt64(0), reader.GetInt64(1))
            : throw new InvalidOperationException("The crowd's count came back without a row.");
    }

    public async Task<IReadOnlyList<TaiXiuMd5CrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(CrowdNamesSql);
        var names = new List<TaiXiuMd5CrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new TaiXiuMd5CrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }
}
