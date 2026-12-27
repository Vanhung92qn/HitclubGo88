using System.Data;
using System.Globalization;
using System.Net;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.Infrastructure.Ledger;
using PasswordVerificationResult = Microsoft.AspNetCore.Identity.PasswordVerificationResult;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// <see cref="IIdentityService"/> on PostgreSQL (schema identity, V003_identity.sql). Every time comes from the injected
/// <see cref="TimeProvider"/>, so expiry is testable and never mixes the database's clock with this one.
/// </summary>
public sealed partial class PostgresIdentityService(
    NpgsqlDataSource dataSource,
    PostgresLedger ledger,
    PasswordHashing passwords,
    SignInThrottle throttle,
    IdentityOptions options,
    IClusterBus bus,
    TimeProvider time,
    ILogger<PostgresIdentityService> logger,
    BusinessCalendar? calendar = null) : IIdentityService
{
    /// <summary>The zone a lock's time is told in (IdentityMessages.LockedUntil): the business calendar's, the one place it is declared.</summary>
    private readonly BusinessCalendar _calendar = calendar ?? BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private const short HumanKind = 1;
    private const short BotKind = 2;

    /// <summary>The crowd (P7c, V019): a pool that bets for the crowd of a side, or an identity that lends a shown share its name.</summary>
    private const short CrowdKind = 3;
    private const short RevokedBySignOut = 1;
    private const short RevokedByRefreshTokenReuse = 2;
    private const int MaxDeviceIdLength = 200;
    private const int MaxUserAgentLength = 500;

    /// <summary>
    /// A new player id and invite code per attempt. Only a collision of one or the other starts another: an invite code
    /// already taken, or an id whose sign-up key is already used (the id sequence fell behind the ids in use).
    /// </summary>
    private const int SignupAttempts = 3;

    /// <summary>Attempts with the SAME key when the ledger could not answer (unknown or unavailable).</summary>
    private const int LedgerAttempts = 3;

    /// <summary>
    /// A sign-in's openings: the first, and one more after the stored hash changed under it — a reset, or another sign-in's
    /// rehash of the same password — read and verified again. Changed again, it answers busy (review P4.6 round 10).
    /// </summary>
    private const int SignInAttempts = 2;

    /// <summary>
    /// The password hash every crowd identity carries: of a random secret thrown away at once, computed once per service —
    /// one hash for thousands of identities instead of a slow hash each. Nobody can sign in with it (the secret is gone, and
    /// a sign-in only looks for kind 1).
    /// </summary>
    private readonly Lazy<string> _crowdPasswordHash = new(() => passwords.Hash(Credentials.NewSecret(Credentials.SignaturePrefix)));

    public async Task<IdentityResult<SignedIn>> SignUpAsync(SignupRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var username = IdentityRules.NormalizeName(request.Username ?? "");
        var displayName = IdentityRules.NormalizeName(request.DisplayName ?? "");
        if (!IdentityRules.IsValidUsername(username))
        {
            return Fail<SignedIn>(IdentityFailure.InvalidUsername, IdentityMessages.InvalidUsername);
        }

        if (!IdentityRules.IsValidDisplayName(displayName))
        {
            return Fail<SignedIn>(IdentityFailure.InvalidDisplayName, IdentityMessages.InvalidDisplayName);
        }

        if (displayName == username)
        {
            return Fail<SignedIn>(IdentityFailure.DisplayNameSameAsUsername, IdentityMessages.DisplayNameSameAsUsername);
        }

        if (PasswordError<SignedIn>(request.Password) is { } passwordError)
        {
            return passwordError;
        }

        // BEFORE the id is taken: a referrer found here committed before, so its id is smaller than the one taken next
        // (ck_player_referrer_is_older) — as long as the sequence hands ids out in order across connections, which needs
        // CACHE 1 (pinned by IdentitySchemaTests). Taken the other way round, a referrer signing up in between is refused.
        var referrerId = await FindReferrerAsync(request.InviteCode, cancellationToken).ConfigureAwait(false);
        // Hashed before any transaction opens: ~tens of milliseconds of CPU must not hold a connection or a lock.
        var passwordHash = passwords.Hash(request.Password);

        for (var attempt = 1; ; attempt++)
        {
            var player = new NewPlayer(
                await NextPlayerIdAsync(cancellationToken).ConfigureAwait(false),
                HumanKind,
                username,
                displayName,
                passwordHash,
                Credentials.NewInviteCode(),
                referrerId,
                request.Client.Ip);
            try
            {
                if (!await CreatePlayerAsync(player, options.SignupGrant, cancellationToken).ConfigureAwait(false))
                {
                    return Fail<SignedIn>(IdentityFailure.Busy, IdentityMessages.Busy);
                }
            }
            catch (SignupConflictException conflict) when (conflict.Conflict == SignupConflict.Username)
            {
                return Fail<SignedIn>(IdentityFailure.UsernameTaken, IdentityMessages.UsernameTaken);
            }
            catch (SignupConflictException conflict) when (conflict.Conflict == SignupConflict.DisplayName)
            {
                return Fail<SignedIn>(IdentityFailure.DisplayNameTaken, IdentityMessages.DisplayNameTaken);
            }
            catch (Exception ex) when (ex is IdempotencyConflictException { Key: var conflicted } && conflicted == SignupKey(player.Id)
                                       || ex is SignupConflictException { Conflict: SignupConflict.InviteCode or SignupConflict.PlayerId })
            {
                // About this id or this code, not about the request: a new id and a new code are a new try.
                if (ex is not SignupConflictException { Conflict: SignupConflict.InviteCode })
                {
                    // The id sequence is behind the ids in use: the id has a sign-up key, or a row, or a referrer younger
                    // than it. Never "already applied": that would sign this registrant into the player who has the id.
                    Log.PlayerIdReused(logger, player.Id, ex);
                }

                if (attempt == SignupAttempts)
                {
                    Log.SignupGaveUp(logger, attempt, ex);
                    return Fail<SignedIn>(IdentityFailure.Busy, IdentityMessages.Busy);
                }

                continue;
            }

            // A new player has no other login to replace, is active, and has the hash just stored: created so a moment ago.
            var opened = await CreateLoginAsync(player.Id, passwordHash, renewedHash: null, request.Client, cancellationToken)
                .ConfigureAwait(false);
            if (opened.Outcome != Opening.Opened)
            {
                throw new InvalidOperationException($"Player {player.Id} changed ({opened.Outcome}) before its first login was created.");
            }

            var tokens = opened.Tokens!;
            Log.SignedUp(logger, player.Id, referrerId);
            return IdentityResult.Ok(new SignedIn(player.Id, username, displayName, tokens));
        }
    }

    public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, CancellationToken cancellationToken) =>
        ProvisionMachineAsync(BotKind, username, displayName, options.SignupGrant, cancellationToken);

    /// <summary>
    /// A bot as <see cref="ProvisionBotAsync(string, string, CancellationToken)"/> makes one, funded with
    /// <paramref name="grant"/> instead of the sign-up grant — the card-game bots' reserve, whose wallets must not all hold
    /// the same sum (docs/THIET-KE-BOT-GAME-BAI.md §4.4). The same one ledger transaction, key and postings; the grant is
    /// part of the key's intent. Not on <see cref="IIdentityService"/>: only the worker's create-bots runs it.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The grant is not between 1 and <see cref="IdentityOptions.MaxSignupGrant"/>: nothing is written.</exception>
    public Task<IdentityResult<long>> ProvisionBotAsync(string username, string displayName, long grant, CancellationToken cancellationToken) =>
        ProvisionMachineAsync(BotKind, username, displayName, grant, cancellationToken);

    /// <summary>
    /// Creates a crowd POOL (P7c): a player of kind 3 that bets real money for the crowd of one side of a game — its ledger
    /// accounts, the sign-up grant (the operator's starting balance) and a login, exactly as a bot gets, out of the referral tree.
    /// Not on <see cref="IIdentityService"/>, which no host serves it through: only the worker's create-crowd-pools runs it.
    /// </summary>
    public Task<IdentityResult<long>> ProvisionCrowdPoolAsync(string username, string displayName, CancellationToken cancellationToken) =>
        ProvisionMachineAsync(CrowdKind, username, displayName, options.SignupGrant, cancellationToken);

    /// <summary>
    /// Creates a crowd IDENTITY (P7c): a player of kind 3 whose name the display lends to the shares a pool chunk is shown as.
    /// It never bets, never signs in and holds nothing (owner, 2026-10-13, Q4): the player row alone — no ledger account, no
    /// grant, no login — with the one throwaway password hash all identities share, out of the referral tree. Not on
    /// <see cref="IIdentityService"/>, which no host serves it through: only the worker's create-crowd runs it.
    /// </summary>
    public async Task<IdentityResult<long>> ProvisionCrowdIdentityAsync(string username, string displayName, CancellationToken cancellationToken)
    {
        var name = IdentityRules.NormalizeName(username ?? "");
        var display = IdentityRules.NormalizeName(displayName ?? "");
        if (!IdentityRules.IsValidUsername(name))
        {
            return Fail<long>(IdentityFailure.InvalidUsername, IdentityMessages.InvalidUsername);
        }

        if (!IdentityRules.IsValidDisplayName(display))
        {
            return Fail<long>(IdentityFailure.InvalidDisplayName, IdentityMessages.InvalidDisplayName);
        }

        if (display == name)
        {
            return Fail<long>(IdentityFailure.DisplayNameSameAsUsername, IdentityMessages.DisplayNameSameAsUsername);
        }

        for (var attempt = 1; ; attempt++)
        {
            var id = await NextPlayerIdAsync(cancellationToken).ConfigureAwait(false);
            await using var insert = dataSource.CreateCommand(
                """
                INSERT INTO identity.player
                       (id, kind, username, display_name, password_hash, invite_code, referrer_id, referral_path, created_ip)
                VALUES ($1, $2, $3, $4, $5, $6, NULL, text2ltree($1::text), NULL)
                """);
            insert.Parameters.Add(Bigint(id));
            insert.Parameters.Add(Smallint(CrowdKind));
            insert.Parameters.Add(Text(name));
            insert.Parameters.Add(Text(display));
            insert.Parameters.Add(Text(_crowdPasswordHash.Value));
            insert.Parameters.Add(Text(Credentials.NewInviteCode()));
            try
            {
                if (await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                {
                    throw new InvalidOperationException($"Inserting crowd identity {id} wrote no row.");
                }

                return IdentityResult.Ok(id);
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.CheckViolation
                                               && ConflictOf(ex.ConstraintName) is { } conflict)
            {
                switch (conflict)
                {
                    case SignupConflict.Username:
                        return Fail<long>(IdentityFailure.UsernameTaken, IdentityMessages.UsernameTaken);
                    case SignupConflict.DisplayName:
                        return Fail<long>(IdentityFailure.DisplayNameTaken, IdentityMessages.DisplayNameTaken);
                    default:
                        // An invite code or a player id met an older one: draw again, as a sign-up does.
                        if (attempt == SignupAttempts)
                        {
                            Log.SignupGaveUp(logger, attempt, ex);
                            return Fail<long>(IdentityFailure.Busy, IdentityMessages.Busy);
                        }

                        break;
                }
            }
        }
    }

    private async Task<IdentityResult<long>> ProvisionMachineAsync(short kind, string username, string displayName, long grant, CancellationToken cancellationToken)
    {
        // Before anything is drawn or written: coin_issuance must stay a JavaScript-safe integer (IdentityOptions).
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(grant);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(grant, IdentityOptions.MaxSignupGrant);

        var name = IdentityRules.NormalizeName(username ?? "");
        var display = IdentityRules.NormalizeName(displayName ?? "");
        if (!IdentityRules.IsValidUsername(name))
        {
            return Fail<long>(IdentityFailure.InvalidUsername, IdentityMessages.InvalidUsername);
        }

        if (!IdentityRules.IsValidDisplayName(display))
        {
            return Fail<long>(IdentityFailure.InvalidDisplayName, IdentityMessages.InvalidDisplayName);
        }

        if (display == name)
        {
            return Fail<long>(IdentityFailure.DisplayNameSameAsUsername, IdentityMessages.DisplayNameSameAsUsername);
        }

        // A bot never signs in with a password: a random throwaway secret, hashed, stands in for one. It gets the same
        // player + accounts + grant as a sign-up (kind = 2, the explicit bot label; kind = 3 for a crowd pool), but no referrer
        // — a bot is out of the referral tree — and no password path. A login is opened so its bets pass the live-session
        // check like a player's.
        var passwordHash = passwords.Hash(Credentials.NewSecret(Credentials.SignaturePrefix));
        var client = new ClientInfo(DeviceId: null, PlatformId: null, Ip: null, UserAgent: kind == BotKind ? "bot" : "crowd");

        for (var attempt = 1; ; attempt++)
        {
            var bot = new NewPlayer(
                await NextPlayerIdAsync(cancellationToken).ConfigureAwait(false),
                kind,
                name,
                display,
                passwordHash,
                Credentials.NewInviteCode(),
                ReferrerId: null,
                Ip: null);
            try
            {
                if (!await CreatePlayerAsync(bot, grant, cancellationToken).ConfigureAwait(false))
                {
                    return Fail<long>(IdentityFailure.Busy, IdentityMessages.Busy);
                }
            }
            catch (SignupConflictException conflict) when (conflict.Conflict == SignupConflict.Username)
            {
                return Fail<long>(IdentityFailure.UsernameTaken, IdentityMessages.UsernameTaken);
            }
            catch (SignupConflictException conflict) when (conflict.Conflict == SignupConflict.DisplayName)
            {
                return Fail<long>(IdentityFailure.DisplayNameTaken, IdentityMessages.DisplayNameTaken);
            }
            catch (Exception ex) when (ex is IdempotencyConflictException { Key: var conflicted } && conflicted == SignupKey(bot.Id)
                                       || ex is SignupConflictException { Conflict: SignupConflict.InviteCode or SignupConflict.PlayerId })
            {
                if (ex is not SignupConflictException { Conflict: SignupConflict.InviteCode })
                {
                    Log.PlayerIdReused(logger, bot.Id, ex);
                }

                if (attempt == SignupAttempts)
                {
                    Log.SignupGaveUp(logger, attempt, ex);
                    return Fail<long>(IdentityFailure.Busy, IdentityMessages.Busy);
                }

                continue;
            }

            var opened = await CreateLoginAsync(bot.Id, passwordHash, renewedHash: null, client, cancellationToken).ConfigureAwait(false);
            if (opened.Outcome != Opening.Opened)
            {
                throw new InvalidOperationException($"Bot {bot.Id} changed ({opened.Outcome}) before its login was created.");
            }

            Log.SignedUp(logger, bot.Id, null);
            return IdentityResult.Ok(bot.Id);
        }
    }

    public Task<IdentityResult<SignedIn>> SignInAsync(
        string username,
        string password,
        ClientInfo client,
        CancellationToken cancellationToken) =>
        SignInAsync(username, password, client, null, cancellationToken);

    public async Task<IdentityResult<SignedIn>> SignInAsync(
        string username,
        string password,
        ClientInfo client,
        LoginOtpGate? otp,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        var name = IdentityRules.NormalizeName(username ?? "");
        password ??= "";
        if (!IdentityRules.IsValidUsername(name) || password.Length > IdentityRules.PasswordMaxLength)
        {
            // Cannot exist, and the format rules are public: answering at once reveals no account. No hash here — it
            // would only be CPU an attacker spends for free (review round 1). A well-formed unknown name gets the decoy.
            return Fail<SignedIn>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCredentials);
        }

        var player = await FindHumanAsync(name, cancellationToken).ConfigureAwait(false);
        if (player is null)
        {
            // No account: nothing to guess, so nothing counted (SignInThrottle).
            passwords.VerifyDecoy(password);
            return Fail<SignedIn>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCredentials);
        }

        // Counted before the hash, and kept unless the password is right: guesses sent together are counted together.
        if (!throttle.TryBegin(player.Id))
        {
            return Fail<SignedIn>(IdentityFailure.Throttled, IdentityMessages.Throttled);
        }

        var verdict = passwords.Verify(player.PasswordHash, password);
        if (verdict == PasswordVerificationResult.Failed)
        {
            return Fail<SignedIn>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCredentials);
        }

        throttle.Succeeded(player.Id);

        // The second factor, between the right password and the first write: a sign-in that still owes a code opens no login, so it
        // replaces none either — the page the player is already signed in on elsewhere keeps working while it fetches the six digits.
        // The password came first on purpose: whether an account carries an authenticator is told to whoever holds its password.
        if (otp is not null && await otp(player.Id, cancellationToken).ConfigureAwait(false) is { } owed)
        {
            return Fail<SignedIn>(owed.Failure, owed.Message);
        }

        var verifiedHash = player.PasswordHash;
        LoginOpening opened;
        for (var attempt = 1; ; attempt++)
        {
            // The password and the status are judged again under the player's row lock (CreateLoginAsync): what was read
            // before the hash (~66 ms, twice with a rehash) may be stale by the time the login opens — a lock committed in
            // between opened a login every predicate read as locked (review P4.6 round 8), a password reset one on the old
            // password (round 10). The renewed hash is computed out here, outside the lock, and written under it.
            var renewedHash = verdict == PasswordVerificationResult.SuccessRehashNeeded ? passwords.Hash(password) : null;
            opened = await CreateLoginAsync(player.Id, verifiedHash, renewedHash, client, cancellationToken, judgeMaintenance: true)
                .ConfigureAwait(false);
            if (opened.Outcome != Opening.PasswordChanged || attempt == SignInAttempts)
            {
                break;
            }

            // The stored hash changed since it was verified — a reset, or another sign-in's rehash of the same password: read
            // and check again, once. A flat "wrong password" turned away a right one renewed by a sign-in in another tab.
            if (await FindHumanAsync(name, cancellationToken).ConfigureAwait(false) is not { } again
                || (verdict = passwords.Verify(again.PasswordHash, password)) == PasswordVerificationResult.Failed)
            {
                return Fail<SignedIn>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCredentials);
            }

            verifiedHash = again.PasswordHash;
        }

        if (opened.Outcome == Opening.NotActive)
        {
            // Only after the password, and the current one: whether an account is locked is not told to someone who does not
            // hold it. Until when, when the lock has a time (V541).
            return Fail<SignedIn>(IdentityFailure.Locked, LockedWords(opened.LockedUntil));
        }

        if (opened.Outcome == Opening.Maintenance)
        {
            // Only after the password too: whether the site is closed to an account is told to whoever holds it. Until when (V561).
            return Fail<SignedIn>(IdentityFailure.Maintenance, IdentityMessages.MaintenanceUntil(opened.MaintenanceEnds!.Value, _calendar));
        }

        if (opened.Outcome != Opening.Opened)
        {
            // Changed again while this sign-in ran: nothing is judged on credentials that keep moving. Any outcome but an
            // opened login refuses — none goes on with no credentials (review P4.6 round 11: a switch that let an outcome
            // it did not name fall through answered success with none, which only the endpoint's catch turned into a toast).
            Log.SignInBusy(logger, player.Id);
            return Fail<SignedIn>(IdentityFailure.Busy, IdentityMessages.Busy);
        }

        var tokens = opened.Tokens!;
        var replaced = opened.Replaced;
        if (replaced.Length > 0)
        {
            // After COMMIT: the game hosts kick the sockets of the logins this one replaced (§4.5.3).
            bus.Publish(new LoginsEnded(replaced, LoginEnd.Replaced));
        }

        return IdentityResult.Ok(new SignedIn(player.Id, name, player.DisplayName, tokens) { AvatarId = player.AvatarId });
    }

    public async Task<IdentityResult<SignedIn>> ResumeAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(refreshToken, Credentials.RefreshPrefix))
        {
            return Fail<SignedIn>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        // FOR UPDATE OF the token: two exchanges of one token (two tabs loading at once) run one after the other, so
        // the second sees the first's used_at.
        RefreshTokenRow? row;
        await using (var select = new NpgsqlCommand(RefreshTokenRowSql + " FOR UPDATE OF rt", connection, transaction))
        {
            AddRefreshTokenRowParameters(select, refreshToken, now);
            row = await ReadRefreshTokenRowAsync(select, cancellationToken).ConfigureAwait(false);
        }

        // A locked player is told so, the login live or not: it is the reason a new sign-in would not help either.
        if (row?.End == LoginEnd.Locked)
        {
            return Fail<SignedIn>(
                IdentityFailure.Locked, LockedWords(await LockedUntilAsync(connection, transaction, row.PlayerId, cancellationToken).ConfigureAwait(false)));
        }

        if (row is null || row.End != LoginEnd.None)
        {
            return Fail<SignedIn>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        if (row.UsedAt is { } usedAt && now - usedAt > LoginPolicy.RefreshTokenReuseGrace)
        {
            // Exchanged long ago, presented again: whoever holds a copy of this token is not the tab that rotated it.
            await RevokeAsync(connection, transaction, row.LoginId, RevokedByRefreshTokenReuse, now, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            bus.Publish(new LoginsEnded([row.LoginId], LoginEnd.RefreshTokenReplayed));
            Log.RefreshTokenReplayed(logger, row.LoginId, row.PlayerId);
            return Fail<SignedIn>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var tokens = NewTokens(row.Handle);
        await using (var batch = new NpgsqlBatch(connection, transaction))
        {
            if (row.UsedAt is null)
            {
                batch.BatchCommands.Add(Command(
                    "UPDATE identity.refresh_token SET used_at = $2 WHERE hash = $1",
                    Bytes(Credentials.Hash(refreshToken)),
                    Time(now)));
            }

            AddIssueCommands(batch, row.LoginId, tokens, now, includeRefreshToken: true);
            batch.BatchCommands.Add(Command(
                "UPDATE identity.login SET last_used_at = $2 WHERE id = $1",
                Bigint(row.LoginId),
                Time(now)));
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return IdentityResult.Ok(new SignedIn(row.PlayerId, row.Username, row.DisplayName, tokens) { AvatarId = row.AvatarId });
    }

    public async Task<IdentityResult<string>> RefreshAccessTokenAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(refreshToken, Credentials.RefreshPrefix))
        {
            return Fail<string>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var now = time.GetUtcNow();
        RefreshTokenRow? row;
        await using (var select = dataSource.CreateCommand(RefreshTokenRowSql))
        {
            AddRefreshTokenRowParameters(select, refreshToken, now);
            row = await ReadRefreshTokenRowAsync(select, cancellationToken).ConfigureAwait(false);
        }

        // An exchanged token is accepted here on purpose: a tab keeps using the one it holds in memory after another
        // tab rotated the stored one (LobbyViewController.ts:842 reads storage; GameHTTPNetwork.ts:354 reads memory).
        if (row is null || row.End != LoginEnd.None)
        {
            return Fail<string>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var accessToken = Credentials.NewSecret(Credentials.AccessPrefix);
        await using (var issue = dataSource.CreateCommand(
            """
            WITH issued AS (
                INSERT INTO identity.access_token (hash, login_id, expires_at) VALUES ($1, $2, $3)
            )
            UPDATE identity.login SET last_used_at = $4 WHERE id = $2
            """))
        {
            issue.Parameters.Add(Bytes(Credentials.Hash(accessToken)));
            issue.Parameters.Add(Bigint(row.LoginId));
            issue.Parameters.Add(Time(now + LoginPolicy.AccessTokenLifetime));
            issue.Parameters.Add(Time(now));
            await issue.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return IdentityResult.Ok(accessToken);
    }

    public async Task<IdentityResult<VerifiedSession>> VerifySessionAsync(string sessionToken, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(sessionToken, Credentials.RefreshPrefix))
        {
            return Fail<VerifiedSession>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        // FOR SHARE OF the token: verifies of one session run side by side, but an exchange of it on the Sunwin path (ResumeAsync
        // takes it FOR UPDATE) waits for them, or they for it and then see its used_at — no signature on a token it spent.
        RefreshTokenRow? row;
        await using (var select = new NpgsqlCommand(RefreshTokenRowSql + " FOR SHARE OF rt", connection, transaction))
        {
            AddRefreshTokenRowParameters(select, sessionToken, now);
            row = await ReadRefreshTokenRowAsync(select, cancellationToken).ConfigureAwait(false);
        }

        // A locked player is told so, the login live or not, as ResumeAsync tells it.
        if (row?.End == LoginEnd.Locked)
        {
            return Fail<VerifiedSession>(
                IdentityFailure.Locked, LockedWords(await LockedUntilAsync(connection, transaction, row.PlayerId, cancellationToken).ConfigureAwait(false)));
        }

        // An exchanged token is no gen-B session (the gen-B wire never exchanges it): refused, and nothing revoked — the
        // exchange was the Sunwin path's, whose holder keeps the new token.
        if (row is null || row.End != LoginEnd.None || row.UsedAt is not null)
        {
            return Fail<VerifiedSession>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        var signature = Credentials.NewSecret(Credentials.SignaturePrefix);
        await using (var batch = new NpgsqlBatch(connection, transaction))
        {
            batch.BatchCommands.Add(SignatureCommand(row.LoginId, signature, now));
            batch.BatchCommands.Add(Command(
                "UPDATE identity.login SET last_used_at = $2 WHERE id = $1",
                Bigint(row.LoginId),
                Time(now)));
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return IdentityResult.Ok(
            new VerifiedSession(row.PlayerId, row.Username, row.DisplayName, sessionToken, signature, row.Handle) { AvatarId = row.AvatarId });
    }

    public async Task<Session?> AuthenticateSessionAsync(string sessionToken, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(sessionToken, Credentials.RefreshPrefix))
        {
            return null;
        }

        // VerifySessionAsync's checks: a live login, a token never exchanged.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT l.player_id, l.id, p.username, p.display_name, p.avatar_id
              FROM identity.refresh_token AS rt
              JOIN identity.login AS l ON l.id = rt.login_id
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE rt.hash = $1
               AND rt.used_at IS NULL
               AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        AddRefreshTokenRowParameters(command, sessionToken, time.GetUtcNow());
        return await ReadSessionAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task SignOutAsync(string? refreshToken, string? accessToken, CancellationToken cancellationToken)
    {
        var refreshHash = Credentials.IsSecret(refreshToken, Credentials.RefreshPrefix) ? Credentials.Hash(refreshToken!) : null;
        var accessHash = Credentials.IsSecret(accessToken, Credentials.AccessPrefix) ? Credentials.Hash(accessToken!) : null;
        if (refreshHash is null && accessHash is null)
        {
            return;
        }

        await using var revoke = dataSource.CreateCommand(
            """
            UPDATE identity.login AS l
               SET revoked_at = $3, revoke_reason = $4
             WHERE l.revoked_at IS NULL
               AND (l.id = (SELECT rt.login_id FROM identity.refresh_token AS rt WHERE rt.hash = $1)
                    OR l.id = (SELECT a.login_id FROM identity.access_token AS a WHERE a.hash = $2))
            RETURNING l.id
            """);
        revoke.Parameters.Add(Bytes(refreshHash));
        revoke.Parameters.Add(Bytes(accessHash));
        revoke.Parameters.Add(Time(time.GetUtcNow()));
        revoke.Parameters.Add(Smallint(RevokedBySignOut));
        var ended = new List<long>();
        await using (var reader = await revoke.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                ended.Add(reader.GetInt64(0));
            }
        }

        if (ended.Count > 0)
        {
            // After the statement committed: the other tabs' sockets go back to logged out (§4.5.2).
            bus.Publish(new LoginsEnded(ended, LoginEnd.SignedOut));
        }
    }

    public async Task<IdentityResult<bool>> CheckUsernameAsync(string username, CancellationToken cancellationToken)
    {
        var name = IdentityRules.NormalizeName(username ?? "");
        if (!IdentityRules.IsValidUsername(name))
        {
            return Fail<bool>(IdentityFailure.InvalidUsername, IdentityMessages.InvalidUsername);
        }

        await using var command = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM identity.player WHERE username = $1)");
        command.Parameters.Add(Text(name));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!
            ? Fail<bool>(IdentityFailure.UsernameTaken, IdentityMessages.UsernameTaken)
            : IdentityResult.Ok(true);
    }

    public async Task<Session?> AuthenticateAccessTokenAsync(string accessToken, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(accessToken, Credentials.AccessPrefix))
        {
            return null;
        }

        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT l.player_id, l.id, p.username, p.display_name, p.avatar_id
              FROM identity.access_token AS a
              JOIN identity.login AS l ON l.id = a.login_id
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE a.hash = $1
               AND a.expires_at > $2
               AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        command.Parameters.Add(Bytes(Credentials.Hash(accessToken)));
        AddClock(command, now);
        return await ReadSessionAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Session?> AuthenticateSocketAsync(string signature, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(signature, Credentials.SignaturePrefix))
        {
            return null;
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT l.player_id, l.id, p.username, p.display_name, p.avatar_id, pl.phone, pe.email
              FROM identity.socket_signature AS s
              JOIN identity.login AS l ON l.id = s.login_id
              JOIN identity.player AS p ON p.id = l.player_id
              LEFT JOIN identity.phone_link AS pl ON pl.player_id = p.id
              LEFT JOIN identity.player_email AS pe ON pe.player_id = p.id
             WHERE s.hash = $1
               AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        command.Parameters.Add(Bytes(Credentials.Hash(signature)));
        AddClock(command, time.GetUtcNow());
        return await ReadSessionAsync(command, cancellationToken).ConfigureAwait(false);
    }

    public async Task<LoginEnd> WhyLoginEndedAsync(string signature, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(signature, Credentials.SignaturePrefix))
        {
            return LoginEnd.Unknown;
        }

        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {LoginStateSql.EndOf("$2", "$3")}
              FROM identity.socket_signature AS s
              JOIN identity.login AS l ON l.id = s.login_id
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE s.hash = $1
            """);
        command.Parameters.Add(Bytes(Credentials.Hash(signature)));
        AddClock(command, time.GetUtcNow());
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is short code
            ? LoginStateSql.Read(code)
            : LoginEnd.Unknown;
    }

    public async Task<IReadOnlyDictionary<long, LoginEnd>> CheckLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(loginIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(loginIds.Count, LoginPolicy.CheckBatch);

        var states = loginIds.Distinct().ToDictionary(id => id, _ => LoginEnd.Unknown);
        if (states.Count == 0)
        {
            return states;
        }

        // By primary key (l.id = ANY): a login not found has been deleted, long after it ended, and stays Unknown.
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT l.id, {LoginStateSql.EndOf("$2", "$3")}
              FROM identity.login AS l
              JOIN identity.player AS p ON p.id = l.player_id
             WHERE l.id = ANY($1)
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = states.Keys.ToArray() });
        AddClock(command, time.GetUtcNow());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            states[reader.GetInt64(0)] = LoginStateSql.Read(reader.GetInt16(1));
        }

        return states;
    }

    public async Task<int> TouchLoginsAsync(IReadOnlyCollection<long> loginIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(loginIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(loginIds.Count, LoginPolicy.CheckBatch);
        if (loginIds.Count == 0)
        {
            return 0;
        }

        // Live only, by the one predicate: a login that went idle between the sweep's check and this must not come back.
        var now = time.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            $"""
            UPDATE identity.login AS l
               SET last_used_at = $2
              FROM identity.player AS p
             WHERE p.id = l.player_id
               AND l.id = ANY($1)
               AND l.last_used_at < $4
               AND {LoginStateSql.IsLive("$2", "$3")}
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = loginIds.Distinct().ToArray() });
        AddClock(command, now);
        command.Parameters.Add(Time(now - LoginPolicy.UseRecordedEvery));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsAccessTokenOfLoginAsync(string accessToken, long loginId, CancellationToken cancellationToken)
    {
        if (!Credentials.IsSecret(accessToken, Credentials.AccessPrefix))
        {
            return false;
        }

        await using var command = dataSource.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM identity.access_token AS a WHERE a.hash = $1 AND a.login_id = $2)");
        command.Parameters.Add(Bytes(Credentials.Hash(accessToken)));
        command.Parameters.Add(Bigint(loginId));
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
    }

    public async Task<string?> IssueAccessTokenAsync(long loginId, CancellationToken cancellationToken)
    {
        // One statement: the login live (the one predicate) is what inserts the token, and only an inserted token touches it.
        var now = time.GetUtcNow();
        var accessToken = Credentials.NewSecret(Credentials.AccessPrefix);
        await using var issue = dataSource.CreateCommand(
            $"""
            WITH live AS (
                SELECT l.id
                  FROM identity.login AS l
                  JOIN identity.player AS p ON p.id = l.player_id
                 WHERE l.id = $3
                   AND {LoginStateSql.IsLive("$1", "$2")}
            ), issued AS (
                INSERT INTO identity.access_token (hash, login_id, expires_at)
                SELECT $4, live.id, $5 FROM live
                RETURNING login_id
            )
            UPDATE identity.login SET last_used_at = $1 WHERE id IN (SELECT login_id FROM issued)
            RETURNING id
            """);
        AddClock(issue, now);
        issue.Parameters.Add(Bigint(loginId));
        issue.Parameters.Add(Bytes(Credentials.Hash(accessToken)));
        issue.Parameters.Add(Time(now + LoginPolicy.AccessTokenLifetime));
        return await issue.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null ? null : accessToken;
    }

    public async Task<bool> IsKnownHandleAsync(string handle, CancellationToken cancellationToken)
    {
        if (!Credentials.IsHandle(handle))
        {
            return false;
        }

        // Whatever the login's state: deciding is the LogIn's, which can say why (§4.5.6).
        await using var command = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM identity.login WHERE handle = $1)");
        command.Parameters.Add(Text(handle));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// The player, its two ledger accounts and its grant, in ONE ledger transaction (key <c>signup:&lt;id&gt;</c>, the grant
    /// part of its intent). Returns false when the ledger could not answer after retries — the sign-up may or may not have
    /// happened; the player is told to try again, and a second try of the same name then reports it taken.
    /// </summary>
    private async Task<bool> CreatePlayerAsync(NewPlayer player, long grant, CancellationToken cancellationToken)
    {
        var key = SignupKey(player.Id);
        var reference = new LedgerReference(LedgerReferenceKind.Player, player.Id);
        var intent = SignupIntent(player, grant);

        async Task<IEnumerable<Posting>> WorkAsync(LedgerTransactionContext context, CancellationToken ct)
        {
            await using (var insert = context.CreateCommand(
                """
                INSERT INTO identity.player
                       (id, kind, username, display_name, password_hash, invite_code, referrer_id, referral_path, created_ip)
                SELECT $1, $2, $3, $4, $5, $6, $7,
                       coalesce((SELECT r.referral_path FROM identity.player AS r WHERE r.id = $7), ''::ltree)
                           || text2ltree($1::text),
                       $8
                """))
            {
                insert.Parameters.Add(Bigint(player.Id));
                insert.Parameters.Add(Smallint(player.Kind));
                insert.Parameters.Add(Text(player.Username));
                insert.Parameters.Add(Text(player.DisplayName));
                insert.Parameters.Add(Text(player.PasswordHash));
                insert.Parameters.Add(Text(player.InviteCode));
                insert.Parameters.Add(Bigint(player.ReferrerId));
                insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Inet, Value = (object?)player.Ip ?? DBNull.Value });
                int inserted;
                try
                {
                    inserted = await insert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
                catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.CheckViolation
                                                   && ConflictOf(ex.ConstraintName) is { } conflict)
                {
                    // Rolls the whole transaction back: claim, player, accounts. Any other error keeps its own type.
                    throw new SignupConflictException(conflict, ex);
                }

                if (inserted != 1)
                {
                    // A grant must never commit without its player (a rule or trigger that swallowed the row).
                    throw new InvalidOperationException($"Inserting player {player.Id} wrote {inserted} rows.");
                }
            }

            var main = await context.EnsureAccountAsync(AccountKind.PlayerMain, player.Id, ct).ConfigureAwait(false);
            await context.EnsureAccountAsync(AccountKind.PlayerSafe, player.Id, ct).ConfigureAwait(false);
            var issuance = await context.EnsureAccountAsync(AccountKind.CoinIssuance, null, ct).ConfigureAwait(false);
            return [new Posting(issuance, -grant), new Posting(main, grant)];
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await ledger.PostWithinAsync(key, TransactionKind.CoinIssue, reference, intent, WorkAsync, cancellationToken)
                    .ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException { Key: var unknown } && unknown == key
                                       || ex is LedgerUnavailableException { Key: var unavailable } && unavailable == key)
            {
                // Same key: if an earlier attempt committed, this one finds it applied and the work does not run again.
                Log.SignupLedgerRetry(logger, player.Id, attempt, ex);
                if (attempt == LedgerAttempts)
                {
                    return false;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), time, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The new login with its first credentials, and the end of every other login of the player (reason 3, replaced):
    /// ONE transaction (docs/THIET-KE-P4.md §4.5.1). The player row is locked first, so two sign-ins of one player run one
    /// after the other; uq_login_one_live (V005) is the last net. Under that lock the credentials the sign-in judged are
    /// judged again, the hash first — <see cref="Opening.PasswordChanged"/> unless the stored hash is still
    /// <paramref name="verifiedHash"/> (a reset since: the old password opened a login; review P4.6 round 10) — then the
    /// status by the predicates' rule — <see cref="Opening.NotActive"/> (a lock since: a login every predicate read as
    /// locked; round 8). The hash first: a locked account is told so only to whoever holds its current password.
    /// <paramref name="renewedHash"/>, a rehash computed outside the lock, is written under it — never over a hash changed
    /// since (round 9). "No login opens on a password changed since" holds only for a password change (P8's reset and
    /// change of password, an operator's SQL) made in ONE READ COMMITTED transaction whose first statement locks the player
    /// row in a mode that conflicts with this FOR NO KEY UPDATE — an UPDATE of it, or FOR UPDATE / NO KEY UPDATE / SHARE, never
    /// FOR KEY SHARE — and only then revokes the player's logins: revoking first, or under FOR KEY SHARE, the revocation runs
    /// while a sign-in already past this lock opens its login, misses it, or deadlocks with it (review P4.6 round 11); under
    /// REPEATABLE READ or SERIALIZABLE it reads a snapshot taken before it waited, misses it, and commits (round 12).
    /// docs/THIET-KE-P4.md §4.5.5.
    /// <para>
    /// With <paramref name="judgeMaintenance"/> — a password sign-in, never a sign-up or a machine's first login — a maintenance window of the
    /// whole site running now by the database's clock, the player not on its pass list, opens nothing: <see cref="Opening.Maintenance"/>
    /// (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23). Read under the player's row lock, after the status: a window that begins while this
    /// sign-in runs is judged here or its login is revoked by the worker's next pass (MaintenanceWindowStore).
    /// </para>
    /// </summary>
    private async Task<LoginOpening> CreateLoginAsync(
        long playerId,
        string verifiedHash,
        string? renewedHash,
        ClientInfo client,
        CancellationToken cancellationToken,
        bool judgeMaintenance = false)
    {
        var now = time.GetUtcNow();
        var tokens = NewTokens(Credentials.NewHandle());
        var replaced = new List<long>();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);
        // NO KEY UPDATE: excludes another sign-in of this player, not the foreign-key checks of unrelated inserts.
        await using (var locking = new NpgsqlCommand(
                         "SELECT status, password_hash FROM identity.player WHERE id = $1 FOR NO KEY UPDATE", connection, transaction))
        {
            locking.Parameters.Add(Bigint(playerId));
            short status;
            string hash;
            await using (var reader = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException($"Player {playerId} does not exist: no login to create.");
                }

                status = reader.GetInt16(0);
                hash = reader.GetString(1);
            }

            // Either way rolled back with the transaction: nothing revoked, nothing created, nothing renewed.
            if (hash != verifiedHash)
            {
                return new LoginOpening(Opening.PasswordChanged, null, []);
            }

            if (!LoginStateSql.IsActive(status))
            {
                return new LoginOpening(
                    Opening.NotActive, null, [], await LockedUntilAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false));
            }
        }

        if (judgeMaintenance
            && await MaintenanceEndsAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false) is { } ends)
        {
            return new LoginOpening(Opening.Maintenance, null, [], MaintenanceEnds: ends);
        }

        if (renewedHash is not null)
        {
            await using var renew = new NpgsqlCommand("UPDATE identity.player SET password_hash = $2 WHERE id = $1", connection, transaction);
            renew.Parameters.Add(Bigint(playerId));
            renew.Parameters.Add(Text(renewedHash));
            await renew.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var batch = new NpgsqlBatch(connection, transaction))
        {
            // Every login not yet revoked, live or past its time: the index counts them all.
            batch.BatchCommands.Add(Command(
                "UPDATE identity.login SET revoked_at = $2, revoke_reason = $3 WHERE player_id = $1 AND revoked_at IS NULL RETURNING id",
                Bigint(playerId),
                Time(now),
                Smallint((short)LoginEnd.Replaced)));
            // One statement: the login and its first credentials exist together or not at all.
            batch.BatchCommands.Add(Command(
                """
                WITH login AS (
                    INSERT INTO identity.login
                           (player_id, handle, created_at, last_used_at, expires_at, device_id, platform_id, ip, user_agent)
                    VALUES ($1, $2, $3, $3, $4, $5, $6, $7, $8)
                    RETURNING id
                ),
                refresh AS (
                    INSERT INTO identity.refresh_token (hash, login_id, created_at) SELECT $9, id, $3 FROM login
                ),
                access AS (
                    INSERT INTO identity.access_token (hash, login_id, expires_at) SELECT $10, id, $11 FROM login
                ),
                signature AS (
                    INSERT INTO identity.socket_signature (hash, login_id, created_at) SELECT $12, id, $3 FROM login
                )
                SELECT id FROM login
                """,
                Bigint(playerId),
                Text(tokens.WsToken),
                Time(now),
                Time(now + LoginPolicy.LoginLifetime),
                Text(Truncate(client.DeviceId, MaxDeviceIdLength)),
                Smallint(client.PlatformId),
                new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Inet, Value = (object?)client.Ip ?? DBNull.Value },
                Text(Truncate(client.UserAgent, MaxUserAgentLength)),
                Bytes(Credentials.Hash(tokens.RefreshToken)),
                Bytes(Credentials.Hash(tokens.AccessToken)),
                Time(now + LoginPolicy.AccessTokenLifetime),
                Bytes(Credentials.Hash(tokens.Signature))));

            await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                replaced.Add(reader.GetInt64(0));
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        if (replaced.Count > 0)
        {
            Log.LoginsReplaced(logger, playerId, replaced.Count);
        }

        return new LoginOpening(Opening.Opened, tokens, [.. replaced]);
    }

    /// <summary>How a login's opening went (CreateLoginAsync).</summary>
    private enum Opening
    {
        Opened,
        NotActive,
        PasswordChanged,

        /// <summary>A maintenance of the whole site runs, and the player is not on its pass list (V561).</summary>
        Maintenance,
    }

    /// <param name="Tokens">The new login's credentials, when opened.</param>
    /// <param name="Replaced">The logins it replaced, when opened.</param>
    /// <param name="LockedUntil">When not active: the lock's time, or null — for good, closed, or a status no lock row explains.</param>
    /// <param name="MaintenanceEnds">When the site is in maintenance: when its window ends.</param>
    private readonly record struct LoginOpening(
        Opening Outcome, LoginTokens? Tokens, long[] Replaced, DateTimeOffset? LockedUntil = null, DateTimeOffset? MaintenanceEnds = null);

    /// <summary>
    /// When the maintenance window of the whole site running now ends, if one runs and the player is not on its pass list (V561
    /// game.maintenance_window, game.maintenance_pass); else null. The database's clock, as the worker's and the admin's: one clock judges a
    /// window. Not cancelled: a running window cancelled lets people in at once, the worker reopens nothing for the site. At most one row: two
    /// windows of the site never overlap (ex_maintenance_window_overlap).
    /// </summary>
    private static async Task<DateTimeOffset?> MaintenanceEndsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var read = new NpgsqlCommand(
            """
            SELECT w.ends_at
              FROM game.maintenance_window AS w
             WHERE w.game_id IS NULL
               AND w.cancelled_at IS NULL
               AND w.starts_at <= clock_timestamp()
               AND clock_timestamp() < w.ends_at
               AND NOT EXISTS (SELECT 1 FROM game.maintenance_pass AS mp WHERE mp.player_id = $1)
             ORDER BY w.ends_at DESC
             LIMIT 1
            """,
            connection,
            transaction);
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is DateTime ends
            ? new DateTimeOffset(DateTime.SpecifyKind(ends, DateTimeKind.Utc))
            : null;
    }

    /// <summary>
    /// Until when a locked player stays locked (V541 identity.player_restriction): the latest time of its locks in force — none for good,
    /// the account not closed (3) — or null: for good, closed, or a lock no row explains (made by hand, or by a release before V541). A time
    /// already past is not told (the worker lifts it within its period, by the database's clock as here): the words never name a time gone.
    /// </summary>
    private static async Task<DateTimeOffset?> LockedUntilAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, long playerId, CancellationToken cancellationToken)
    {
        await using var read = new NpgsqlCommand(
            """
            SELECT CASE WHEN p.status = 2
                         AND NOT EXISTS (SELECT 1 FROM identity.player_restriction AS r
                                          WHERE r.player_id = p.id AND r.what IN (1, 4) AND r.lifted_at IS NULL AND r.until IS NULL)
                        THEN (SELECT max(r.until) FROM identity.player_restriction AS r
                               WHERE r.player_id = p.id AND r.what = 1 AND r.lifted_at IS NULL AND r.until > clock_timestamp())
                   END
              FROM identity.player AS p
             WHERE p.id = $1
            """,
            connection,
            transaction);
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is DateTime until
            ? new DateTimeOffset(DateTime.SpecifyKind(until, DateTimeKind.Utc))
            : null;
    }

    private string LockedWords(DateTimeOffset? until) =>
        until is { } time ? IdentityMessages.LockedUntil(time, _calendar.TimeZone) : IdentityMessages.Locked;

    private static LoginTokens NewTokens(string handle) => new(
        AccessToken: Credentials.NewSecret(Credentials.AccessPrefix),
        RefreshToken: Credentials.NewSecret(Credentials.RefreshPrefix),
        Signature: Credentials.NewSecret(Credentials.SignaturePrefix),
        WsToken: handle);

    private static void AddIssueCommands(NpgsqlBatch batch, long loginId, LoginTokens tokens, DateTimeOffset now, bool includeRefreshToken)
    {
        if (includeRefreshToken)
        {
            batch.BatchCommands.Add(Command(
                "INSERT INTO identity.refresh_token (hash, login_id, created_at) VALUES ($1, $2, $3)",
                Bytes(Credentials.Hash(tokens.RefreshToken)),
                Bigint(loginId),
                Time(now)));
        }

        batch.BatchCommands.Add(Command(
            "INSERT INTO identity.access_token (hash, login_id, expires_at) VALUES ($1, $2, $3)",
            Bytes(Credentials.Hash(tokens.AccessToken)),
            Bigint(loginId),
            Time(now + LoginPolicy.AccessTokenLifetime)));
        batch.BatchCommands.Add(SignatureCommand(loginId, tokens.Signature, now));
    }

    private static NpgsqlBatchCommand SignatureCommand(long loginId, string signature, DateTimeOffset now) => Command(
        "INSERT INTO identity.socket_signature (hash, login_id, created_at) VALUES ($1, $2, $3)",
        Bytes(Credentials.Hash(signature)),
        Bigint(loginId),
        Time(now));

    private static async Task RevokeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long loginId,
        short reason,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var revoke = new NpgsqlCommand(
            "UPDATE identity.login SET revoked_at = $2, revoke_reason = $3 WHERE id = $1 AND revoked_at IS NULL",
            connection,
            transaction);
        revoke.Parameters.Add(Bigint(loginId));
        revoke.Parameters.Add(Time(now));
        revoke.Parameters.Add(Smallint(reason));
        await revoke.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<long?> FindReferrerAsync(string? inviteCode, CancellationToken cancellationToken)
    {
        // The client sends whatever the page URL carried (RegisterPopup.ts:522): an unknown code signs up without a referrer,
        // and so does the code of a player at the deepest level a chain may reach (IdentityRules.MaxReferralDepth).
        if (Credentials.NormalizeInviteCode(inviteCode) is not { } code)
        {
            return null;
        }

        // Only a human can be a referrer: bots stay out of the referral tree, so a bot's invite code refers no one.
        await using var command = dataSource.CreateCommand(
            "SELECT id FROM identity.player WHERE invite_code = $1 AND kind = 1 AND nlevel(referral_path) < $2");
        command.Parameters.Add(Text(code));
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = IdentityRules.MaxReferralDepth });
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as long?;
    }

    private async Task<long> NextPlayerIdAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT nextval('identity.player_id_seq')");
        return (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<StoredPlayer?> FindHumanAsync(string username, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, display_name, password_hash, avatar_id FROM identity.player WHERE username = $1 AND kind = $2");
        command.Parameters.Add(Text(username));
        command.Parameters.Add(Smallint(HumanKind));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new StoredPlayer(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt16(3))
            : null;
    }

    /// <summary>A person's row by id, as <see cref="FindHumanAsync"/> reads it by name: null when no person has the id.</summary>
    private async Task<StoredPlayer?> FindHumanByIdAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, display_name, password_hash, avatar_id FROM identity.player WHERE id = $1 AND kind = $2");
        command.Parameters.Add(Bigint(playerId));
        command.Parameters.Add(Smallint(HumanKind));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new StoredPlayer(reader.GetInt64(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt16(3))
            : null;
    }

    /// <summary>The refresh token's login and player, and how the login stands ($1 the token's hash; AddRefreshTokenRowParameters).</summary>
    private static readonly string RefreshTokenRowSql =
        $"""
        SELECT rt.login_id, rt.used_at, l.player_id, l.handle, {LoginStateSql.EndOf("$2", "$3")}, p.username, p.display_name, p.avatar_id
          FROM identity.refresh_token AS rt
          JOIN identity.login AS l ON l.id = rt.login_id
          JOIN identity.player AS p ON p.id = l.player_id
         WHERE rt.hash = $1
        """;

    private static void AddRefreshTokenRowParameters(NpgsqlCommand command, string refreshToken, DateTimeOffset now)
    {
        command.Parameters.Add(Bytes(Credentials.Hash(refreshToken)));
        AddClock(command, now);
    }

    /// <summary>$2 and $3 of every <see cref="LoginStateSql"/> verdict: now, and the start of the idle limit.</summary>
    private static void AddClock(NpgsqlCommand command, DateTimeOffset now)
    {
        command.Parameters.Add(Time(now));
        command.Parameters.Add(Time(now - LoginPolicy.IdleLimit));
    }

    private static async Task<RefreshTokenRow?> ReadRefreshTokenRowAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new RefreshTokenRow(
            LoginId: reader.GetInt64(0),
            UsedAt: reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1),
            PlayerId: reader.GetInt64(2),
            Handle: reader.GetString(3),
            End: LoginStateSql.Read(reader.GetInt16(4)),
            Username: reader.GetString(5),
            DisplayName: reader.GetString(6),
            AvatarId: reader.IsDBNull(7) ? null : reader.GetInt16(7));
    }

    private static async Task<Session?> ReadSessionAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Session(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3))
            {
                AvatarId = reader.IsDBNull(4) ? null : reader.GetInt16(4),
                // Only a socket's LogIn reads the number and the email (its cmd 100 shows them); an access token's session never needs them.
                Phone = reader.FieldCount > 5 && !reader.IsDBNull(5) ? reader.GetString(5) : null,
                Email = reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetString(6) : null,
            }
            : null;
    }

    public async Task<bool> SetAvatarAsync(long playerId, short avatarId, CancellationToken cancellationToken)
    {
        // The id is a chosen avatar, 1..60 (AvatarNames.Count, V820); out of range the constraint rejects it (the Api checks it before this).
        await using var command = dataSource.CreateCommand("UPDATE identity.player SET avatar_id = $2 WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = avatarId });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>
    /// A password the person changes itself (the generation-B profile popup, V820). One transaction under the player's row lock, as
    /// <see cref="CreateLoginAsync"/> takes it: the current password is verified against the very hash the new one replaces, and every
    /// login of the person EXCEPT <paramref name="keptLoginId"/> is then revoked with <see cref="LoginEnd.PasswordChanged"/>, so a
    /// session held by anyone else who had the old password stops working while the page that asked plays on — its popup toasts the
    /// success and lets the player carry on (T615/PopupChangePassword.ts:181-193), with no sign-in step. The slow hashes (~66 ms each)
    /// are computed outside the lock; the stored hash is compared under it, and a hash that moved in between (an admin's reset, another
    /// sign-in's rehash) is read and verified once more, as a sign-in does. Never logged: either password.
    /// </summary>
    public async Task<IdentityResult<PasswordChanged>> ChangePasswordAsync(
        long playerId,
        long? keptLoginId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        currentPassword ??= "";
        newPassword ??= "";
        if (currentPassword.Length > IdentityRules.PasswordMaxLength)
        {
            // Cannot be the stored one: refused without a hash, as a sign-in refuses an over-long password.
            return Fail<PasswordChanged>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCurrentPassword);
        }

        if (PasswordError<PasswordChanged>(newPassword) is { } weak)
        {
            return weak;
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            // Told before anything is written: the same password would revoke the other tabs for no change at all.
            return Fail<PasswordChanged>(IdentityFailure.InvalidPassword, IdentityMessages.PasswordUnchanged);
        }

        if (await FindHumanByIdAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } player)
        {
            // The login verified, but no person has the id: nothing to change.
            return Fail<PasswordChanged>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded);
        }

        // Counted as a sign-in's guesses are, and by the same counter: a stolen session must not be a free oracle for the password.
        if (!throttle.TryBegin(playerId))
        {
            return Fail<PasswordChanged>(IdentityFailure.Throttled, IdentityMessages.Throttled);
        }

        if (passwords.Verify(player.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
        {
            return Fail<PasswordChanged>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCurrentPassword);
        }

        throttle.Succeeded(playerId);
        var newHash = passwords.Hash(newPassword);
        var verifiedHash = player.PasswordHash;
        for (var attempt = 1; ; attempt++)
        {
            var written = await WritePasswordAsync(playerId, keptLoginId, verifiedHash, newHash, cancellationToken).ConfigureAwait(false);
            if (written.Ended is { } ended)
            {
                if (ended.Count > 0)
                {
                    // After COMMIT (CLAUDE.md rule 19): the hosts kick the sockets of every login this revoked, back to the login screen.
                    bus.Publish(new LoginsEnded(ended, LoginEnd.PasswordChanged));
                    Log.PasswordChanged(logger, playerId, ended.Count);
                }

                return IdentityResult.Ok(new PasswordChanged(ended));
            }

            if (written.Refusal is { } refusal)
            {
                return refusal;
            }

            // The stored hash changed since it was verified: read and check again, once — then nothing is judged on credentials
            // that keep moving (as SignInAsync answers busy at SignInAttempts).
            if (attempt == SignInAttempts)
            {
                Log.SignInBusy(logger, playerId);
                return Fail<PasswordChanged>(IdentityFailure.Busy, IdentityMessages.Busy);
            }

            if (await FindHumanByIdAsync(playerId, cancellationToken).ConfigureAwait(false) is not { } again
                || passwords.Verify(again.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            {
                return Fail<PasswordChanged>(IdentityFailure.WrongCredentials, IdentityMessages.WrongCurrentPassword);
            }

            verifiedHash = again.PasswordHash;
        }
    }

    /// <summary>
    /// One attempt of <see cref="ChangePasswordAsync"/>, in one transaction: <c>Ended</c> the logins revoked when it wrote,
    /// <c>Refusal</c> a refusal to pass on, and neither when the stored hash is no longer <paramref name="verifiedHash"/> — the caller
    /// reads and verifies again. Nothing is written in either of the last two cases: the transaction rolls back.
    /// </summary>
    private async Task<(IReadOnlyList<long>? Ended, IdentityResult<PasswordChanged>? Refusal)> WritePasswordAsync(
        long playerId,
        long? keptLoginId,
        string verifiedHash,
        string newHash,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        // NO KEY UPDATE, as a sign-in takes it: this change and a sign-in of the same player never interleave, so a login never
        // opens on the password this statement replaces.
        await using (var locking = new NpgsqlCommand(
                         "SELECT status, password_hash FROM identity.player WHERE id = $1 FOR NO KEY UPDATE", connection, transaction))
        {
            locking.Parameters.Add(Bigint(playerId));
            short status;
            string hash;
            await using (var reader = await locking.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return (null, Fail<PasswordChanged>(IdentityFailure.SessionEnded, IdentityMessages.SessionEnded));
                }

                status = reader.GetInt16(0);
                hash = reader.GetString(1);
            }

            if (hash != verifiedHash)
            {
                return (null, null);
            }

            if (!LoginStateSql.IsActive(status))
            {
                // A locked account changes nothing: told as a sign-in tells it, with the time when the lock has one (V541).
                return (null, Fail<PasswordChanged>(
                    IdentityFailure.Locked,
                    LockedWords(await LockedUntilAsync(connection, transaction, playerId, cancellationToken).ConfigureAwait(false))));
            }
        }

        var ended = new List<long>();
        await using (var batch = new NpgsqlBatch(connection, transaction))
        {
            batch.BatchCommands.Add(Command(
                "UPDATE identity.player SET password_hash = $2 WHERE id = $1",
                Bigint(playerId),
                Text(newHash)));
            // Every login not yet revoked, live or past its time, except the one asking: the index counts them all, as a sign-in
            // revokes them. The comparison is written so a null keeps nothing (= NULL is never true, so the row is revoked).
            batch.BatchCommands.Add(Command(
                "UPDATE identity.login SET revoked_at = $2, revoke_reason = $3"
                + " WHERE player_id = $1 AND revoked_at IS NULL AND id IS DISTINCT FROM $4 RETURNING id",
                Bigint(playerId),
                Time(now),
                Smallint((short)LoginEnd.PasswordChanged),
                Bigint(keptLoginId)));
            await using var reader = await batch.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            do
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    ended.Add(reader.GetInt64(0));
                }
            }
            while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (ended, null);
    }

    public async Task<bool> SetEmailAsync(long playerId, string email, CancellationToken cancellationToken)
    {
        // A person's only (the foreign key names kind 1, and only a person's row is selected); typed again, it replaces the address. The
        // form is EmailAddresses.Normalize's, which ck_player_email_form says again.
        if (EmailAddresses.Normalize(email) != email)
        {
            throw new ArgumentException("An email must be in its stored form (EmailAddresses.Normalize).", nameof(email));
        }

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO identity.player_email (player_id, email, set_at)
            SELECT p.id, $2, $3 FROM identity.player AS p WHERE p.id = $1 AND p.kind = 1
            ON CONFLICT (player_id) DO UPDATE SET email = EXCLUDED.email, set_at = EXCLUDED.set_at
            """);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = email });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = time.GetUtcNow() });
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>The same rule for a password typed at sign-up and at a change (<typeparamref name="T"/> only names what the caller returns).</summary>
    private static IdentityResult<T>? PasswordError<T>(string? password)
        where T : class => IdentityRules.CheckPassword(password) switch
    {
        PasswordProblem.None => null,
        PasswordProblem.Length => Fail<T>(IdentityFailure.InvalidPassword, IdentityMessages.PasswordLength),
        PasswordProblem.Characters => Fail<T>(IdentityFailure.InvalidPassword, IdentityMessages.PasswordCharacters),
        _ => Fail<T>(IdentityFailure.InvalidPassword, IdentityMessages.PasswordStrength),
    };

    private static SignupConflict? ConflictOf(string? constraint) => constraint switch
    {
        "uq_player_username" => SignupConflict.Username,
        "uq_player_display_name" => SignupConflict.DisplayName,
        "uq_player_invite_code" => SignupConflict.InviteCode,
        // The id is taken by a row made another way, or the referrer (found before the id was drawn) is younger than it:
        // both only when the id sequence is behind the ids in use (review round 2).
        "player_pkey" or "ck_player_referrer_is_older" => SignupConflict.PlayerId,
        _ => null,
    };

    /// <summary>
    /// Every value the work writes (review rounds 1-3): if the key is ever found applied with other content — an id
    /// handed out twice — the ledger refuses, instead of skipping the work and letting this registrant log into the
    /// player who has the id. Two values are unique to the request whatever a copycat types: the salted password hash (a
    /// fresh salt per request) and the invite code (drawn per attempt). Stored only as SHA-256; never logged.
    /// </summary>
    internal static string SignupIntent(NewPlayer player, long grant) => string.Create(
        CultureInfo.InvariantCulture,
        $"sign-up of player {player.Id} as {player.Username}/{player.DisplayName}, invite code {player.InviteCode}, referrer {player.ReferrerId?.ToString(CultureInfo.InvariantCulture) ?? "none"}, password {player.PasswordHash}, ip {player.Ip?.ToString() ?? "none"}, grant {grant}");

    private static IdempotencyKey SignupKey(long playerId) => IdempotencyKey.From($"signup:{playerId.ToString(CultureInfo.InvariantCulture)}");

    private static IdentityResult<T> Fail<T>(IdentityFailure failure, string message) => IdentityResult.Fail<T>(failure, message);

    private static string? Truncate(string? value, int length) => value is null || value.Length <= length ? value : value[..length];

    private static NpgsqlBatchCommand Command(string sql, params NpgsqlParameter[] parameters)
    {
        var command = new NpgsqlBatchCommand(sql);
        command.Parameters.AddRange(parameters);
        return command;
    }

    private static NpgsqlParameter Bigint(long? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Smallint(short? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Smallint, Value = value is { } v ? v : DBNull.Value };

    private static NpgsqlParameter Text(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Bytes(byte[]? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Time(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value };

    internal sealed record NewPlayer(
        long Id,
        short Kind,
        string Username,
        string DisplayName,
        string PasswordHash,
        string InviteCode,
        long? ReferrerId,
        IPAddress? Ip);

    private sealed record StoredPlayer(long Id, string DisplayName, string PasswordHash, short? AvatarId);

    private sealed record RefreshTokenRow(
        long LoginId,
        DateTimeOffset? UsedAt,
        long PlayerId,
        string Handle,
        LoginEnd End,
        string Username,
        string DisplayName,
        short? AvatarId);

    private enum SignupConflict
    {
        Username,
        DisplayName,
        InviteCode,
        PlayerId,
    }

    private sealed class SignupConflictException(SignupConflict conflict, Exception inner)
        : Exception($"Sign-up conflicts on {conflict}.", inner)
    {
        public SignupConflict Conflict { get; } = conflict;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Player {PlayerId} signed up (referrer {ReferrerId})")]
        public static partial void SignedUp(ILogger logger, long playerId, long? referrerId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Player {PlayerId} signed in; {Count} other login(s) replaced")]
        public static partial void LoginsReplaced(ILogger logger, long playerId, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in of player {PlayerId} answered busy: its password hash changed twice while it ran")]
        public static partial void SignInBusy(ILogger logger, long playerId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Player {PlayerId} changed its own password; {Count} other login(s) revoked")]
        public static partial void PasswordChanged(ILogger logger, long playerId, int count);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "Login {LoginId} of player {PlayerId} revoked: a refresh token exchanged earlier was presented again")]
        public static partial void RefreshTokenReplayed(ILogger logger, long loginId, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-up of player {PlayerId}: ledger attempt {Attempt} gave no answer; retrying with the same key")]
        public static partial void SignupLedgerRetry(ILogger logger, long playerId, int attempt, Exception exception);

        [LoggerMessage(Level = LogLevel.Critical,
            Message = "Player id {PlayerId} was handed out again (its sign-up key, its row or a younger referrer). identity.player_id_seq is behind the ids in use; trying a new id")]
        public static partial void PlayerIdReused(ILogger logger, long playerId, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Sign-up gave up after {Attempts} colliding ids or invite codes; the player was told the system is busy")]
        public static partial void SignupGaveUp(ILogger logger, int attempts, Exception exception);
    }
}
