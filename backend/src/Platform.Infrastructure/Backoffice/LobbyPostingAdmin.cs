using System.Net;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What an admin's news/mail posting order came to at the admin host.</summary>
public enum LobbyPostResultKind
{
    /// <summary>The order is written (or was, by the same request with the same content): the worker carries it out.</summary>
    Ordered,

    /// <summary>The request id is an order already, with another content (CLAUDE.md rule 3): nothing written.</summary>
    Conflict,

    /// <summary>A recall naming an order that is not a mail send (V832, NWS02): nothing written.</summary>
    NoSuchSend,
}

/// <summary>An order's result and, when written, its id — the page then polls the order until the worker answered it.</summary>
public sealed record LobbyPostOrdered(LobbyPostResultKind Result, long? Id);

/// <summary>A news schedule the admin asks for (V480). Times of day are local (Asia/Ho_Chi_Minh).</summary>
public sealed record LobbyNewsSchedulePlan(
    string Title, string Content, string? Url, short Cadence, DateTimeOffset? RunAt, short? MinuteOfDay, short? DayOfWeek, int GraceMinutes)
{
    /// <summary>What V480's CHECKs say, said before the database: lengths, a cadence with exactly its fields, a grace of 1..1440 minutes.</summary>
    public bool IsValid =>
        (Title?.Trim(' ').Length is >= 1 and <= LobbyNews.MaxTitleLength)
        && (Content?.Trim(' ').Length is >= 1 and <= LobbyNews.MaxContentLength)
        && (Url is null || Url.Length is >= 1 and <= LobbyNews.MaxUrlLength)
        && GraceMinutes is >= 1 and <= 1440
        && Cadence switch
        {
            1 => RunAt is not null && MinuteOfDay is null && DayOfWeek is null,
            2 => RunAt is null && MinuteOfDay is >= 0 and <= 1439 && DayOfWeek is null,
            3 => RunAt is null && MinuteOfDay is >= 0 and <= 1439 && DayOfWeek is >= 0 and <= 6,
            _ => false,
        };
}

/// <summary>
/// The admin's lobby news and mail (V480; docs/HOP-DONG-TAI-KHOAN-SANH.md §3), connected as backoffice_app: each order and schedule
/// written through a SECURITY DEFINER function (news_mail_writer) with its audit row, in one transaction; the lists read through the
/// read functions (admin_board_reader). The admin host writes no lobby row and posts nothing: the worker carries the order out
/// (<see cref="LobbyPostingStore"/>), and the page polls the order until it is answered.
/// </summary>
public sealed class LobbyPostingAdmin(NpgsqlDataSource dataSource)
{
    /// <summary>Orders a page shows at the most (the read functions' own bound).</summary>
    public const int MaxPageSize = 200;

    /// <summary>Usernames one mail order may list.</summary>
    public const int MaxUsernames = 5000;

    /// <summary>Orders a news item published; the same <paramref name="requestId"/> with the same content is the same order.</summary>
    /// <exception cref="ArgumentException">A title, content empty or too long, or a url too long: the caller's checks.</exception>
    public Task<LobbyPostOrdered> OrderPublishNewsAsync(
        Guid requestId, string title, string content, string? url, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        CheckWords(title, content, url);
        return OrderAsync(
            "SELECT game.admin_order_publish_news($1, $2, $3, $4, $5)",
            command =>
            {
                command.Parameters.Add(Uuid(requestId));
                command.Parameters.Add(Text(title));
                command.Parameters.Add(Text(content));
                command.Parameters.Add(NullableText(url));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.news.publish",
            orderId => ("news_order:" + orderId, JsonSerializer.Serialize(new { requestId, title, content, url })),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Orders a news item retracted; false-returning (not in view) is still carried out, with a note.</summary>
    public Task<LobbyPostOrdered> OrderRetractNewsAsync(
        Guid requestId, long newsId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        OrderAsync(
            "SELECT game.admin_order_retract_news($1, $2, $3)",
            command =>
            {
                command.Parameters.Add(Uuid(requestId));
                command.Parameters.Add(Bigint(newsId));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.news.retract",
            orderId => ("news_order:" + orderId, JsonSerializer.Serialize(new { requestId, newsId })),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Orders a mail sent to a list of usernames (<paramref name="audience"/> 1) or to all the people (2).</summary>
    /// <exception cref="ArgumentException">A title/content empty or too long, or a bad audience/usernames: the caller's checks.</exception>
    public Task<LobbyPostOrdered> OrderSendMailAsync(
        Guid requestId, string title, string content, short audience, IReadOnlyList<string>? usernames, long actorUserId, string actorUsername, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        CheckWords(title, content, null);
        var names = audience == LobbyPostingStore.AudienceList
            ? usernames?.Select(name => name.Trim()).Where(name => name.Length is >= 1 and <= 20).Distinct(StringComparer.Ordinal).ToArray() ?? []
            : null;
        if (audience == LobbyPostingStore.AudienceList && (names is null || names.Length is 0 or > MaxUsernames))
        {
            throw new ArgumentException($"A list mail names 1 to {MaxUsernames} usernames.", nameof(usernames));
        }

        if (audience is not (LobbyPostingStore.AudienceList or LobbyPostingStore.AudienceAll))
        {
            throw new ArgumentOutOfRangeException(nameof(audience), audience, "An audience is a list (1) or all (2).");
        }

        return OrderAsync(
            "SELECT game.admin_order_send_mail($1, $2, $3, $4, $5, $6)",
            command =>
            {
                command.Parameters.Add(Uuid(requestId));
                command.Parameters.Add(Text(title));
                command.Parameters.Add(Text(content));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = audience });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = (object?)names ?? DBNull.Value });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.mail.send",
            orderId => ("mail_order:" + orderId, JsonSerializer.Serialize(new { requestId, title, audience, count = names?.Length ?? 0 })),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>
    /// Orders a mail send taken back (V832): the worker hides every mail that send wrote, and each player's bell falls with it. The same
    /// <paramref name="requestId"/> naming the same send is the same order. <see cref="LobbyPostResultKind.NoSuchSend"/> when
    /// <paramref name="sendOrderId"/> is not a mail send of this panel — nothing written.
    /// </summary>
    public Task<LobbyPostOrdered> OrderRecallMailAsync(
        Guid requestId, long sendOrderId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken) =>
        OrderAsync(
            "SELECT game.admin_order_recall_mail($1, $2, $3)",
            command =>
            {
                command.Parameters.Add(Uuid(requestId));
                command.Parameters.Add(Bigint(sendOrderId));
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.mail.recall",
            orderId => ("mail_order:" + orderId, JsonSerializer.Serialize(new { requestId, sendOrderId })),
            actorUserId,
            ip,
            cancellationToken);

    /// <summary>Creates a news schedule; the same <paramref name="requestId"/> with the same content is the same schedule.</summary>
    /// <exception cref="ArgumentException">An invalid plan (<see cref="LobbyNewsSchedulePlan.IsValid"/>).</exception>
    public Task<LobbyPostOrdered> OrderScheduleAsync(
        Guid requestId, LobbyNewsSchedulePlan plan, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.IsValid)
        {
            throw new ArgumentException("The schedule is not valid.", nameof(plan));
        }

        return OrderAsync(
            "SELECT game.admin_order_news_schedule($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)",
            command =>
            {
                command.Parameters.Add(Uuid(requestId));
                command.Parameters.Add(Text(plan.Title));
                command.Parameters.Add(Text(plan.Content));
                command.Parameters.Add(NullableText(plan.Url));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = plan.Cadence });
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)plan.RunAt ?? DBNull.Value });
                command.Parameters.Add(NullableSmallint(plan.MinuteOfDay));
                command.Parameters.Add(NullableSmallint(plan.DayOfWeek));
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = plan.GraceMinutes });
                command.Parameters.Add(By(actorUsername));
            },
            "lobby.news.schedule",
            scheduleId => ("news_schedule:" + scheduleId, JsonSerializer.Serialize(new { requestId, plan.Title, plan.Cadence })),
            actorUserId,
            ip,
            cancellationToken);
    }

    /// <summary>Cancels a schedule (stops future fires), with an audit row. False when there is no active schedule by that id.</summary>
    public async Task<bool> CancelScheduleAsync(long scheduleId, long actorUserId, string actorUsername, IPAddress? ip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        bool cancelled;
        await using (var command = new NpgsqlCommand("SELECT game.admin_cancel_news_schedule($1, $2)", connection, transaction))
        {
            command.Parameters.Add(Bigint(scheduleId));
            command.Parameters.Add(By(actorUsername));
            cancelled = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }

        if (!cancelled)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "lobby.news.schedule.cancel", "news_schedule:" + scheduleId, null, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>The newest posting orders as JSON, or the one order <paramref name="id"/> (which the page polls after a click).</summary>
    public async Task<string> ListOrdersAsync(long? id, long? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_lobby_post_list($1, $2, $3)::text", connection);
        command.Parameters.Add(Nullable(id));
        command.Parameters.Add(Nullable(before));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MaxPageSize) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>The newest news schedules as JSON (active and cancelled), newest first.</summary>
    public async Task<string> ListSchedulesAsync(long? before, int limit, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_news_schedule_list($1, $2)::text", connection);
        command.Parameters.Add(Nullable(before));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = Math.Clamp(limit, 1, MaxPageSize) });
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>The news a player's list shows now (≤ 20, newest first), as JSON: the admin's preview and retract targets.</summary>
    public async Task<string> NewsInViewAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_lobby_news_list()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "[]";
    }

    /// <summary>The automatic-news settings as JSON (V481): whether jackpot news / the golden board are on, the threshold, the rate and the lifetime.</summary>
    public async Task<string> AutoNewsSettingsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_auto_news_settings()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>Sets the automatic-news settings, with an audit row, in one transaction. False when a value is out of range.</summary>
    public async Task<bool> SetAutoNewsSettingsAsync(
        bool jackpotOn, long threshold, int perHour, bool goldenOn, int retractHours, long actorUserId, string actorUsername, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (threshold is < 1 or > MoneyLimit || perHour is < 0 or > 60 || retractHours is < 1 or > 168)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_auto_news_settings($1, $2, $3, $4, $5, $6)", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = jackpotOn });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = threshold });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = perHour });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = goldenOn });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = retractHours });
            set.Parameters.Add(By(actorUsername));
            await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        var detail = JsonSerializer.Serialize(new { jackpotOn, threshold, perHour, goldenOn, retractHours });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "lobby.auto_news.settings", "lobby_auto_news", detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// The automatic-mail settings as JSON (V487): each switch, the instant it was turned on, the big win's threshold and how many of each
    /// mail were sent.
    /// </summary>
    public async Task<string> AutoMailSettingsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("SELECT game.admin_auto_mail_settings()::text", connection);
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? "null";
    }

    /// <summary>
    /// Sets the automatic-mail settings, with an audit row, in one transaction. A switch turned on starts its instant (nothing before it is
    /// ever mailed); kept on, its instant stays; turned off, it is cleared. False when the threshold is out of range.
    /// </summary>
    public async Task<bool> SetAutoMailSettingsAsync(
        bool welcomeOn, bool jackpotOn, bool bigWinOn, long threshold, long actorUserId, string actorUsername, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actorUsername);
        if (threshold is < 1 or > MoneyLimit)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var set = new NpgsqlCommand("SELECT game.admin_set_auto_mail_settings($1, $2, $3, $4, $5)", connection, transaction))
        {
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = welcomeOn });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = jackpotOn });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = bigWinOn });
            set.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = threshold });
            set.Parameters.Add(By(actorUsername));
            await set.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }

        var detail = JsonSerializer.Serialize(new { welcomeOn, jackpotOn, bigWinOn, threshold });
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, "lobby.auto_mail.settings", "lobby_auto_mail", detail, ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    private const long MoneyLimit = 1_000_000_000_000;

    // Writes one order/schedule through its SECURITY DEFINER function, with an audit row, in one transaction.
    private async Task<LobbyPostOrdered> OrderAsync(
        string sql, Action<NpgsqlCommand> bind, string action, Func<long, (string Target, string Detail)> audit, long actorUserId, IPAddress? ip,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        long id;
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            bind(command);
            try
            {
                id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            }
            catch (PostgresException ex) when (ex.SqlState is "NWS01" or "NWS02")
            {
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                return new LobbyPostOrdered(
                    ex.SqlState == "NWS01" ? LobbyPostResultKind.Conflict : LobbyPostResultKind.NoSuchSend, null);
            }
        }

        var (target, detail) = audit(id);
        await BackofficeAudit.WriteAsync(connection, transaction, actorUserId, action, target, detail, ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new LobbyPostOrdered(LobbyPostResultKind.Ordered, id);
    }

    private static void CheckWords(string title, string content, string? url)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(content);
        if (title.Trim(' ').Length is 0 or > LobbyNews.MaxTitleLength)
        {
            throw new ArgumentException($"A title has 1 to {LobbyNews.MaxTitleLength} characters.", nameof(title));
        }

        if (content.Trim(' ').Length is 0 or > LobbyNews.MaxContentLength)
        {
            throw new ArgumentException($"A content has 1 to {LobbyNews.MaxContentLength} characters.", nameof(content));
        }

        if (url is { Length: 0 or > LobbyNews.MaxUrlLength })
        {
            throw new ArgumentException($"A url holds 1 to {LobbyNews.MaxUrlLength} characters, or there is none.", nameof(url));
        }
    }

    private static NpgsqlParameter Uuid(Guid value) => new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value };

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter By(string actorUsername) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = "admin:" + actorUsername };

    private static NpgsqlParameter NullableText(string? value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter NullableSmallint(short? value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value.HasValue ? value.Value : DBNull.Value };

    private static NpgsqlParameter Nullable(long? value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value.HasValue ? value.Value : DBNull.Value };
}
