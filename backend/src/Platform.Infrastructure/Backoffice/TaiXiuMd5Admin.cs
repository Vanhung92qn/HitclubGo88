using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The admin page's window onto Tài Xỉu MD5 (V770, <c>game.taixiu_md5_admin</c>): the live round's sid, md5 and book — what Tài and Xỉu
/// would return, its reserve and stakes — and what the house won over the settled rounds of the business day and of the seven business
/// days to today. The house pays the game out of its capital (the owner, 2026-12-17): no fund, nothing to move. Read-only; which
/// portal pages it is the endpoint's (PortalGames), never this class's.
/// </summary>
public sealed class TaiXiuMd5Admin(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// The board of <paramref name="gameId"/> as JSON, the house's takings counted from <paramref name="day"/> and from
    /// <paramref name="week"/>: the starts of business days, which the caller computes with the business calendar (CLAUDE.md rule 14).
    /// </summary>
    public async Task<string> BoardAsync(short gameId, DateTimeOffset day, DateTimeOffset week, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.taixiu_md5_admin($1, $2, $3)::text");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = day });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = week });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException($"game.taixiu_md5_admin({gameId}) answered nothing: it builds an object for every game.");
    }
}
