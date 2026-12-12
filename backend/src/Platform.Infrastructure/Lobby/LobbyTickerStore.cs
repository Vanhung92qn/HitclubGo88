using Npgsql;
using NpgsqlTypes;
using Platform.Core.Time;
using Platform.Infrastructure.Maintenance;

namespace Platform.Infrastructure.Lobby;

/// <summary>
/// The lobby ticker's read (News &amp; Mail lane, "Notify"): the admin's enabled lines (game.lobby_notify_line, V483), in their order, and the
/// maintenance windows beginning within two hours or running (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23), told before them.
/// Read-only; the runtime role holds SELECT on both. A game host reads it every <see cref="LobbyTickerOptions.Period"/>.
/// </summary>
public sealed class LobbyTickerStore(NpgsqlDataSource dataSource, BusinessCalendar calendar)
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

    /// <summary>
    /// The maintenance windows' lines (<see cref="MaintenanceWords.TickerLines"/>), the soonest first, at most
    /// <see cref="LobbyTickerLines.MostLines"/>: windows not cancelled, beginning within <see cref="MaintenanceWords.NoticeLead"/> or running,
    /// by the database's clock.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReadMaintenanceLinesAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(MaintenanceWords.NoticesSql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Double, Value = MaintenanceWords.NoticeLead.TotalSeconds });
        var notices = new List<MaintenanceNotice>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            notices.Add(new MaintenanceNotice(
                reader.IsDBNull(0) ? null : reader.GetInt16(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetBoolean(3)));
        }

        return MaintenanceWords.TickerLines(notices, calendar);
    }
}
