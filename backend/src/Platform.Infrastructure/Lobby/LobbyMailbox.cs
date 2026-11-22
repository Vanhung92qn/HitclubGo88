using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Lobby;

/// <summary>One mail as the inbox lists it (MessagePopup.ts:147-180, MessageItemView.ts).</summary>
public sealed record MailItem(long Id, string Sender, string Title, string Content, DateTimeOffset SentAt, bool Read);

/// <summary>The inbox in view: its newest mails, and how many of ALL the mails in view are unread.</summary>
public sealed record Inbox(IReadOnlyList<MailItem> Mails, int Unread);

/// <summary>What became of a mail sent to a username.</summary>
public abstract record MailSending
{
    private MailSending()
    {
    }

    public sealed record Sent(long MailId, long PlayerId) : MailSending;

    /// <summary>No player has that username: nothing was written.</summary>
    public sealed record NoSuchPlayer : MailSending;
}

/// <summary>
/// The players' mail (docs/HOP-DONG-TAI-KHOAN-SANH.md §3): written by a person — the worker's <c>lobby-mail</c>, later the
/// admin panel (P8) through this same service — to ONE player, from "Hệ thống" (the owner, 2026-10-18: no mail is sent by
/// itself); read, marked read and deleted by that player alone. Nothing is ever deleted: a deleted mail is hidden from its
/// player (<c>lobby.mail.deleted_at</c>).
/// </summary>
public sealed class LobbyMailbox(NpgsqlDataSource dataSource)
{
    /// <summary>"Từ:" in the mail's detail (MessagePopup.ts:204): every mail is the system's.</summary>
    public const string SystemSender = "Hệ thống";

    /// <summary>The mails an inbox lists, newest first: the client makes an item of each, without a limit of its own.</summary>
    public const int InboxSize = 50;

    // V035's CHECKs, told before the database is asked: the words count once trimmed of spaces (btrim).
    public const int MaxTitleLength = 200;
    public const int MaxContentLength = 4_000;
    public const int MaxSentByLength = 100;

    /// <summary>
    /// Writes one mail to the player named <paramref name="username"/>, from <see cref="SystemSender"/>, in its own transaction; the
    /// player's lobbies are told at the commit (<see cref="LobbyBadges.TellAsync"/>): the bell lights where the player is. The worker's
    /// <c>lobby-mail</c> command uses this; the admin panel's mail orders go through the overloads so the mail and the order's marker
    /// are one transaction.
    /// </summary>
    /// <param name="sentBy">Who wrote it — a person's name, as the command was given it.</param>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length.</exception>
    public async Task<MailSending> SendAsync(string username, string title, string content, string sentBy, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var sending = await SendAsync(connection, transaction, username, title, content, sentBy, cancellationToken).ConfigureAwait(false);
        if (sending is MailSending.Sent)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return sending;
    }

    /// <summary>
    /// Writes one mail to the player named <paramref name="username"/> within the caller's transaction, WITHOUT committing: the caller
    /// commits it with its own work. Returns <see cref="MailSending.NoSuchPlayer"/> when no player has that name (the caller does not commit).
    /// </summary>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length.</exception>
    public static async Task<MailSending> SendAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string username, string title, string content, string sentBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(username);
        Words.Check(title, MaxTitleLength, nameof(title));
        Words.Check(content, MaxContentLength, nameof(content));
        Words.Check(sentBy, MaxSentByLength, nameof(sentBy));

        MailSending.Sent sent;
        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO lobby.mail (player_id, sender, title, content, sent_by)
            SELECT p.id, $2, $3, $4, $5
              FROM identity.player AS p
             WHERE p.username = $1
            RETURNING id, player_id
            """,
            connection,
            transaction))
        {
            command.Parameters.Add(Text(username));
            command.Parameters.Add(Text(SystemSender));
            command.Parameters.Add(Text(title));
            command.Parameters.Add(Text(content));
            command.Parameters.Add(Text(sentBy));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new MailSending.NoSuchPlayer();
            }

            sent = new MailSending.Sent(reader.GetInt64(0), reader.GetInt64(1));
        }

        await LobbyBadges.TellAsync(connection, transaction, sent.PlayerId, cancellationToken).ConfigureAwait(false);
        return sent;
    }

    /// <summary>
    /// Writes one mail to the player of <paramref name="playerId"/> within the caller's transaction, WITHOUT committing, and returns
    /// its id (the fan-out of an admin's "send to all / a list": the worker resolved the player already, and records the mail's id in
    /// the delivery marker in the same transaction). The player's lobbies are told at the caller's commit. The caller ensures the id is
    /// a real player.
    /// </summary>
    /// <exception cref="ArgumentException">A title, content or name empty or past its length.</exception>
    public static async Task<long> SendToPlayerAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, string title, string content, string sentBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        Words.Check(title, MaxTitleLength, nameof(title));
        Words.Check(content, MaxContentLength, nameof(content));
        Words.Check(sentBy, MaxSentByLength, nameof(sentBy));

        long mailId;
        await using (var command = new NpgsqlCommand(
            "INSERT INTO lobby.mail (player_id, sender, title, content, sent_by) VALUES ($1, $2, $3, $4, $5) RETURNING id",
            connection,
            transaction))
        {
            command.Parameters.Add(Bigint(playerId));
            command.Parameters.Add(Text(SystemSender));
            command.Parameters.Add(Text(title));
            command.Parameters.Add(Text(content));
            command.Parameters.Add(Text(sentBy));
            mailId = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        return mailId;
    }

    /// <summary>The player's inbox: its <see cref="InboxSize"/> newest mails not deleted, and how many of all those are unread.</summary>
    public async Task<Inbox> ReadInboxAsync(long playerId, CancellationToken cancellationToken)
    {
        // One statement, one snapshot: the count is of the mails the list was read from.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT m.id, m.sender, m.title, m.content, m.sent_at, m.read_at IS NOT NULL, u.unread
              FROM (SELECT count(*)::integer AS unread
                      FROM lobby.mail
                     WHERE player_id = $1 AND deleted_at IS NULL AND read_at IS NULL) AS u
              LEFT JOIN LATERAL (SELECT id, sender, title, content, sent_at, read_at
                                   FROM lobby.mail
                                  WHERE player_id = $1 AND deleted_at IS NULL
                                  ORDER BY id DESC
                                  LIMIT {InboxSize}) AS m ON true
             ORDER BY m.id DESC
            """);
        command.Parameters.Add(Bigint(playerId));
        var mails = new List<MailItem>();
        var unread = 0;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            unread = reader.GetInt32(6);
            if (!await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false))
            {
                mails.Add(new MailItem(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetFieldValue<DateTimeOffset>(4),
                    reader.GetBoolean(5)));
            }
        }

        return new Inbox(mails, unread);
    }

    /// <summary>The player read its mail: true when it is the player's and not deleted. Marking it again keeps the first time.</summary>
    public Task<bool> MarkReadAsync(long playerId, long mailId, CancellationToken cancellationToken) => UpdateAsync(
        "UPDATE lobby.mail SET read_at = coalesce(read_at, clock_timestamp()) WHERE id = $2 AND player_id = $1 AND deleted_at IS NULL",
        playerId,
        mailId,
        cancellationToken);

    /// <summary>
    /// The player deleted its mail: hidden from it from now on. True when the mail is the player's — deleted now, or already
    /// (a delete sent again is no failure).
    /// </summary>
    public Task<bool> DeleteAsync(long playerId, long mailId, CancellationToken cancellationToken) => UpdateAsync(
        "UPDATE lobby.mail SET deleted_at = coalesce(deleted_at, clock_timestamp()) WHERE id = $2 AND player_id = $1",
        playerId,
        mailId,
        cancellationToken);

    /// <summary>One mail of the player changed; its lobbies — every tab, every host — are told the bell at the commit.</summary>
    private async Task<bool> UpdateAsync(string sql, long playerId, long mailId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.Add(Bigint(playerId));
            command.Parameters.Add(Bigint(mailId));
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                return false;
            }
        }

        await LobbyBadges.TellAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };
}

/// <summary>The lobby's texts as V035 holds them: not blank, and no longer than their column takes once trimmed of spaces.</summary>
internal static class Words
{
    public static void Check(string? text, int most, string name)
    {
        ArgumentNullException.ThrowIfNull(text, name);
        if (text.Trim(' ').Length is 0 || text.Trim(' ').Length > most)
        {
            throw new ArgumentException($"{name} must hold 1 to {most} characters, spaces around them aside.", name);
        }
    }
}
