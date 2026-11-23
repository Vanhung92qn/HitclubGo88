using Npgsql;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The lobby ticker's read (News &amp; Mail lane, "Notify"): the admin's enabled lines (game.lobby_notify_line, V483), in their order.
/// Read-only; the runtime role holds SELECT. A game host reads it every <see cref="LobbyTickerOptions.Period"/>.
/// </summary>
public sealed class LobbyTickerStore(NpgsqlDataSource dataSource)
{
    /// <summary>The enabled lines as the admin wrote them (the domain not yet put in), in order, at most <see cref="LobbyTickerLines.MostLines"/>.</summary>
    public async Task<IReadOnlyList<string>> ReadLinesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT text FROM game.lobby_notify_line WHERE enabled ORDER BY position, id LIMIT {LobbyTickerLines.MostLines}");
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }
}
