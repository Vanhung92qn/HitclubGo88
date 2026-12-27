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
/// <c>identity.player_phone</c> (V823): the phone number a person activates in the generation-B account popup
/// (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12).
/// <list type="bullet">
/// <item>🔴 SANDBOX: no SMS is sent and none can be. A code is drawn and, in the SAME transaction, written into the player's own
/// inbox (<see cref="LobbyMailbox.SendToPlayerAsync(NpgsqlConnection, NpgsqlTransaction, long, string, string, string, CancellationToken)"/>)
/// — so "the code was sent" is never claimed unless the player can read it (CLAUDE.md rule 19). The admin's player page reads the
/// same row. The owner asked for exactly this on 18/12: "sandbox, không SMS thật".</item>
/// <item>The row is locked for the whole of either call (<c>FOR UPDATE</c>): the limits, the code and the number move together, so
/// two tabs racing cannot draw two codes past the window or activate twice.</item>
/// <item>The number is written by a conditional update that must still find the row without a number and carrying THAT code
/// (CLAUDE.md rule 18), and <c>ux_player_phone_number</c> decides a race between two accounts over one number: the loser is told
/// <see cref="PhoneActivationFate.NumberTaken"/>, never silently sharing it.</item>
/// <item>A code is compared in constant time, and no code, number or mail content is ever logged.</item>
/// </list>
/// </summary>
public sealed class PlayerPhoneStore(NpgsqlDataSource dataSource, TimeProvider time)
{
    /// <summary>The person's kind in identity.player (V490's uq_player_id_kind): a bot and a crowd name have no account popup.</summary>
    private const short PersonKind = 1;

    /// <summary>PostgreSQL's unique_violation: <c>ux_player_phone_number</c>, two accounts racing over one number.</summary>
    private const string UniqueViolation = "23505";

    /// <summary>The number this account activated, in its stored form, or null when it has none.</summary>
    public async Task<string?> ReadAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT phone
              FROM identity.player_phone
             WHERE player_id = $1 AND phone IS NOT NULL
            """);
        command.Parameters.Add(Id(playerId));
        var found = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return found as string;
    }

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

        var row = await LockAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        if (row.Phone is not null)
        {
            return new PhoneCodeDrawn(PhoneCodeFate.AlreadyActive);
        }

        if (await IsTakenAsync(connection, transaction, playerId, number, cancellationToken).ConfigureAwait(false))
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
             WHERE player_id = $1 AND phone IS NULL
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
            if (await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            {
                // The row was locked above, so only a number arriving between the lock and here can do this.
                return new PhoneCodeDrawn(PhoneCodeFate.AlreadyActive);
            }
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

        var row = await LockAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false);
        if (row.Phone is not null)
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

        // The number and the spent code in ONE conditional update (CLAUDE.md rule 18).
        await using (var activate = new NpgsqlCommand(
            """
            UPDATE identity.player_phone
               SET phone = code_phone, activated_at = $3, code = NULL, code_phone = NULL, code_at = NULL, code_until = NULL,
                   wrong_tries = 0
             WHERE player_id = $1 AND phone IS NULL AND code = $2
            """,
            connection,
            transaction))
        {
            activate.Parameters.Add(Id(playerId));
            activate.Parameters.Add(Text(open));
            activate.Parameters.Add(When(now));
            try
            {
                if (await activate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    return new PhoneActivation(PhoneActivationFate.NoCode);
                }
            }
            catch (PostgresException taken) when (taken.SqlState == UniqueViolation)
            {
                // ux_player_phone_number: another account activated this very number while this one was typing.
                return new PhoneActivation(PhoneActivationFate.NumberTaken);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PhoneActivation(PhoneActivationFate.Activated, number);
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
            SELECT phone, code, code_phone, code_at, code_until, wrong_tries, window_from, window_codes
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
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
            reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
            reader.GetInt16(5),
            reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
            reader.GetInt16(7));
    }

    /// <summary>Whether another account holds that number already — the friendly word before the unique index has to say it.</summary>
    private static async Task<bool> IsTakenAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, string number, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT 1 FROM identity.player_phone WHERE phone = $2 AND player_id <> $1
            """,
            connection,
            transaction);
        command.Parameters.Add(Id(playerId));
        command.Parameters.Add(Text(number));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>Two codes, compared without telling how far they agree.</summary>
    private static bool Same(string stored, string typed) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(stored), Encoding.ASCII.GetBytes(typed));

    private static NpgsqlParameter Id(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };

    private static NpgsqlParameter Text(string value) => new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value };

    private static NpgsqlParameter When(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    private sealed record PhoneRow(
        string? Phone,
        string? Code,
        string? CodePhone,
        DateTimeOffset? CodeAt,
        DateTimeOffset? CodeUntil,
        short WrongTries,
        DateTimeOffset? WindowFrom,
        short WindowCodes);
}
