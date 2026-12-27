using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Infrastructure.Cluster;

namespace Platform.Infrastructure.Lobby;

/// <summary>One news item as the news list shows it (MessagePopup.ts:112-145); <see cref="Url"/> empty when it has none.</summary>
public sealed record NewsItem(long Id, string Title, string Content, string Url, DateTimeOffset PublishedAt);

/// <summary>
/// One news item as a generation-B mailbox shows it (T621/ItemMail.ts): <see cref="Read"/> is this player's own mark, and
/// <see cref="Url"/> is empty when the item has none.
/// </summary>
public sealed record MailboxNewsItem(long Id, string Title, string Content, string Url, DateTimeOffset PublishedAt, bool Read);

/// <summary>The news in a player's mailbox: the items in view that it has not hidden, and how many of them it has not read.</summary>
public sealed record InboxNews(IReadOnlyList<MailboxNewsItem> Items, int Unread);

/// <summary>
/// The lobby's news (docs/HOP-DONG-TAI-KHOAN-SANH.md §3): published and retracted by a person — the worker's
/// <c>lobby-news</c>, later the admin panel (P8) through this same service — and read by every player, the newest
/// <see cref="ShownAtMost"/>. A retracted item is hidden, never deleted.
/// </summary>
public sealed class LobbyNews(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// The news a list shows: mailsPopup.prefab has twenty item views, and a twenty-first item breaks the popup
    /// (MessagePopup.ts:222-229 shows it on a view that does not exist).
    /// </summary>
    public const int ShownAtMost = 20;

    /// <summary>
    /// What a generation-B mailbox is served of the news ($1 the player): the admin's own items in view, newest first, less the ones
    /// this player hid, each with this player's read mark (V833). The automatic items are left out on purpose — a mailbox entry per
    /// jackpot pop would bury the mail a person wrote; they keep to the Sunwin news list (<see cref="ReadShownAsync"/>).
    /// </summary>
    private static readonly string InboxSql =
        $"""
        SELECT n.id, n.title, n.content, coalesce(n.url, '') AS url, n.published_at, s.read_at IS NOT NULL AS is_read
          FROM (SELECT a.id, a.title, a.content, a.url, a.published_at
                  FROM lobby.news AS a
                 WHERE a.retracted_at IS NULL AND a.source = 0
                 ORDER BY a.published_at DESC, a.id DESC
                 LIMIT {ShownAtMost}) AS n
          LEFT JOIN lobby.news_state AS s ON s.news_id = n.id AND s.player_id = $1
         WHERE s.hidden_at IS NULL
        """;

    // V035's CHECKs, told before the database is asked.
    public const int MaxTitleLength = 200;
    public const int MaxContentLength = 4_000;
    public const int MaxUrlLength = 500;
    public const int MaxByLength = 100;

    /// <summary>
    /// Publishes an item in its own transaction; returns its id. Every lobby is told at the commit (<see cref="LobbyNewsPublished"/>):
    /// the news tab lights for everyone. The worker's <c>lobby-news</c> command uses this; the admin panel's orders go through the
    /// <see cref="NpgsqlConnection"/>/<see cref="NpgsqlTransaction"/> overload so the publish and the order's answer are one transaction.
    /// </summary>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length, a url past its length.</exception>
    public async Task<long> PublishAsync(string title, string content, string? url, string publishedBy, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var id = await PublishAsync(connection, transaction, title, content, url, publishedBy, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>
    /// Publishes an item within the caller's transaction, WITHOUT committing: the caller commits it together with its own work (the
    /// worker, carrying out an admin's order or a schedule's fire in ONE transaction — so a crash never leaves a news published with
    /// its order unanswered, nor the reverse). Returns its id; every lobby is told at the caller's commit (<see cref="LobbyNewsPublished"/>).
    /// </summary>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length, a url past its length.</exception>
    public static async Task<long> PublishAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string title, string content, string? url, string publishedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        Words.Check(title, MaxTitleLength, nameof(title));
        Words.Check(content, MaxContentLength, nameof(content));
        Words.Check(publishedBy, MaxByLength, nameof(publishedBy));
        if (url is { Length: 0 or > MaxUrlLength })
        {
            throw new ArgumentException($"A url holds 1 to {MaxUrlLength} characters, or there is none.", nameof(url));
        }

        long id;
        await using (var command = new NpgsqlCommand(
            "INSERT INTO lobby.news (title, content, url, published_by) VALUES ($1, $2, $3, $4) RETURNING id",
            connection,
            transaction))
        {
            command.Parameters.Add(Text(title));
            command.Parameters.Add(Text(content));
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)url ?? DBNull.Value });
            command.Parameters.Add(Text(publishedBy));
            id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await TransactionalNotify.SendAsync(connection, transaction, [new LobbyNewsPublished()], cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>Hides an item from every player, in its own transaction; false when there is no such item in view (none, or retracted already).</summary>
    public async Task<bool> RetractAsync(long newsId, string retractedBy, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var retracted = await RetractAsync(connection, transaction, newsId, retractedBy, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return retracted;
    }

    /// <summary>
    /// Hides an item within the caller's transaction, WITHOUT committing (the worker retracts a repeating schedule's previous copy in
    /// the same transaction as the next publish). False when there is no such item in view. No notify: a player re-reads the list when
    /// it opens the news tab.
    /// </summary>
    public static async Task<bool> RetractAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, long newsId, string retractedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        Words.Check(retractedBy, MaxByLength, nameof(retractedBy));
        await using var command = new NpgsqlCommand(
            "UPDATE lobby.news SET retracted_at = clock_timestamp(), retracted_by = $2 WHERE id = $1 AND retracted_at IS NULL",
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = newsId });
        command.Parameters.Add(Text(retractedBy));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// Publishes an AUTOMATIC item within the caller's transaction, WITHOUT committing (V481, 2b/2c): it self-retracts at
    /// <paramref name="autoRetractAt"/>, and the shown-news list keeps the admin news ahead of it. Returns its id; every lobby is told
    /// at the caller's commit. The caller commits it together with its exactly-once marker.
    /// </summary>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length, a url past its length.</exception>
    /// <param name="source">
    /// The automatic news's source: 1 = a real jackpot pop (Phase 2b), 2 = a virtual jackpot pop (Phase 2c-A). Never 0 — that is an
    /// admin item, which the regular <see cref="PublishAsync(string, string, string?, string, CancellationToken)"/> writes with no
    /// auto_retract_at. The database ties source 0 to auto_retract_at NULL (V482), so an automatic item is rejected with source 0.
    /// </param>
    public static async Task<long> PublishAutoAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string title, string content, string? url, string publishedBy, DateTimeOffset autoRetractAt,
        short source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        Words.Check(title, MaxTitleLength, nameof(title));
        Words.Check(content, MaxContentLength, nameof(content));
        Words.Check(publishedBy, MaxByLength, nameof(publishedBy));
        if (url is { Length: 0 or > MaxUrlLength })
        {
            throw new ArgumentException($"A url holds 1 to {MaxUrlLength} characters, or there is none.", nameof(url));
        }

        long id;
        await using (var command = new NpgsqlCommand(
            "INSERT INTO lobby.news (title, content, url, published_by, auto_retract_at, source) VALUES ($1, $2, $3, $4, $5, $6) RETURNING id",
            connection,
            transaction))
        {
            command.Parameters.Add(Text(title));
            command.Parameters.Add(Text(content));
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)url ?? DBNull.Value });
            command.Parameters.Add(Text(publishedBy));
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = autoRetractAt });
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = source });
            id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await TransactionalNotify.SendAsync(connection, transaction, [new LobbyNewsPublished()], cancellationToken).ConfigureAwait(false);
        return id;
    }

    /// <summary>
    /// Retracts the automatic news whose time has come (<c>auto_retract_at &lt;= now</c>), in its own transaction; returns how many.
    /// <paramref name="now"/> is the host's clock (CLAUDE.md rule 14 keeps it in C#). No notify: a player re-reads the list when it opens.
    /// </summary>
    public async Task<int> RetractExpiredAutoAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE lobby.news SET retracted_at = clock_timestamp(), retracted_by = 'auto-retract' WHERE retracted_at IS NULL AND auto_retract_at IS NOT NULL AND auto_retract_at <= $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The items in view, newest first, <see cref="ShownAtMost"/> at most.</summary>
    public async Task<IReadOnlyList<NewsItem>> ReadShownAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadShownAsync(connection, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What the player's news list shows, and the player has seen the news from now (<c>news_seen_at</c>): what is published
    /// later is new to it (cmd 104 <c>na</c>). One transaction: the items read and the instant written belong together; the
    /// player's lobbies are told at its commit, so none of them lights the news tab again (the client never turns it off on
    /// <c>na</c> 0 — a lobby that kept sending 1 would light it at every push).
    /// </summary>
    public async Task<IReadOnlyList<NewsItem>> ReadForPlayerAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var items = await ReadShownAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
        await using (var seen = new NpgsqlCommand(
            """
            INSERT INTO lobby.player_setting AS s (player_id, news_seen_at) VALUES ($1, clock_timestamp())
            ON CONFLICT (player_id) DO UPDATE SET news_seen_at = excluded.news_seen_at
            """,
            connection,
            transaction))
        {
            seen.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            await seen.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return items;
    }

    private static async Task<IReadOnlyList<NewsItem>> ReadShownAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        // The newest 20, admin news chosen before the automatic ones (so an admin item in the newest 20 admin items is never pushed
        // out of the window by automatic news — V481, 2d), then displayed newest first. Expired automatic news is excluded.
        await using var command = new NpgsqlCommand(
            $"""
            SELECT n.id, n.title, n.content, coalesce(n.url, ''), n.published_at
              FROM (SELECT a.id, a.title, a.content, a.url, a.published_at,
                           row_number() OVER (ORDER BY (a.auto_retract_at IS NOT NULL), a.published_at DESC, a.id DESC) AS rn
                      FROM lobby.news AS a
                     WHERE a.retracted_at IS NULL AND (a.auto_retract_at IS NULL OR a.auto_retract_at > clock_timestamp())) AS n
             WHERE n.rn <= {ShownAtMost}
             ORDER BY n.published_at DESC, n.id DESC
            """,
            connection,
            transaction);
        var items = new List<NewsItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            items.Add(new NewsItem(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetFieldValue<DateTimeOffset>(4)));
        }

        return items;
    }

    /// <summary>
    /// What a generation-B mailbox shows of the news, newest first, and how many of them the player has not read. The source of
    /// the list is <see cref="InboxSql"/>: the admin's own items alone.
    /// </summary>
    public async Task<InboxNews> ReadForMailboxAsync(long playerId, CancellationToken cancellationToken)
    {
        // One statement, one snapshot: the count is of the items the list was read from, as the mailbox's own read is.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT n.id, n.title, n.content, n.url, n.published_at, n.is_read, u.unread
              FROM (SELECT count(*)::integer AS unread FROM ({InboxSql}) AS c WHERE NOT c.is_read) AS u
              LEFT JOIN LATERAL (SELECT * FROM ({InboxSql}) AS m ORDER BY m.published_at DESC, m.id DESC) AS n ON true
            """);
        command.Parameters.Add(Bigint(playerId));
        var items = new List<MailboxNewsItem>();
        var unread = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            unread = reader.GetInt32(6);
            if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
            {
                items.Add(new MailboxNewsItem(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.GetBoolean(5)));
            }
        }

        return new InboxNews(items, unread);
    }

    /// <summary>How many of the news in the player's mailbox it has not read: the bell's <c>inbox_system</c>.</summary>
    public async Task<int> CountUnreadForMailboxAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand($"SELECT count(*)::integer FROM ({InboxSql}) AS c WHERE NOT c.is_read");
        command.Parameters.Add(Bigint(playerId));
        return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The player read one news item: true when it is an admin item in view. Reading it again keeps the first time. No notify —
    /// the client's own counter falls on the click (T621/PopupMail.ts:130), as it does for a mail it reads.
    /// </summary>
    public Task<bool> MarkReadAsync(long playerId, long newsId, CancellationToken cancellationToken) => MarkAsync(
        """
        INSERT INTO lobby.news_state AS s (news_id, player_id, read_at)
        SELECT n.id, $1, clock_timestamp() FROM lobby.news AS n WHERE n.id = $2 AND n.source = 0 AND n.retracted_at IS NULL
        ON CONFLICT (news_id, player_id) DO UPDATE SET read_at = coalesce(s.read_at, excluded.read_at)
        """,
        playerId,
        newsId,
        cancellationToken);

    /// <summary>
    /// The player deleted one news item: hidden from it from now on, and from nobody else. True when it is an admin item — hidden
    /// now, or already (a delete sent again is no failure, as a mail's is none). A retracted item may still be hidden: the client
    /// deletes from the list it has.
    /// </summary>
    public Task<bool> HideForPlayerAsync(long playerId, long newsId, CancellationToken cancellationToken) => MarkAsync(
        """
        INSERT INTO lobby.news_state AS s (news_id, player_id, hidden_at)
        SELECT n.id, $1, clock_timestamp() FROM lobby.news AS n WHERE n.id = $2 AND n.source = 0
        ON CONFLICT (news_id, player_id) DO UPDATE SET hidden_at = coalesce(s.hidden_at, excluded.hidden_at)
        """,
        playerId,
        newsId,
        cancellationToken);

    private async Task<bool> MarkAsync(string sql, long playerId, long newsId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Bigint(newsId));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}
