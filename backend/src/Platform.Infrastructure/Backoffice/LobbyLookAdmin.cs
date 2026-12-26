using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The lobby's season and the links of its support menu at the admin panel ("Mùa &amp; link sảnh", V830), connected as backoffice_app: each
/// change through a SECURITY DEFINER function (news_mail_writer) with its audit row, which keeps what it replaced, in one transaction; the
/// page's read through admin_board_reader's. What may be set: <see cref="LobbyLookRules"/>, then the table's CHECKs.
/// </summary>
public sealed class LobbyLookAdmin(NpgsqlDataSource dataSource)
{
    private const string Target = "lobby_look";

    /// <summary>The look as JSON: season, seasonBy, seasonAt, liveChatUrl, hotlines, telegramUrl, facebookUrl, linksBy, linksAt.</summary>
    public async Task<string> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT game.admin_lobby_look()::text");
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException("game.lobby_look has no row.");
    }

    /// <summary>Sets the season; why it was refused, or null: <c>bad_season</c>.</summary>
    public async Task<string?> SetSeasonAsync(int season, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (season is < LobbyLookRules.LeastSeason or > LobbyLookRules.MostSeason)
        {
            return "bad_season";
        }

        await WriteAsync(
            "SELECT game.admin_set_lobby_season($1, $2)",
            [new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)season }, By(actorUsername)],
            "lobby.look.season",
            was => JsonSerializer.Serialize(new { was = (short)was, season }),
            actorUserId,
            ip,
            cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Sets the four links; "" or null unsets one. Why they were refused, or null: the link's name and its rule — <c>live_chat_</c>,
    /// <c>telegram_</c> or <c>facebook_</c> with <c>too_long</c>, <c>not_https</c> or <c>session</c> —, or <c>hotlines</c>.
    /// </summary>
    public async Task<string?> SetLinksAsync(
        string? liveChatUrl, string? hotlines, string? telegramUrl, string? facebookUrl, long actorUserId, string actorUsername, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        var (liveChat, telegram, facebook) = (Written(liveChatUrl), Written(telegramUrl), Written(facebookUrl));
        foreach (var (name, link) in new[] { ("live_chat_", liveChat), ("telegram_", telegram), ("facebook_", facebook) })
        {
            if (link is not null && LobbyLookRules.LinkRefusal(link) is { } refusal)
            {
                return name + refusal;
            }
        }

        var numbers = LobbyLookRules.HotlinesOf(hotlines, out var refused);
        if (refused)
        {
            return "hotlines";
        }

        await WriteAsync(
            "SELECT game.admin_set_lobby_links($1, $2, $3, $4, $5)::text",
            [Text(liveChat), Text(numbers), Text(telegram), Text(facebook), By(actorUsername)],
            "lobby.look.links",
            was => JsonSerializer.Serialize(
                new { was = JsonNode.Parse((string)was), liveChatUrl = liveChat, hotlines = numbers, telegramUrl = telegram, facebookUrl = facebook }),
            actorUserId,
            ip,
            cancellationToken).ConfigureAwait(false);
        return null;
    }

    // One write and its audit row, in one transaction.
    private async Task WriteAsync(
        string sql, NpgsqlParameter[] parameters, string action, Func<object, string> detail, long actorUserId, IPAddress? ip, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        object was;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddRange(parameters);
            was = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is { } found and not DBNull
                ? found
                : throw new InvalidOperationException("game.lobby_look has no row.");
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, Target, detail(was), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static string? Written(string? link) => string.IsNullOrWhiteSpace(link) ? null : link.Trim();

    private static NpgsqlParameter Text(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter By(string actorUsername) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername };
}
