using Npgsql;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TaiXiu.C5Jackpot;

/// <summary>A name of the crowd (kind 3, P7c): no wallet, no login — a name, and since when it exists.</summary>
public sealed record TaiXiuC5JackpotCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt)
{
    /// <summary>The name as the bot layer shares the crowd out (CrowdNames).</summary>
    public CrowdIdentity Identity => new(PlayerId, CreatedAt);
}

/// <summary>
/// The crowd's names Tài Xỉu Jackpot's virtual table stands at its page (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.6): the players of kind 3, test accounts
/// and every game's pool left out — the query every virtual table reads (SicboHistoryStore.CrowdNamesSql). Reads only <c>identity.player</c> and
/// <c>game.crowd_pool</c>: never money, never a live round.
/// </summary>
public sealed class TaiXiuC5JackpotCrowdStore(NpgsqlDataSource dataSource)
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

    public async Task<IReadOnlyList<TaiXiuC5JackpotCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(CrowdNamesSql);
        var names = new List<TaiXiuC5JackpotCrowdName>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(new TaiXiuC5JackpotCrowdName(reader.GetInt64(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return names;
    }
}
