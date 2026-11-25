using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>What became of getOTPCode type 1: "this account wants that number".</summary>
public enum PhoneRequestFate
{
    /// <summary>The request is open (a new one, or the same number's still open one, kept with its live code).</summary>
    Requested,

    /// <summary>The account already has a number: it unlinks it first (owner, Q1 = A).</summary>
    AlreadyLinked,

    /// <summary>Too many wrong codes within the hour.</summary>
    Locked,

    /// <summary>Not a person's account (a bot, a crowd name): never a number.</summary>
    NotAPerson,
}

/// <summary>What became of a number its owner shared with the bot.</summary>
public enum LinkCodeFate
{
    /// <summary>A link code for the number, to be sent to the chat.</summary>
    Issued,

    /// <summary>The number is already some account's: it is unlinked there first. Told only to its owner, in the bot.</summary>
    LinkedElsewhere,

    /// <summary>A code was given to this Telegram user less than <see cref="PhonePolicy.LeastBetweenCodes"/> ago: it still holds.</summary>
    TooSoon,

    /// <summary>The number or the Telegram user had <see cref="PhonePolicy.LinkCodesPerWindow"/> codes within the hour.</summary>
    TooMany,

    /// <summary>The update was handled before (Telegram sent it again): nothing is done or said.</summary>
    AlreadyHandled,

    /// <summary>
    /// The sharer came through the game's link of a request for another number (<see cref="LinkCodeIssue.Asked"/>): no code, which that
    /// request could not use. Told only to the sharer, whose link it is.
    /// </summary>
    WrongNumber,
}

/// <summary>What became of a /start with the game's link (client patch #64, V492).</summary>
public enum StartFate
{
    /// <summary>The request is open: the bot greets the account by name; its sharer now gets the request's words.</summary>
    Greeted,

    /// <summary>No open, unexpired request has this code (expired, done, replaced, a code already given through it, or not a code).</summary>
    Spent,

    /// <summary>The update was handled before (Telegram sent it again): nothing is done or said.</summary>
    AlreadyHandled,
}

/// <summary>What became of activePhone.</summary>
public enum LinkFate
{
    Linked,

    /// <summary>No live link code of the requested number matches (none issued, expired, or another number shared).</summary>
    WrongCode,

    /// <summary>The account has no open request (it expired, or was never made).</summary>
    NoRequest,

    /// <summary>Too many wrong codes within the hour.</summary>
    Locked,

    /// <summary>The number became another account's first: the UNIQUE constraint decided.</summary>
    NumberTaken,

    /// <summary>The account has a number already (and the code is not the one that gave it).</summary>
    AlreadyLinked,

    NotAPerson,
}

/// <summary>What became of getOTPCode type 2: an unlink code for the account's linked chat.</summary>
public enum UnlinkCodeFate
{
    Issued,
    NotLinked,
    TooMany,
    Locked,
}

/// <summary>What became of deactivePhone.</summary>
public enum UnlinkFate
{
    Unlinked,
    WrongCode,
    NotLinked,
    Locked,
}

/// <summary>
/// A number a Telegram user shared as its own (contact.user_id == from.id, checked by the bot), in the stored form; the update that
/// carried it is the bot's (<paramref name="BotId"/>: each bot numbers its own updates).
/// </summary>
public sealed record PhoneShare(long BotId, long UpdateId, string Phone, long TelegramUserId, long TelegramChatId);

/// <param name="Code">The code to send — only when <see cref="Fate"/> is Issued; never logged.</param>
/// <param name="CodeId">The code's row: <see cref="PhoneStore.DropUndeliveredAsync"/> takes it back when Telegram did not take it.</param>
/// <param name="DisplayName">The asking account's name when the sharer came through its link (Issued), for the code's words.</param>
/// <param name="Asked">The number the sharer's link asked for, in the stored form (WrongNumber).</param>
public sealed record LinkCodeIssue(LinkCodeFate Fate, string? Code = null, long CodeId = 0, string? DisplayName = null, string? Asked = null);

/// <summary>getOTPCode type 1's outcome; <paramref name="Start"/> is the request's start code when Requested — for the game's answer only.</summary>
public sealed record PhoneRequest(PhoneRequestFate Fate, string? Start = null);

/// <summary>A /start with the game's link: the asking account's name and the number it typed (stored form) when Greeted.</summary>
public sealed record StartOpening(StartFate Fate, string? DisplayName = null, string? Phone = null);

/// <param name="Phone">The stored form of the account's number when Linked.</param>
public sealed record LinkResult(LinkFate Fate, string? Phone = null);

/// <param name="Code">The code to send — only when Issued; never logged.</param>
/// <param name="CodeId">The code's row: <see cref="PhoneStore.DropUndeliveredAsync"/> takes it back when Telegram did not take it.</param>
public sealed record UnlinkCodeIssue(UnlinkCodeFate Fate, string? Code = null, long CodeId = 0, long TelegramChatId = 0);

/// <summary>An admin removed this number's link (V491 event kind 3): the bot tells the chat it was linked from.</summary>
public sealed record PhoneNotice(long EventId, long TelegramChatId, string Phone, DateTimeOffset At);

/// <summary>What became of a <see cref="PhoneNotice"/> (identity.phone_event.notice).</summary>
public enum PhoneNoticeFate : short
{
    Sent = 1,

    /// <summary>Telegram said no for good (the bot blocked, the chat gone, the message refused).</summary>
    NotSent = 2,

    /// <summary>Not sent within <see cref="TelegramPlayerBotService.NoticeLife"/> (the bot was off): too late to tell.</summary>
    TooOld = 3,
}

/// <summary>
/// The phone verification's rows (V490; docs/THIET-KE-XAC-MINH-SDT.md §3, §7), through the runtime role. Every operation on an account
/// is one transaction that first locks the account's row (FOR NO KEY UPDATE: foreign keys to the player do not wait for it), so two
/// tabs never interleave; every change of state is a conditional UPDATE whose row count is checked (rule 18). One number per account and
/// one account per number are the database's constraints: a race between two accounts is lost by one of them as a unique violation.
/// Times are the application's clock, passed to every statement; the database's now() is never read.
/// </summary>
public sealed class PhoneStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    private const short LinkPurpose = 1;
    private const short UnlinkPurpose = 2;

    private const short Live = 0;
    private const short Used = 1;
    private const short DeadOfWrongTries = 2;
    private const short Replaced = 3;
    private const short Undelivered = 4;

    private const short RequestOpen = 0;
    private const short RequestDone = 1;
    private const short RequestClosed = 2;

    private const short EventLinked = 1;
    private const short EventUnlinked = 2;

    /// <summary>Requests and codes are kept a week (for support), misses a day, handled updates two days (Telegram keeps them one).</summary>
    public static readonly TimeSpan RequestRetention = TimeSpan.FromDays(7);

    public static readonly TimeSpan MissRetention = TimeSpan.FromDays(1);

    public static readonly TimeSpan UpdateRetention = TimeSpan.FromDays(2);

    /// <summary>
    /// getOTPCode type 1 with a number already in the stored form (<see cref="PhoneNumbers.Normalize"/>). A request that is open gets a new
    /// start code each time (V492): the latest answer's link is the one that opens, and nobody has opened it yet.
    /// </summary>
    public async Task<PhoneRequest> RequestLinkAsync(long playerId, string phone, CancellationToken cancellationToken)
    {
        CheckStored(phone);
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await LockPersonAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not true)
        {
            return new PhoneRequest(PhoneRequestFate.NotAPerson);
        }

        if (await ReadLinkAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new PhoneRequest(PhoneRequestFate.AlreadyLinked);
        }

        if (await IsLockedAsync(connection, transaction, playerId, now, cancellationToken).ConfigureAwait(false))
        {
            return new PhoneRequest(PhoneRequestFate.Locked);
        }

        var (start, startHash) = PhoneStarts.New();

        await using (var open = Command(
            connection, transaction, "SELECT id, phone, expires_at FROM identity.phone_request WHERE player_id = $1 AND state = $2 FOR UPDATE",
            Bigint(playerId), Smallint(RequestOpen)))
        await using (var reader = await open.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var id = reader.GetInt64(0);
                var samePhone = reader.GetString(1) == phone;
                var alive = reader.GetFieldValue<DateTimeOffset>(2) > now;
                await reader.CloseAsync().ConfigureAwait(false);

                // The client's OTP popup closes after every try (OTPPopup.ts:90-92): asking again for the same number keeps the request,
                // and so the live code its owner already holds.
                if (samePhone && alive)
                {
                    await ExpectOneAsync(
                        Command(
                            connection, transaction,
                            "UPDATE identity.phone_request SET start_hash = $2, telegram_user_id = NULL WHERE id = $1 AND state = $3",
                            Bigint(id), Bytes(startHash), Smallint(RequestOpen)),
                        "give the kept request a new start code",
                        cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return new PhoneRequest(PhoneRequestFate.Requested, start);
                }

                await ExpectOneAsync(
                    Command(connection, transaction, "UPDATE identity.phone_request SET state = $2 WHERE id = $1 AND state = $3",
                        Bigint(id), Smallint(RequestClosed), Smallint(RequestOpen)),
                    "close the account's open request",
                    cancellationToken).ConfigureAwait(false);
            }
        }

        await ExpectOneAsync(
            Command(
                connection, transaction,
                "INSERT INTO identity.phone_request (player_id, phone, created_at, expires_at, start_hash) VALUES ($1, $2, $3, $4, $5)",
                Bigint(playerId), Text(phone), Time(now), Time(now + PhonePolicy.RequestLife), Bytes(startHash)),
            "open a request",
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneRequest(PhoneRequestFate.Requested, start);
    }

    /// <summary>
    /// A /start with the game's link (client patch #64): the request whose start code it carries — open and unexpired — now names this
    /// Telegram user as the one that opened it last, in one conditional UPDATE whose row count says the fate (rule 18). The code is
    /// matched by its hash through uq_phone_request_start. The latest opener wins: a link someone else opened is not burnt for the
    /// account's owner, who only opens it again; opening it gives no code for the number — that stays its owner's (§2.8). The update is
    /// claimed in the same transaction.
    /// </summary>
    public async Task<StartOpening> OpenStartAsync(long botId, long updateId, string? start, long telegramUserId, CancellationToken cancellationToken)
    {
        var hash = PhoneStarts.HashOf(start);
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (!await ClaimAsync(connection, transaction, botId, updateId, now, cancellationToken).ConfigureAwait(false))
        {
            return new StartOpening(StartFate.AlreadyHandled);
        }

        StartOpening opening = new(StartFate.Spent);
        if (hash is not null)
        {
            await using var open = Command(
                connection, transaction,
                """
                UPDATE identity.phone_request AS r
                   SET telegram_user_id = $2
                  FROM identity.player AS p
                 WHERE r.start_hash = $1 AND r.state = $3 AND r.expires_at > $4 AND p.id = r.player_id
                RETURNING p.display_name, r.phone
                """,
                Bytes(hash), Bigint(telegramUserId), Smallint(RequestOpen), Time(now));
            await using var reader = await open.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                opening = new StartOpening(StartFate.Greeted, reader.GetString(0), reader.GetString(1));
                if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("A start code opened more than one request.");
                }
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return opening;
    }

    /// <summary>
    /// A number its owner shared with the bot: a link code for it (any account that asked for this number may use it — only the owner
    /// sees it), unless the number is some account's already or the limits say no. The update is claimed in the same transaction, so an
    /// update Telegram sends again is handled once. A sharer that opened a request's link last (V492) shares for that request: another
    /// number gets no code (WrongNumber), and the code given through the link spends it (start_hash NULL: the same link opens no more).
    /// </summary>
    public async Task<LinkCodeIssue> IssueLinkCodeAsync(PhoneShare share, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(share);
        CheckStored(share.Phone);
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (!await ClaimAsync(connection, transaction, share.BotId, share.UpdateId, now, cancellationToken).ConfigureAwait(false))
        {
            return new LinkCodeIssue(LinkCodeFate.AlreadyHandled);
        }

        // The request this sharer opened the link of last, if it is still open (locked: request before codes, as activePhone does).
        long? through = null;
        string? displayName = null;
        await using (var opened = Command(
            connection, transaction,
            """
            SELECT r.id, r.phone, p.display_name
              FROM identity.phone_request AS r
              JOIN identity.player AS p ON p.id = r.player_id
             WHERE r.telegram_user_id = $1 AND r.state = $2 AND r.expires_at > $3
             ORDER BY r.id DESC
             LIMIT 1
               FOR UPDATE OF r
            """,
            Bigint(share.TelegramUserId), Smallint(RequestOpen), Time(now)))
        await using (var reader = await opened.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var asked = reader.GetString(1);
                if (asked != share.Phone)
                {
                    await reader.CloseAsync().ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    return new LinkCodeIssue(LinkCodeFate.WrongNumber, Asked: asked);
                }

                through = reader.GetInt64(0);
                displayName = reader.GetString(2);
            }
        }

        LinkCodeFate? refusal;
        await using (var check = Command(
            connection, transaction,
            """
            SELECT EXISTS (SELECT 1 FROM identity.phone_link WHERE phone = $1),
                   (SELECT max(created_at) FROM identity.phone_code WHERE purpose = $3 AND telegram_user_id = $2 AND state <> $5),
                   (SELECT count(*) FROM identity.phone_code WHERE purpose = $3 AND telegram_user_id = $2 AND created_at > $4),
                   (SELECT count(*) FROM identity.phone_code WHERE purpose = $3 AND phone = $1 AND created_at > $4)
            """,
            Text(share.Phone), Bigint(share.TelegramUserId), Smallint(LinkPurpose), Time(now - PhonePolicy.CodeWindow), Smallint(Undelivered)))
        await using (var reader = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            refusal = reader.GetBoolean(0) ? LinkCodeFate.LinkedElsewhere
                : !reader.IsDBNull(1) && reader.GetFieldValue<DateTimeOffset>(1) > now - PhonePolicy.LeastBetweenCodes ? LinkCodeFate.TooSoon
                : reader.GetInt64(2) >= PhonePolicy.LinkCodesPerWindow || reader.GetInt64(3) >= PhonePolicy.LinkCodesPerWindow ? LinkCodeFate.TooMany
                : null;
        }

        if (refusal is { } fate)
        {
            // The update stays claimed: the refusal is the answer to it.
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new LinkCodeIssue(fate);
        }

        // One live link code per number: a newer one replaces it (an expired one still counts as "live" until replaced).
        await using (var replace = Command(
            connection, transaction, "UPDATE identity.phone_code SET state = $3 WHERE purpose = $2 AND phone = $1 AND state = $4",
            Text(share.Phone), Smallint(LinkPurpose), Smallint(Replaced), Smallint(Live)))
        {
            await replace.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var code = PhoneCodes.NewCode();
        var salt = PhoneCodes.NewSalt();
        long id;
        await using (var insert = Command(
            connection, transaction,
            """
            INSERT INTO identity.phone_code (purpose, phone, telegram_user_id, telegram_chat_id, salt, hash, created_at, expires_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            RETURNING id
            """,
            Smallint(LinkPurpose), Text(share.Phone), Bigint(share.TelegramUserId), Bigint(share.TelegramChatId),
            Bytes(salt), Bytes(PhoneCodes.Hash(salt, code)), Time(now), Time(now + PhonePolicy.CodeLife)))
        {
            id = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        if (through is { } requestId)
        {
            // The link gave its code: it opens no more (the request stays open for the code; its sharer shares again without it).
            await ExpectOneAsync(
                Command(connection, transaction, "UPDATE identity.phone_request SET start_hash = NULL WHERE id = $1 AND state = $2",
                    Bigint(requestId), Smallint(RequestOpen)),
                "spend the request's start code",
                cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new LinkCodeIssue(LinkCodeFate.Issued, code, id, displayName);
    }

    /// <summary>Any other update of the bot (a /start, a text): true the first time, false when Telegram sent it again.</summary>
    public async Task<bool> ClaimUpdateAsync(long botId, long updateId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ClaimAsync(connection, null, botId, updateId, now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>activePhone: the code the player typed, against the live link code of the number its open request names.</summary>
    public async Task<LinkResult> LinkAsync(long playerId, string? typed, CancellationToken cancellationToken)
    {
        var code = PhoneCodes.Read(typed);
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await LockPersonAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not true)
        {
            return new LinkResult(LinkFate.NotAPerson);
        }

        if (await IsLockedAsync(connection, transaction, playerId, now, cancellationToken).ConfigureAwait(false))
        {
            return new LinkResult(LinkFate.Locked);
        }

        if (await ReadLinkAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is { } link)
        {
            // The same activePhone asked again finds its own answer: the code that gave the account its number.
            var mine = code is not null && await UsedItAsync(connection, transaction, playerId, link.Phone, code, cancellationToken).ConfigureAwait(false);
            return new LinkResult(mine ? LinkFate.Linked : LinkFate.AlreadyLinked, mine ? link.Phone : null);
        }

        long requestId;
        string phone;
        await using (var request = Command(
            connection, transaction,
            "SELECT id, phone FROM identity.phone_request WHERE player_id = $1 AND state = $2 AND expires_at > $3 FOR UPDATE",
            Bigint(playerId), Smallint(RequestOpen), Time(now)))
        await using (var reader = await request.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return new LinkResult(LinkFate.NoRequest);
            }

            requestId = reader.GetInt64(0);
            phone = reader.GetString(1);
        }

        var live = await ReadLiveCodeAsync(
            connection, transaction,
            "WHERE purpose = $1 AND phone = $2 AND state = $3 AND expires_at > $4",
            [Smallint(LinkPurpose), Text(phone), Smallint(Live), Time(now)],
            cancellationToken).ConfigureAwait(false);
        if (live is null || code is null || !PhoneCodes.Matches(live.Salt, live.Hash, code))
        {
            await MissAsync(connection, transaction, playerId, live, now, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new LinkResult(LinkFate.WrongCode);
        }

        await ExpectOneAsync(
            Command(connection, transaction, "UPDATE identity.phone_code SET state = $2, used_by = $3 WHERE id = $1 AND state = $4",
                Bigint(live.Id), Smallint(Used), Bigint(playerId), Smallint(Live)),
            "use the link code",
            cancellationToken).ConfigureAwait(false);
        await ExpectOneAsync(
            Command(connection, transaction, "UPDATE identity.phone_request SET state = $2 WHERE id = $1 AND state = $3",
                Bigint(requestId), Smallint(RequestDone), Smallint(RequestOpen)),
            "finish the request",
            cancellationToken).ConfigureAwait(false);

        try
        {
            await ExpectOneAsync(
                Command(
                    connection, transaction,
                    "INSERT INTO identity.phone_link (player_id, phone, telegram_user_id, telegram_chat_id, linked_at) VALUES ($1, $2, $3, $4, $5)",
                    Bigint(playerId), Text(phone), Bigint(live.TelegramUserId), Bigint(live.TelegramChatId), Time(now)),
                "link the number",
                cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "uq_phone_link_phone")
        {
            // Another account got the number first; nothing of this try stays (the code stays live for its owner).
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return new LinkResult(LinkFate.NumberTaken);
        }

        await AddEventAsync(connection, transaction, playerId, EventLinked, phone, live.TelegramUserId, now, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new LinkResult(LinkFate.Linked, phone);
    }

    /// <summary>getOTPCode type 2: an unlink code for the account's linked chat. The caller sends it — after this has committed.</summary>
    public async Task<UnlinkCodeIssue> IssueUnlinkCodeAsync(long playerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await LockPersonAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not true
            || await ReadLinkAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            return new UnlinkCodeIssue(UnlinkCodeFate.NotLinked);
        }

        if (await IsLockedAsync(connection, transaction, playerId, now, cancellationToken).ConfigureAwait(false))
        {
            return new UnlinkCodeIssue(UnlinkCodeFate.Locked);
        }

        await using (var count = Command(
            connection, transaction, "SELECT count(*) FROM identity.phone_code WHERE purpose = $1 AND player_id = $2 AND created_at > $3",
            Smallint(UnlinkPurpose), Bigint(playerId), Time(now - PhonePolicy.CodeWindow)))
        {
            if ((long)(await count.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! >= PhonePolicy.UnlinkCodesPerWindow)
            {
                return new UnlinkCodeIssue(UnlinkCodeFate.TooMany);
            }
        }

        await using (var replace = Command(
            connection, transaction, "UPDATE identity.phone_code SET state = $3 WHERE purpose = $2 AND player_id = $1 AND state = $4",
            Bigint(playerId), Smallint(UnlinkPurpose), Smallint(Replaced), Smallint(Live)))
        {
            await replace.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        var code = PhoneCodes.NewCode();
        var salt = PhoneCodes.NewSalt();
        long id;
        await using (var insert = Command(
            connection, transaction,
            """
            INSERT INTO identity.phone_code (purpose, phone, telegram_user_id, telegram_chat_id, player_id, salt, hash, created_at, expires_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            RETURNING id
            """,
            Smallint(UnlinkPurpose), Text(link.Phone), Bigint(link.TelegramUserId), Bigint(link.TelegramChatId), Bigint(playerId),
            Bytes(salt), Bytes(PhoneCodes.Hash(salt, code)), Time(now), Time(now + PhonePolicy.CodeLife)))
        {
            id = (long)(await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new UnlinkCodeIssue(UnlinkCodeFate.Issued, code, id, link.TelegramChatId);
    }

    /// <summary>
    /// A code Telegram did not take (the player blocked the bot) or did not say it took: it dies, so no code the player never saw is left
    /// live — and a link code that never arrived does not hold the next one back (<see cref="PhonePolicy.LeastBetweenCodes"/>). False when
    /// it was no longer live (used, or replaced in the meantime).
    /// </summary>
    public async Task<bool> DropUndeliveredAsync(long codeId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("UPDATE identity.phone_code SET state = $2 WHERE id = $1 AND state = $3");
        command.Parameters.Add(Bigint(codeId));
        command.Parameters.Add(Smallint(Undelivered));
        command.Parameters.Add(Smallint(Live));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>deactivePhone: the code the player typed, against the account's live unlink code.</summary>
    public async Task<UnlinkFate> UnlinkAsync(long playerId, string? typed, CancellationToken cancellationToken)
    {
        var code = PhoneCodes.Read(typed);
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await LockPersonAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not true
            || await ReadLinkAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not { } link)
        {
            return UnlinkFate.NotLinked;
        }

        if (await IsLockedAsync(connection, transaction, playerId, now, cancellationToken).ConfigureAwait(false))
        {
            return UnlinkFate.Locked;
        }

        var live = await ReadLiveCodeAsync(
            connection, transaction,
            "WHERE purpose = $1 AND player_id = $2 AND phone = $3 AND state = $4 AND expires_at > $5",
            [Smallint(UnlinkPurpose), Bigint(playerId), Text(link.Phone), Smallint(Live), Time(now)],
            cancellationToken).ConfigureAwait(false);
        if (live is null || code is null || !PhoneCodes.Matches(live.Salt, live.Hash, code))
        {
            await MissAsync(connection, transaction, playerId, live, now, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return UnlinkFate.WrongCode;
        }

        await ExpectOneAsync(
            Command(connection, transaction, "UPDATE identity.phone_code SET state = $2 WHERE id = $1 AND state = $3",
                Bigint(live.Id), Smallint(Used), Smallint(Live)),
            "use the unlink code",
            cancellationToken).ConfigureAwait(false);
        await ExpectOneAsync(
            Command(connection, transaction, "DELETE FROM identity.phone_link WHERE player_id = $1 AND phone = $2",
                Bigint(playerId), Text(link.Phone)),
            "unlink the number",
            cancellationToken).ConfigureAwait(false);
        await AddEventAsync(connection, transaction, playerId, EventUnlinked, link.Phone, link.TelegramUserId, now, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return UnlinkFate.Unlinked;
    }

    /// <summary>The account's number in the stored form, or null.</summary>
    public async Task<string?> ReadPhoneAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT phone FROM identity.phone_link WHERE player_id = $1");
        command.Parameters.Add(Bigint(playerId));
        return (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Removes what outlived its retention: old requests and codes, old misses, old handled updates. Returns the rows removed.</summary>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var removed = 0;
        foreach (var (sql, before) in new (string, DateTimeOffset)[]
        {
            ("DELETE FROM identity.phone_request WHERE created_at < $1", now - RequestRetention),
            ("DELETE FROM identity.phone_code WHERE created_at < $1", now - RequestRetention),
            ("DELETE FROM identity.phone_miss WHERE at < $1", now - MissRetention),
            ("DELETE FROM identity.telegram_update WHERE received_at < $1", now - UpdateRetention),
        })
        {
            await using var command = Command(connection, transaction, sql, Time(before));
            removed += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return removed;
    }

    /// <summary>The bot's notices still to send (V491: an admin removed a link), oldest first, at most <paramref name="most"/>.</summary>
    public async Task<IReadOnlyList<PhoneNotice>> ReadNoticesAsync(int most, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = Command(
            connection, null,
            "SELECT id, telegram_chat_id, phone, at FROM identity.phone_event WHERE notice = 0 ORDER BY id LIMIT $1",
            new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = most });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var notices = new List<PhoneNotice>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            notices.Add(new PhoneNotice(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return notices;
    }

    /// <summary>
    /// A notice's outcome, once (CLAUDE.md rule 18): false when it was not waiting any more. One poller sends (the "TGPLAYER" lock) and
    /// a later turn reads only what is still waiting, so a notice is sent once — or again after a send whose answer was lost: at least
    /// once, as a lost notice is worse than a repeated one.
    /// </summary>
    public async Task<bool> MarkNoticeAsync(long eventId, PhoneNoticeFate fate, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = Command(
            connection, null,
            "UPDATE identity.phone_event SET notice = $2, notice_at = $3 WHERE id = $1 AND notice = 0",
            Bigint(eventId), Smallint((short)fate), Time(time.GetUtcNow()));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private sealed record LinkRow(string Phone, long TelegramUserId, long TelegramChatId);

    private sealed record CodeRow(long Id, byte[] Salt, byte[] Hash, short WrongAttempts, long TelegramUserId, long TelegramChatId);

    /// <summary>Locks the account's row: true for a person, false for a bot or a crowd name, null when there is no such player.</summary>
    private static async Task<bool?> LockPersonAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction, "SELECT kind FROM identity.player WHERE id = $1 FOR NO KEY UPDATE", Bigint(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short kind ? kind == 1 : null;
    }

    private static async Task<LinkRow?> ReadLinkAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction,
            "SELECT phone, telegram_user_id, telegram_chat_id FROM identity.phone_link WHERE player_id = $1",
            Bigint(playerId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new LinkRow(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2))
            : null;
    }

    private static async Task<bool> IsLockedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction, "SELECT count(*) FROM identity.phone_miss WHERE player_id = $1 AND at > $2",
            Bigint(playerId), Time(now - PhonePolicy.MissWindow));
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! >= PhonePolicy.MissesPerWindow;
    }

    private static async Task<CodeRow?> ReadLiveCodeAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string where, NpgsqlParameter[] parameters, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction,
            $"SELECT id, salt, hash, wrong_attempts, telegram_user_id, telegram_chat_id FROM identity.phone_code {where} FOR UPDATE",
            parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new CodeRow(
                reader.GetInt64(0), reader.GetFieldValue<byte[]>(1), reader.GetFieldValue<byte[]>(2), reader.GetInt16(3),
                reader.GetInt64(4), reader.GetInt64(5))
            : null;
    }

    /// <summary>A wrong code: the account's miss, and the live code's wrong try — its fifth kills it.</summary>
    private static async Task MissAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CodeRow? live, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await ExpectOneAsync(
            Command(connection, transaction, "INSERT INTO identity.phone_miss (player_id, at) VALUES ($1, $2)", Bigint(playerId), Time(now)),
            "count a miss",
            cancellationToken).ConfigureAwait(false);
        if (live is null)
        {
            return;
        }

        var tries = (short)(live.WrongAttempts + 1);
        await ExpectOneAsync(
            Command(
                connection, transaction, "UPDATE identity.phone_code SET wrong_attempts = $2, state = $3 WHERE id = $1 AND state = $4",
                Bigint(live.Id), Smallint(tries), Smallint(tries >= PhonePolicy.WrongTriesPerCode ? DeadOfWrongTries : Live), Smallint(Live)),
            "count a wrong try",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the code is the link code this account used for this number.</summary>
    private static async Task<bool> UsedItAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, string phone, string code, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction,
            "SELECT salt, hash FROM identity.phone_code WHERE purpose = $1 AND used_by = $2 AND phone = $3 AND state = $4 ORDER BY id DESC LIMIT 1",
            Smallint(LinkPurpose), Bigint(playerId), Text(phone), Smallint(Used));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            && PhoneCodes.Matches(reader.GetFieldValue<byte[]>(0), reader.GetFieldValue<byte[]>(1), code);
    }

    private static async Task<bool> ClaimAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, long botId, long updateId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var command = Command(
            connection, transaction,
            "INSERT INTO identity.telegram_update (bot_id, update_id, received_at) VALUES ($1, $2, $3) ON CONFLICT (bot_id, update_id) DO NOTHING",
            Bigint(botId), Bigint(updateId), Time(now));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    private static async Task AddEventAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, short kind, string phone, long telegramUserId,
        DateTimeOffset now, CancellationToken cancellationToken) =>
        await ExpectOneAsync(
            Command(
                connection, transaction,
                "INSERT INTO identity.phone_event (player_id, kind, phone, telegram_user_id, at) VALUES ($1, $2, $3, $4, $5)",
                Bigint(playerId), Smallint(kind), Text(phone), Bigint(telegramUserId), Time(now)),
            "record the event",
            cancellationToken).ConfigureAwait(false);

    /// <summary>Runs a change that must touch exactly one row (rule 18); anything else is a broken invariant, not an answer.</summary>
    private static async Task ExpectOneAsync(NpgsqlCommand command, string what, CancellationToken cancellationToken)
    {
        await using (command)
        {
            var rows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (rows != 1)
            {
                throw new InvalidOperationException($"Phone verification: \"{what}\" touched {rows} rows instead of one.");
            }
        }
    }

    private static void CheckStored(string phone)
    {
        if (PhoneNumbers.Normalize(phone) != phone)
        {
            throw new ArgumentException("A phone number is passed in its stored form.", nameof(phone));
        }
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params NpgsqlParameter[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        return command;
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Smallint(short value) => new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter Bytes(byte[] value) => new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = value };

    private static NpgsqlParameter Time(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };
}
