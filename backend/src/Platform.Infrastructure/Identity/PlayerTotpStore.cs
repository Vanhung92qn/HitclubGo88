using Net.Codecrete.QrCodeGenerator;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Identity;
using Platform.Infrastructure.Backoffice;

namespace Platform.Infrastructure.Identity;

/// <summary>What became of a change the security tab asked for.</summary>
public enum TotpChangeFate
{
    /// <summary>The code was right and the change is stored.</summary>
    Done,

    /// <summary>The portal carries no sealing key (<see cref="IdentityOptions.TotpKeyConfigKey"/>): the feature is not open here.</summary>
    Closed,

    /// <summary>No authenticator is registered, so there is no code to check (an unbind or a setting without one).</summary>
    NotRegistered,

    /// <summary>One is registered already: a new secret needs an unbind first.</summary>
    AlreadyRegistered,

    /// <summary>The code does not match the secret, or it was accepted once already (a replay within its window).</summary>
    WrongCode,
}

/// <param name="State">The switches as they now stand, on <see cref="TotpChangeFate.Done"/>; null otherwise.</param>
public sealed record TotpChange(TotpChangeFate Fate, OtpState? State);

/// <summary>
/// <c>identity.player_totp</c> (V821): the ONE authenticator a person registers in the generation-B security tab
/// (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10). The shared secret is sealed under <see cref="IdentityOptions.TotpKey"/>
/// (<see cref="TotpSecretProtector"/>), never stored plain: a reader of this table alone derives nobody's codes.
/// <list type="bullet">
/// <item>A row appears when the tab is opened — the QR must show a secret before the player can confirm one — and
/// <c>confirmed_at</c> tells a pending secret from a registered authenticator. Opening the tab again draws a NEW secret over
/// a pending row (the old QR is then useless, which is what a player who lost the first scan wants); over a registered one it
/// draws nothing, so an authenticator is never replaced without the code of the one in place.</item>
/// <item>Every code is spent: the step it matched is written with a conditional UPDATE that must find a step strictly greater
/// than the last one taken (CLAUDE.md rule 18), so the same code never works twice — a code read over a player's shoulder is
/// dead the moment the player uses it.</item>
/// <item>With no key the three code-checking calls answer <see cref="TotpChangeFate.Closed"/> and no secret is ever made; the
/// switches are still read, so a portal whose key was taken away reports the authenticator it has, rather than hiding it.</item>
/// </list>
/// </summary>
public sealed class PlayerTotpStore(NpgsqlDataSource dataSource, TimeProvider time, IdentityOptions options)
{
    /// <summary>The person's kind in identity.player (V490's uq_player_id_kind): a bot and a crowd name have no security tab.</summary>
    private const short PersonKind = 1;

    /// <summary>The modules of the QR, in pixels: the client draws it into a sprite about 240 px wide.</summary>
    private const int QrModuleSize = 6;

    private readonly TotpSecretProtector? protector = options is null
        ? throw new ArgumentNullException(nameof(options))
        : options.TotpKey is { } key ? new TotpSecretProtector(key) : null;

    /// <summary>Whether this portal can seal a secret at all (<see cref="IdentityOptions.TotpKeyConfigKey"/> is set).</summary>
    public bool IsOpen => protector is not null;

    /// <summary>
    /// The registered authenticator's switches, or null when the person has none (or has not confirmed the pending one). Reads no
    /// secret, so it answers whether or not the portal carries the key.
    /// </summary>
    public async Task<OtpState?> ReadAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT login_action, withdraw, withdraw_safe
              FROM identity.player_totp
             WHERE player_id = $1 AND confirmed_at IS NOT NULL
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new OtpState((OtpLoginAsk)reader.GetInt16(0), reader.GetBoolean(1), reader.GetBoolean(2))
            : null;
    }

    /// <summary>
    /// The QR an authenticator app scans, as the <c>data:image/png;base64,…</c> the client hands straight to an
    /// <c>Image</c> ([H] T627/LayerUserSecurityEAuthen.ts:143-160, [G] T626/…:149-166) — a fresh secret, pending until a code
    /// confirms it. Null when the portal carries no key, when an authenticator is registered already, or when
    /// <paramref name="playerId"/> is no person's.
    /// </summary>
    /// <param name="issuer">The name the app lists the account under: the portal's host (<c>PublicOrigin.Host</c>).</param>
    public async Task<string?> QrAsync(long playerId, string username, string issuer, CancellationToken cancellationToken)
    {
        if (protector is null)
        {
            return null;
        }

        var secret = Totp.NewSecret();
        await using var upsert = dataSource.CreateCommand(
            """
            INSERT INTO identity.player_totp (player_id, secret, made_at)
            SELECT $1, $2, $3 FROM identity.player WHERE id = $1 AND kind = $4
                ON CONFLICT (player_id) DO UPDATE
                   SET secret = EXCLUDED.secret, made_at = EXCLUDED.made_at, last_step = NULL
                 WHERE identity.player_totp.confirmed_at IS NULL
            RETURNING player_id
            """);
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = protector.Seal(secret) });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = time.GetUtcNow() });
        upsert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = PersonKind });
        if (await upsert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not long)
        {
            // No person by that id, or the row is a CONFIRMED authenticator the WHERE kept: no new secret was stored, so none is shown.
            return null;
        }

        return "data:image/png;base64," + Convert.ToBase64String(
            QrCode.EncodeText(Totp.OtpAuthUri(issuer, username, secret), QrCode.Ecc.Medium).ToPngBitmap(4, QrModuleSize, 0x000000, 0xffffff));
    }

    /// <summary>
    /// Confirms the pending secret with a code from the app: the authenticator is registered, with every switch off — the tab shows
    /// them and the player turns on what it wants (<see cref="SetSettingsAsync"/>).
    /// </summary>
    public async Task<TotpChange> RegisterAsync(long playerId, string? code, CancellationToken cancellationToken)
    {
        if (protector is null)
        {
            return new TotpChange(TotpChangeFate.Closed, null);
        }

        if (await SecretAsync(playerId, confirmed: false, cancellationToken).ConfigureAwait(false) is not { } pending)
        {
            // Either no secret was drawn (the tab was never opened) or one is confirmed already.
            return new TotpChange(
                await ReadAsync(playerId, cancellationToken).ConfigureAwait(false) is null
                    ? TotpChangeFate.NotRegistered
                    : TotpChangeFate.AlreadyRegistered,
                null);
        }

        if (Totp.Match(pending.Secret, code, time.GetUtcNow()) is not { } step)
        {
            return new TotpChange(TotpChangeFate.WrongCode, null);
        }

        // 🔴 The sealed bytes the code was checked against are part of the WHERE: a second tab opening the security tab between the read
        // above and this statement draws a NEW secret over the pending row, and confirming THAT one on a code from the OLD QR would
        // register an authenticator whose code the player's phone cannot make — an account nobody could ever unbind (lead, 27/12).
        await using var confirm = dataSource.CreateCommand(
            """
            UPDATE identity.player_totp
               SET confirmed_at = $2, last_step = $3
             WHERE player_id = $1
               AND confirmed_at IS NULL
               AND secret = $4
               AND (last_step IS NULL OR last_step < $3)
            RETURNING login_action, withdraw, withdraw_safe
            """);
        confirm.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        confirm.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = time.GetUtcNow() });
        confirm.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = step });
        confirm.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = pending.Sealed });
        return await StateOfAsync(confirm, cancellationToken).ConfigureAwait(false) is { } state
            ? new TotpChange(TotpChangeFate.Done, state)
            // Another request confirmed it, spent this very code, or drew another secret between the read and here.
            : new TotpChange(TotpChangeFate.WrongCode, null);
    }

    /// <summary>Takes the registered authenticator away, on a code from it: the row goes, and the tab offers a new QR.</summary>
    public async Task<TotpChange> UnbindAsync(long playerId, string? code, CancellationToken cancellationToken)
    {
        if (await StepAsync(playerId, code, cancellationToken).ConfigureAwait(false) is not { } step)
        {
            return await RefusalAsync(playerId, cancellationToken).ConfigureAwait(false);
        }

        // The code is spent by the delete itself: the row carrying last_step is the row that goes.
        await using var delete = dataSource.CreateCommand(
            """
            DELETE FROM identity.player_totp
             WHERE player_id = $1
               AND confirmed_at IS NOT NULL
               AND (last_step IS NULL OR last_step < $2)
            RETURNING login_action, withdraw, withdraw_safe
            """);
        delete.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        delete.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = step });
        return await StateOfAsync(delete, cancellationToken).ConfigureAwait(false) is not null
            // The authenticator is gone: no switch stands any more.
            ? new TotpChange(TotpChangeFate.Done, null)
            : new TotpChange(TotpChangeFate.WrongCode, null);
    }

    /// <summary>
    /// Stores the three switches, on a code from the registered authenticator ([H] T628/UserSecurityOTPActive.ts:141-171 sends them
    /// together, so they are written together).
    /// </summary>
    public async Task<TotpChange> SetSettingsAsync(
        long playerId, string? code, OtpLoginAsk loginAsk, bool withdraw, bool withdrawSafe, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(loginAsk))
        {
            throw new ArgumentOutOfRangeException(nameof(loginAsk), loginAsk, "The login action is not one the tab offers.");
        }

        if (await StepAsync(playerId, code, cancellationToken).ConfigureAwait(false) is not { } step)
        {
            return await RefusalAsync(playerId, cancellationToken).ConfigureAwait(false);
        }

        // The switches and the spent code in ONE conditional update: two requests carrying one code never both pass.
        await using var update = dataSource.CreateCommand(
            """
            UPDATE identity.player_totp
               SET login_action = $3, withdraw = $4, withdraw_safe = $5, last_step = $2
             WHERE player_id = $1
               AND confirmed_at IS NOT NULL
               AND (last_step IS NULL OR last_step < $2)
            RETURNING login_action, withdraw, withdraw_safe
            """);
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = step });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)loginAsk });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = withdraw });
        update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Boolean, Value = withdrawSafe });
        return await StateOfAsync(update, cancellationToken).ConfigureAwait(false) is { } state
            ? new TotpChange(TotpChangeFate.Done, state)
            : new TotpChange(TotpChangeFate.WrongCode, null);
    }

    /// <summary>
    /// Whether <paramref name="code"/> is this moment's for the registered authenticator, SPENT if it is — the second factor of a password
    /// sign-in (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.11). False when the portal has no key, none is registered, the code is wrong, or it
    /// was spent already: the login then owes a code still, and nothing about the account is told apart.
    /// </summary>
    public async Task<bool> SpendLoginCodeAsync(long playerId, string? code, CancellationToken cancellationToken)
    {
        if (await StepAsync(playerId, code, cancellationToken).ConfigureAwait(false) is not { } step)
        {
            return false;
        }

        // The spend IS the work here: one conditional update, so one code admits one sign-in.
        await using var spend = dataSource.CreateCommand(
            """
            UPDATE identity.player_totp
               SET last_step = $2
             WHERE player_id = $1
               AND confirmed_at IS NOT NULL
               AND (last_step IS NULL OR last_step < $2)
            RETURNING player_id
            """);
        spend.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        spend.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = step });
        return await spend.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is long;
    }

    /// <summary>
    /// The step <paramref name="code"/> matches the REGISTERED authenticator at, or null — the portal has no key, none is registered, or
    /// the code is not one of this moment's. Nothing is written: the caller SPENDS the step in the one statement that does its work,
    /// whose WHERE demands a step past the last taken.
    /// </summary>
    private async Task<long?> StepAsync(long playerId, string? code, CancellationToken cancellationToken) =>
        protector is not null
        && await SecretAsync(playerId, confirmed: true, cancellationToken).ConfigureAwait(false) is { } stored
            // A registered row's secret cannot change under a caller: QrAsync writes only over a PENDING row, and an unbind deletes the
            // row outright, which the "confirmed_at IS NOT NULL" of each statement below then finds gone.
            ? Totp.Match(stored.Secret, code, time.GetUtcNow())
            : null;

    /// <summary>Why a change came back empty: the key, no authenticator, or the code itself. Asked only after one did.</summary>
    private async Task<TotpChange> RefusalAsync(long playerId, CancellationToken cancellationToken)
    {
        if (protector is null)
        {
            return new TotpChange(TotpChangeFate.Closed, null);
        }

        return new TotpChange(
            await ReadAsync(playerId, cancellationToken).ConfigureAwait(false) is null ? TotpChangeFate.NotRegistered : TotpChangeFate.WrongCode,
            null);
    }

    /// <summary>
    /// The stored secret of the pending row or of the registered one — both the sealed bytes as the row holds them and the secret they
    /// open to; null when there is no such row. The sealed bytes go back into the WHERE of the statement that acts on what was read
    /// (<see cref="RegisterAsync"/>), so the row cannot have become another secret in between.
    /// </summary>
    private async Task<(byte[] Sealed, byte[] Secret)?> SecretAsync(long playerId, bool confirmed, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            confirmed
                ? "SELECT secret FROM identity.player_totp WHERE player_id = $1 AND confirmed_at IS NOT NULL"
                : "SELECT secret FROM identity.player_totp WHERE player_id = $1 AND confirmed_at IS NULL");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is byte[] stored
            ? (stored, protector!.Open(stored))
            : null;
    }

    /// <summary>The switches a statement returned, or null when it changed no row.</summary>
    private static async Task<OtpState?> StateOfAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new OtpState((OtpLoginAsk)reader.GetInt16(0), reader.GetBoolean(1), reader.GetBoolean(2))
            : null;
    }
}
