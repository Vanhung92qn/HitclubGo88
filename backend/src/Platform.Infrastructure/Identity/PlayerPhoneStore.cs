using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Identity;

/// <summary>What became of a request for a code.</summary>
public enum PhoneCodeFate
{
    /// <summary>A code was drawn and written into the player's inbox, in one transaction.</summary>
    Sent,

    /// <summary>Not a Vietnamese mobile number (<see cref="PhoneNumbers.Normalize"/>).</summary>
    BadNumber,

    /// <summary>This account has a number already: the popup's button is hidden then, so this is a second tab or a race.</summary>
    AlreadyActive,

    /// <summary>Another account activated that number.</summary>
    NumberTaken,

    /// <summary>A code was drawn less than <see cref="PhoneActivationPolicy.LeastBetweenCodes"/> ago.</summary>
    TooSoon,

    /// <summary><see cref="PhoneActivationPolicy.CodesPerWindow"/> codes were drawn within the window.</summary>
    TooManyCodes,
}

/// <summary>What became of a code the player typed.</summary>
public enum PhoneActivationFate
{
    /// <summary>The code was right: the number is this account's from now on.</summary>
    Activated,

    BadNumber,

    /// <summary>Not six digits (<see cref="PhoneCodes.Read"/>).</summary>
    BadCode,

    /// <summary>No code is open: none was drawn, or it died of age.</summary>
    NoCode,

    WrongCode,

    /// <summary>The open code died at its last wrong try; the player draws a new one.</summary>
    Locked,

    AlreadyActive,

    /// <summary>Another account activated that number first.</summary>
    NumberTaken,
}

/// <param name="Number">The number in its stored form on <see cref="PhoneCodeFate.Sent"/>; null otherwise. Never logged.</param>
public sealed record PhoneCodeDrawn(PhoneCodeFate Fate, string? Number = null);

/// <param name="Number">The number in its stored form on <see cref="PhoneActivationFate.Activated"/>; null otherwise.</param>
public sealed record PhoneActivation(PhoneActivationFate Fate, string? Number = null);

/// <summary>
/// The generation-B account popup's own way to a number, the one it takes while the players' Telegram bot is closed
/// (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12): a code of six digits through the player's inbox, out of
/// <c>identity.player_phone</c> (V823).
/// <list type="bullet">
/// <item>🔴 SANDBOX: no SMS is sent and none can be. A code is drawn and, in the SAME transaction, written into the player's own
/// inbox (<see cref="LobbyMailbox.SendToPlayerAsync(NpgsqlConnection, NpgsqlTransaction, long, string, string, string, CancellationToken)"/>)
/// — so "the code was sent" is never claimed unless the player can read it (CLAUDE.md rule 19). The owner asked for exactly this on
/// 18/12: "sandbox, không SMS thật".</item>
/// <item>The number itself goes where EVERY activated number goes, by either way: <c>identity.phone_link</c> (V824). This table keeps
/// the code in flight and the counters, and nothing that is read any more — <c>phone</c> and <c>activated_at</c> stay for the API of
/// the version before a rolling deploy, written and read by nothing here (ticket 26 drops them).</item>
/// <item>The player's row is locked for the whole of either call, under the lock of the player's own row that
/// <see cref="PhoneStore"/> takes first: the limits, the code and the number move together, so neither two tabs nor the two ways to a
/// number can draw two codes past the window or activate twice.</item>
/// <item><c>uq_phone_link_phone</c> decides a race between two accounts over one number — in the insert, never by reading first: the
/// loser is told <see cref="PhoneActivationFate.NumberTaken"/>, never silently sharing it.</item>
/// <item>A code is compared in constant time, and no code, number or mail content is ever logged.</item>
/// </list>
/// </summary>
public sealed class PlayerPhoneStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>The person's kind in identity.player (V490's uq_player_id_kind): a bot and a crowd name have no account popup.</summary>
    private const short PersonKind = 1;

    /// <summary>identity.phone_event's kind 1: a number was linked (V490).</summary>
    private const short EventLinked = 1;

    /// <summary>
    /// Draws a code for <paramref name="typedNumber"/> and writes it into the player's inbox, in one transaction. The player's lobbies
    /// are told at the commit, so the bell lights wherever the player is.
    /// </summary>
    public async Task<PhoneCodeDrawn> SendCodeAsync(long playerId, string? typedNumber, CancellationToken cancellationToken)
    {
        if (PhoneNumbers.Normalize(typedNumber) is not { } number)
        {
            return new PhoneCodeDrawn(PhoneCodeFate.BadNumber);
        }

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await LockPlayerAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        var row = await LockAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        if (await ReadLinkedNumberAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new PhoneCodeDrawn(PhoneCodeFate.AlreadyActive);
        }

        if (await IsTakenAsync(connection, transaction, number, cancellationToken).ConfigureAwait(false))
        {
            return new PhoneCodeDrawn(PhoneCodeFate.NumberTaken);
        }

        if (row.CodeAt is { } drawn && now - drawn < PhoneActivationPolicy.LeastBetweenCodes)
        {
            return new PhoneCodeDrawn(PhoneCodeFate.TooSoon);
        }

        var fresh = row.WindowFrom is not { } from || now - from >= PhoneActivationPolicy.CodeWindow;
        if (!fresh && row.WindowCodes >= PhoneActivationPolicy.CodesPerWindow)
        {
            return new PhoneCodeDrawn(PhoneCodeFate.TooManyCodes);
        }

        var code = PhoneCodes.NewCode();
        await using (var update = new NpgsqlCommand(
            """
            UPDATE identity.player_phone
               SET code = $2, code_phone = $3, code_at = $4, code_until = $5, wrong_tries = 0,
                   window_from = $6, window_codes = $7
             WHERE player_id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(Id(playerId));
            update.Parameters.Add(Text(code));
            update.Parameters.Add(Text(number));
            update.Parameters.Add(When(now));
            update.Parameters.Add(When(now + PhoneActivationPolicy.CodeLife));
            update.Parameters.Add(When(fresh ? now : row.WindowFrom!.Value));
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)(fresh ? 1 : row.WindowCodes + 1) });
            // The row was made and locked just above, so exactly one row is this player's (CLAUDE.md rule 18).
            await ExpectOneAsync(update, "draw a code", cancellationToken).ConfigureAwait(false);
        }

        // The code and the mail that carries it are one transaction: no answer says "sent" unless the player can read it.
        await LobbyMailbox.SendToPlayerAsync(
            connection,
            transaction,
            playerId,
            PhoneActivationMessages.MailTitle,
            PhoneActivationMessages.MailContent(PhoneNumbers.Local(number), code),
            PhoneActivationMessages.MailSentBy,
            cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneCodeDrawn(PhoneCodeFate.Sent, number);
    }

    /// <summary>Activates <paramref name="typedNumber"/> on the code the player typed.</summary>
    public async Task<PhoneActivation> ActivateAsync(long playerId, string? typedNumber, string? typedCode, CancellationToken cancellationToken)
    {
        if (PhoneNumbers.Normalize(typedNumber) is not { } number)
        {
            return new PhoneActivation(PhoneActivationFate.BadNumber);
        }

        if (PhoneCodes.Read(typedCode) is not { } code)
        {
            return new PhoneActivation(PhoneActivationFate.BadCode);
        }

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await LockPlayerAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        var row = await LockAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        if (await ReadLinkedNumberAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return new PhoneActivation(PhoneActivationFate.AlreadyActive);
        }

        if (row.Code is not { } open || row.CodeUntil is not { } until || until <= now)
        {
            return new PhoneActivation(PhoneActivationFate.NoCode);
        }

        if (!Same(open, code) || !string.Equals(row.CodePhone, number, StringComparison.Ordinal))
        {
            var tries = row.WrongTries + 1;
            var dead = tries >= PhoneActivationPolicy.WrongTriesPerCode;
            await using (var miss = new NpgsqlCommand(
                dead
                    ? """
                      UPDATE identity.player_phone
                         SET wrong_tries = $2, code = NULL, code_phone = NULL, code_at = NULL, code_until = NULL
                       WHERE player_id = $1
                      """
                    : """
                      UPDATE identity.player_phone SET wrong_tries = $2 WHERE player_id = $1
                      """,
                connection,
                transaction))
            {
                miss.Parameters.Add(Id(playerId));
                miss.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)tries });
                await miss.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new PhoneActivation(dead ? PhoneActivationFate.Locked : PhoneActivationFate.WrongCode);
        }

        // The one home of an activated number, whichever way it was activated (V824). No Telegram user and no chat: this one came
        // through the player's inbox — and uq_phone_link_phone, not a read, decides a race over the number.
        await using (var link = new NpgsqlCommand(
            """
            INSERT INTO identity.phone_link (player_id, kind, phone, telegram_user_id, telegram_chat_id, linked_at)
            VALUES ($1, $2, $3, NULL, NULL, $4)
            """,
            connection,
            transaction))
        {
            link.Parameters.Add(Id(playerId));
            link.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = PersonKind });
            link.Parameters.Add(Text(number));
            link.Parameters.Add(When(now));
            try
            {
                await ExpectOneAsync(link, "link the number", cancellationToken).ConfigureAwait(false);
            }
            catch (PostgresException taken) when (taken.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                // uq_phone_link_phone: another account took this very number while this one was typing. The primary key cannot fire —
                // this account's link was read under its own row's lock, just above.
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                return new PhoneActivation(PhoneActivationFate.NumberTaken);
            }
        }

        // The admin's log of links and unlinks (V490 identity.phone_event), as the Telegram way writes it; no Telegram user here.
        await using (var record = new NpgsqlCommand(
            """
            INSERT INTO identity.phone_event (player_id, kind, phone, telegram_user_id, at) VALUES ($1, $2, $3, NULL, $4)
            """,
            connection,
            transaction))
        {
            record.Parameters.Add(Id(playerId));
            record.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = EventLinked });
            record.Parameters.Add(Text(number));
            record.Parameters.Add(When(now));
            await ExpectOneAsync(record, "record the activation", cancellationToken).ConfigureAwait(false);
        }

        // The code is spent by the same transaction, and only the code that was just read (CLAUDE.md rule 18).
        await using (var spend = new NpgsqlCommand(
            """
            UPDATE identity.player_phone
               SET code = NULL, code_phone = NULL, code_at = NULL, code_until = NULL, wrong_tries = 0
             WHERE player_id = $1 AND code = $2
            """,
            connection,
            transaction))
        {
            spend.Parameters.Add(Id(playerId));
            spend.Parameters.Add(Text(open));
            await ExpectOneAsync(spend, "spend the code", cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneActivation(PhoneActivationFate.Activated, number);
    }

    /// <summary>
    /// Locks the player's own row, as <see cref="PhoneStore"/> does before anything else: ONE order for both ways to a number, so the
    /// bot's activation and this one never interleave for one player. The kind is the foreign keys' business, not this read's.
    /// </summary>
    private static async Task LockPlayerAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM identity.player WHERE id = $1 FOR NO KEY UPDATE", connection, transaction);
        command.Parameters.Add(Id(playerId));
        await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The player's row, made if this is the first code ever asked for, and locked until the transaction ends. The insert names the
    /// kind, so the foreign key refuses a bot or a crowd name outright.
    /// </summary>
    private static async Task<PhoneRow> LockAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using (var make = new NpgsqlCommand(
            """
            INSERT INTO identity.player_phone (player_id, kind) VALUES ($1, $2) ON CONFLICT (player_id) DO NOTHING
            """,
            connection,
            transaction))
        {
            make.Parameters.Add(Id(playerId));
            make.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = PersonKind });
            await make.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var read = new NpgsqlCommand(
            """
            SELECT code, code_phone, code_at, code_until, wrong_tries, window_from, window_codes
              FROM identity.player_phone
             WHERE player_id = $1
               FOR UPDATE
            """,
            connection,
            transaction);
        read.Parameters.Add(Id(playerId));
        await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"Player {playerId} has no phone row right after one was inserted for it.");
        }

        return new PhoneRow(
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetFieldValue<DateTimeOffset>(2),
            reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetInt16(4),
            reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
            reader.GetInt16(6));
    }

    /// <summary>The number this account has, in its stored form, or null — read where every activated number lives.</summary>
    private static async Task<string?> ReadLinkedNumberAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT phone FROM identity.phone_link WHERE player_id = $1", connection, transaction);
        command.Parameters.Add(Id(playerId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>Whether that number is some account's already — the friendly word before the unique index has to say it.</summary>
    private static async Task<bool> IsTakenAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string number, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM identity.phone_link WHERE phone = $1", connection, transaction);
        command.Parameters.Add(Text(number));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>Runs a change that must touch exactly one row (CLAUDE.md rule 18); anything else is a broken invariant.</summary>
    private static async Task ExpectOneAsync(NpgsqlCommand command, string what, CancellationToken cancellationToken)
    {
        var rows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (rows != 1)
        {
            throw new InvalidOperationException($"The account popup's phone: \"{what}\" touched {rows} rows instead of one.");
        }
    }

    /// <summary>Two codes, compared without telling how far they agree.</summary>
    private static bool Same(string stored, string typed) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored), Encoding.ASCII.GetBytes(typed));

    private static NpgsqlParameter Id(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter When(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private sealed record PhoneRow(
        string? Code,
        string? CodePhone,
        DateTimeOffset? CodeAt,
        DateTimeOffset? CodeUntil,
        short WrongTries,
        DateTimeOffset? WindowFrom,
        short WindowCodes);
}
