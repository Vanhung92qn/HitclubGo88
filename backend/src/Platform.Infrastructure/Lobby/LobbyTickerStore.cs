using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The lobby ticker's reads (News &amp; Mail lane, Phase 2a): the crowd name pool for the virtual lines, and the recent real jackpot
/// pops from the shared core (<c>game.jackpot_pop</c>, V031). Read-only; the runtime role already holds both grants. The host caches
/// the names and reads the pops each minute.
/// </summary>
public sealed class LobbyTickerStore(NpgsqlDataSource dataSource)
{
    /// <summary>Crowd names kept for the virtual lines: more than a ticker needs, so the minute's draw has range.</summary>
    public const int NamesAtMost = 5_000;

    /// <summary>Recent pops a read looks back over.</summary>
    public const int PopsAtMost = 20;

    /// <summary>The crowd names (identity.player kind 3), oldest first, for the virtual lines. Display only — never a wallet.</summary>
    public async Task<IReadOnlyList<string>> ReadNamesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT display_name FROM identity.player WHERE kind = 3 ORDER BY id LIMIT {NamesAtMost}");
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    /// <summary>The newest real jackpot pops at or above <paramref name="threshold"/> (game.jackpot_pop status 2), biggest-first ready.</summary>
    public async Task<IReadOnlyList<LobbyTickerPop>> ReadRecentPopsAsync(long threshold, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT game_id, amount FROM game.jackpot_pop WHERE status = 2 AND amount >= $1 ORDER BY id DESC LIMIT {PopsAtMost}");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = threshold });
        var pops = new List<LobbyTickerPop>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pops.Add(new LobbyTickerPop(reader.GetInt16(0), reader.GetInt64(1)));
        }

        return pops;
    }
}
