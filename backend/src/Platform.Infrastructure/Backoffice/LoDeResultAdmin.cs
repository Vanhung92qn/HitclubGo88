using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin panel's Lô Đề page, connected as backoffice_app (docs/THIET-KE-LO-DE.md §20; owner 2026-10-29: "theo dõi thống
/// kê trên admin"): the board — Lô Đề's draws of a span of business days, as V133's game.lode_admin_board builds it. Lô Đề's
/// results are the state's: none is set here.
/// </summary>
public sealed class LoDeResultAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>The board of <paramref name="gameId"/> (302) over the business days [<paramref name="from"/>, <paramref name="to"/>], one JSON document.</summary>
    public async Task<string> BoardAsync(short gameId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.lode_admin_board($1, $2, $3)::text", connection);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = from });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = to });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }
}
