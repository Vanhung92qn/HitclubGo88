using System.Data;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Cluster;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

/// <summary>What became of an admin's write to a player's account.</summary>
public enum PlayerAccountOutcome
{
    /// <summary>Written, audited, committed; the game hosts told.</summary>
    Done,

    /// <summary>No such person (a bot or a crowd name is not one): nothing written.</summary>
    NotFound,

    /// <summary>The account is closed for good: nothing to lock, unlock or close again.</summary>
    Closed,

    /// <summary>An unlock of an active account: nothing to lift.</summary>
    NotLocked,

    /// <summary>No reason, or more than <see cref="PlayerAccountAdmin.MostReason"/> characters.</summary>
    BadReason,

    /// <summary>A lock's time that is not ahead.</summary>
    BadUntil,

    /// <summary>A display name the rules refuse (a-z0-9, 6 to 15, not the username).</summary>
    BadName,

    /// <summary>A display name another account holds.</summary>
    NameTaken,

    /// <summary>A closing for good the admin did not confirm by typing the account's username.</summary>
    BadConfirm,

    /// <summary>
    /// A ban or a lift naming no game, more than <see cref="PlayerAccountAdmin.MostGames"/>, or an id not above 0 (part B2); a chat ban
    /// both everywhere and of games, or neither (part B3).
    /// </summary>
    BadGames,

    /// <summary>A lift of games (or of the chat everywhere) the person is not banned from: nothing to lift.</summary>
    NotBanned,
}

/// <summary>
/// Where a chat ban reaches (part B3, the owner's Q6a): every game — one row, its game_id NULL — or the games named, one row each. A lift may
/// name both: the everywhere row and some games' rows.
/// </summary>
public sealed record ChatScope(bool Everywhere, IReadOnlyCollection<short>? Games);

/// <param name="Password">A new password, the one time it is shown (never stored, logged or audited).</param>
/// <param name="Games">The rows a ban or a lift of games or of chat changed (parts B2, B3).</param>
public sealed record PlayerAccountResult(
    PlayerAccountOutcome Outcome, long? RestrictionId = null, int EndedLogins = 0, string? Password = null, int Games = 0);

/// <summary>
/// The admin's writes to a person's account (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3, part B1; the owner, 2026-11-27, §9.0): a lock until a time
/// or for good, an unlock, a forced logout, a new password the server draws, a new display name, a closing for good. Each goes through V541's
/// SECURITY DEFINER function (player_admin: the player's row first, then its logins revoked as 8, ended by an admin), audited in the same
/// transaction; the game hosts are told after COMMIT (player.locked for a lock or a closing, login.ended for the logins it ended) — the
/// telling never fails the write: a lost event leaves it to the hosts' 30 s sweeps.
/// </summary>
public sealed partial class PlayerAccountAdmin(
    NpgsqlDataSource dataSource, PasswordHashing passwords, IClusterBus bus, ILogger<PlayerAccountAdmin> logger)
{
    /// <summary>The longest reason, once trimmed (V541 ck_player_restriction_reason).</summary>
    public const int MostReason = 500;

    /// <summary>The most games one ban or lift names (V542): the page sends a longer choice in turns (playerDetailApi.ts).</summary>
    public const int MostGames = 64;

    /// <summary>A drawn password's length: inside the rule's 6 to 30.</summary>
    public const int PasswordLength = 12;

    // No 0/O, 1/l/I: read aloud to a player, a password must not be misheard.
    private const string Letters = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKMNPQRSTUVWXYZ";
    private const string Digits = "23456789";

    public Task<PlayerAccountResult> LockAsync(
        long playerId, DateTimeOffset? until, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            playerId, reason, "player.lock", actor, ip, tellsLocked: true,
            "SELECT restriction_id, ended_logins FROM identity.admin_lock_player($1, $2, $3, $4)",
            why => [Bigint(playerId), Instant(until), Text(why), Bigint(actor)],
            (made, ended) => new JsonObject { ["restriction"] = made, ["until"] = until, ["endedLogins"] = ended },
            cancellationToken);

    public Task<PlayerAccountResult> CloseAsync(long playerId, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            playerId, reason, "player.close", actor, ip, tellsLocked: true,
            "SELECT restriction_id, ended_logins FROM identity.admin_close_player($1, $2, $3)",
            why => [Bigint(playerId), Text(why), Bigint(actor)],
            (made, ended) => new JsonObject { ["restriction"] = made, ["endedLogins"] = ended },
            cancellationToken);

    public Task<PlayerAccountResult> EndLoginsAsync(long playerId, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken) =>
        WriteAsync(
            playerId, reason, "player.logout", actor, ip, tellsLocked: false,
            "SELECT NULL::bigint, identity.admin_end_logins($1)",
            _ => [Bigint(playerId)],
            (_, ended) => new JsonObject { ["endedLogins"] = ended },
            cancellationToken);

    public async Task<PlayerAccountResult> ResetPasswordAsync(long playerId, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken)
    {
        // Drawn and hashed out here, before the transaction: the hash is all the database sees, the password all the page sees, once.
        var password = DrawPassword();
        var hash = passwords.Hash(password);
        var result = await WriteAsync(
                playerId, reason, "player.password.reset", actor, ip, tellsLocked: false,
                "SELECT NULL::bigint, identity.admin_set_password($1, $2)",
                _ => [Bigint(playerId), Text(hash)],
                (_, ended) => new JsonObject { ["endedLogins"] = ended },
                cancellationToken)
            .ConfigureAwait(false);
        return result.Outcome == PlayerAccountOutcome.Done ? result with { Password = password } : result;
    }

    public Task<PlayerAccountResult> RenameAsync(
        long playerId, string? displayName, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken)
    {
        var name = IdentityRules.NormalizeName((displayName ?? string.Empty).Trim());
        if (!IdentityRules.IsValidDisplayName(name))
        {
            return Task.FromResult(new PlayerAccountResult(PlayerAccountOutcome.BadName));
        }

        return WriteAsync(
            playerId, reason, "player.rename", actor, ip, tellsLocked: false,
            "SELECT NULL::bigint, identity.admin_rename_player($1, $2)",
            _ => [Bigint(playerId), Text(name)],
            (_, ended) => new JsonObject { ["to"] = name, ["endedLogins"] = ended },
            cancellationToken);
    }

    /// <summary>Lifts every lock of a locked person: active again, its logins still ended (it signs in again).</summary>
    public async Task<PlayerAccountResult> UnlockAsync(long playerId, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (Reason(reason) is not { } why)
        {
            return new PlayerAccountResult(PlayerAccountOutcome.BadReason);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        bool lifted;
        try
        {
            await using var unlock = new NpgsqlCommand("SELECT identity.admin_unlock_player($1, $2, $3)", connection, transaction);
            unlock.Parameters.AddRange(new[] { Bigint(playerId), Text(why), Bigint(actor) });
            lifted = await unlock.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is true;
        }
        catch (PostgresException ex) when (OutcomeOf(ex) is { } refused)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new PlayerAccountResult(refused);
        }

        if (!lifted)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new PlayerAccountResult(PlayerAccountOutcome.NotLocked);
        }

        await BackofficeAudit.WriteAsync(connection, transaction, actor, "player.unlock", Target(playerId), Detail(new JsonObject { ["reason"] = why }), ip, cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new PlayerAccountResult(PlayerAccountOutcome.Done);
    }

    /// <summary>
    /// Bans a person from games (part B2, §4; the owner's Q4, Q5): one row per game, until a time or for good, a ban in force of one of them
    /// replaced. Its logins stay: the hosts refuse every new command of those games, the card tables deal it no next round, and a socket of
    /// one of them closes. Told after COMMIT (player.restricted); lost, the hosts' two-second read finds it.
    /// </summary>
    public Task<PlayerAccountResult> BanGamesAsync(
        long playerId, IReadOnlyCollection<short>? games, DateTimeOffset? until, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken) =>
        GamesAsync(
            playerId, games, reason, "player.game.ban", actor, ip,
            "SELECT cardinality(identity.admin_ban_games($1, $2, $3, $4, $5))",
            (named, why) => [Bigint(playerId), Smallints(named), Instant(until), Text(why), Bigint(actor)],
            named => new JsonObject { ["games"] = new JsonArray([.. named.Select(game => JsonValue.Create(game))]), ["until"] = until },
            cancellationToken);

    /// <summary>Lifts the person's bans of these games; <see cref="PlayerAccountOutcome.NotBanned"/> when none was there.</summary>
    public Task<PlayerAccountResult> LiftGameBansAsync(
        long playerId, IReadOnlyCollection<short>? games, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken) =>
        GamesAsync(
            playerId, games, reason, "player.game.lift", actor, ip,
            "SELECT identity.admin_lift_game_bans($1, $2, $3, $4)",
            (named, why) => [Bigint(playerId), Smallints(named), Text(why), Bigint(actor)],
            named => new JsonObject { ["games"] = new JsonArray([.. named.Select(game => JsonValue.Create(game))]) },
            cancellationToken);

    /// <summary>
    /// Closes a person's chat (part B3, §5; the owner's Q6): everywhere, or in the games named, until a time or for good; a chat ban in force
    /// of the same reach replaced. A line of chat, an emotion, Aviator's brag are refused at the game hosts' six gates; a tip is not. Told
    /// after COMMIT (player.restricted); lost, the hosts' two-second read finds it.
    /// </summary>
    public Task<PlayerAccountResult> BanChatAsync(
        long playerId, ChatScope? scope, DateTimeOffset? until, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken)
    {
        if (scope is null || (scope.Everywhere ? scope.Games is { Count: > 0 } : Games(scope.Games) is null))
        {
            return Task.FromResult(new PlayerAccountResult(PlayerAccountOutcome.BadGames));
        }

        var named = scope.Everywhere ? [] : Games(scope.Games)!;
        return RestrictAsync(
            playerId, reason, "player.chat.ban", actor, ip,
            "SELECT cardinality(identity.admin_ban_chat($1, $2, $3, $4, $5, $6))",
            why => [Bigint(playerId), Boolean(scope.Everywhere), Smallints(named), Instant(until), Text(why), Bigint(actor)],
            () => new JsonObject { ["everywhere"] = scope.Everywhere, ["games"] = GameArray(named), ["until"] = until },
            cancellationToken);
    }

    /// <summary>Lifts the person's chat bans: the everywhere one and/or those of these games; <see cref="PlayerAccountOutcome.NotBanned"/> when none was there.</summary>
    public Task<PlayerAccountResult> LiftChatBansAsync(
        long playerId, ChatScope? scope, string? reason, long actor, IPAddress? ip, CancellationToken cancellationToken)
    {
        var named = scope?.Games is { Count: > 0 } games ? Games(games) : [];
        if (scope is null || named is null || (!scope.Everywhere && named.Length == 0))
        {
            return Task.FromResult(new PlayerAccountResult(PlayerAccountOutcome.BadGames));
        }

        return RestrictAsync(
            playerId, reason, "player.chat.lift", actor, ip,
            "SELECT identity.admin_lift_chat_bans($1, $2, $3, $4, $5)",
            why => [Bigint(playerId), Boolean(scope.Everywhere), Smallints(named), Text(why), Bigint(actor)],
            () => new JsonObject { ["everywhere"] = scope.Everywhere, ["games"] = GameArray(named) },
            cancellationToken);
    }

    /// <summary>The games named, distinct and sorted: 1 to <see cref="MostGames"/>, each above 0; or null.</summary>
    public static short[]? Games(IReadOnlyCollection<short>? games) =>
        games is { Count: > 0 and <= MostGames } && games.All(game => game > 0) && games.Distinct().Count() == games.Count ? [.. games.Order()] : null;

    /// <summary>The person's restrictions, newest first, each with whether it is in force (V541, admin_board_reader's read).</summary>
    public async Task<JsonArray> RestrictionsAsync(long playerId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var read = new NpgsqlCommand("SELECT identity.admin_player_restrictions($1)::text", connection);
        read.Parameters.Add(Bigint(playerId));
        return await read.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is string json && JsonNode.Parse(json) is JsonArray rows ? rows : [];
    }

    /// <summary>
    /// A password the rule takes (IdentityRules.CheckPassword): <see cref="PasswordLength"/> characters from the cryptographic generator, a letter
    /// and a digit among them, none that reads as another.
    /// </summary>
    public static string DrawPassword()
    {
        const string All = Letters + Digits;
        while (true)
        {
            var drawn = RandomNumberGenerator.GetString(All, PasswordLength);
            if (drawn.Any(char.IsAsciiLetter) && drawn.Any(char.IsAsciiDigit) && IdentityRules.CheckPassword(drawn) == PasswordProblem.None)
            {
                return drawn;
            }
        }
    }

    /// <summary>A reason trimmed, 1 to <see cref="MostReason"/> characters, or null.</summary>
    public static string? Reason(string? reason) => reason?.Trim() is { Length: > 0 and <= MostReason } why ? why : null;

    private async Task<PlayerAccountResult> WriteAsync(
        long playerId,
        string? reason,
        string action,
        long actor,
        IPAddress? ip,
        bool tellsLocked,
        string sql,
        Func<string, NpgsqlParameter[]> parameters,
        Func<long?, int, JsonObject> detail,
        CancellationToken cancellationToken)
    {
        if (Reason(reason) is not { } why)
        {
            return new PlayerAccountResult(PlayerAccountOutcome.BadReason);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        // READ COMMITTED by name (review B1 round 2): each statement after the wait for the player's row sees the logins a racing sign-in
        // committed; a snapshot taken before the wait (REPEATABLE READ, were it the default) would leave such a login live.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        long? made;
        long[] ended;
        try
        {
            await using var write = new NpgsqlCommand(sql, connection, transaction);
            write.Parameters.AddRange(parameters(why));
            await using var reader = await write.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"{action}: the function answered no row.");
            }

            made = reader.IsDBNull(0) ? null : reader.GetInt64(0);
            ended = reader.GetFieldValue<long[]>(1);
        }
        catch (PostgresException ex) when (OutcomeOf(ex) is { } refused)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new PlayerAccountResult(refused);
        }

        var audit = detail(made, ended.Length);
        audit["reason"] = why;
        await BackofficeAudit.WriteAsync(connection, transaction, actor, action, Target(playerId), Detail(audit), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        // After COMMIT, and never failing the write: the bus may drop it, the hosts' sweeps find the ended logins within their interval.
        try
        {
            if (tellsLocked)
            {
                bus.Publish(new PlayerLocked(playerId));
            }

            if (ended.Length > 0)
            {
                bus.Publish(new LoginsEnded(ended, LoginEnd.AdminEnded));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.NotTold(logger, playerId, action, ex);
        }

        return new PlayerAccountResult(PlayerAccountOutcome.Done, made, ended.Length);
    }

    /// <summary>A ban or a lift of games: the games checked, then <see cref="RestrictAsync"/>.</summary>
    private Task<PlayerAccountResult> GamesAsync(
        long playerId,
        IReadOnlyCollection<short>? games,
        string? reason,
        string action,
        long actor,
        IPAddress? ip,
        string sql,
        Func<short[], string, NpgsqlParameter[]> parameters,
        Func<short[], JsonObject> detail,
        CancellationToken cancellationToken) =>
        Games(games) is not { } named
            ? Task.FromResult(new PlayerAccountResult(PlayerAccountOutcome.BadGames))
            : RestrictAsync(playerId, reason, action, actor, ip, sql, why => parameters(named, why), () => detail(named), cancellationToken);

    /// <summary>
    /// A ban or a lift of games or of chat: the function, its audit row, COMMIT, then player.restricted. The function answers how many rows
    /// it changed; 0 is only a lift's, of nothing (<see cref="PlayerAccountOutcome.NotBanned"/>, nothing written).
    /// </summary>
    private async Task<PlayerAccountResult> RestrictAsync(
        long playerId,
        string? reason,
        string action,
        long actor,
        IPAddress? ip,
        string sql,
        Func<string, NpgsqlParameter[]> parameters,
        Func<JsonObject> detail,
        CancellationToken cancellationToken)
    {
        if (Reason(reason) is not { } why)
        {
            return new PlayerAccountResult(PlayerAccountOutcome.BadReason);
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);
        int changed;
        try
        {
            await using var write = new NpgsqlCommand(sql, connection, transaction);
            write.Parameters.AddRange(parameters(why));
            changed = Convert.ToInt32(await write.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (PostgresException ex) when (OutcomeOf(ex) is { } refused)
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new PlayerAccountResult(refused);
        }

        if (changed == 0)
        {
            // Only a lift answers 0: nothing to lift, nothing written.
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return new PlayerAccountResult(PlayerAccountOutcome.NotBanned);
        }

        var audit = detail();
        audit["changed"] = changed;
        audit["reason"] = why;
        await BackofficeAudit.WriteAsync(connection, transaction, actor, action, Target(playerId), Detail(audit), ip, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        // After COMMIT, and never failing the write: lost, the hosts' two-second read of the bans finds it.
        try
        {
            bus.Publish(new PlayerRestricted(playerId));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.NotTold(logger, playerId, action, ex);
        }

        return new PlayerAccountResult(PlayerAccountOutcome.Done, Games: changed);
    }

    /// <summary>
    /// The refusals the functions raise by name (V541), and the constraints a write may break — by the constraint's own name, never by its
    /// SQLSTATE alone (review B1 round 1: a lock whose time passed while it waited broke ck_player_restriction_until and read as a bad name).
    /// Anything else is not a refusal: it fails the request.
    /// </summary>
    private static PlayerAccountOutcome? OutcomeOf(PostgresException ex) => (ex.SqlState, ex.ConstraintName) switch
    {
        ("PLR01", _) => PlayerAccountOutcome.NotFound,
        ("PLR02", _) => PlayerAccountOutcome.Closed,
        (PostgresErrorCodes.InvalidParameterValue, _) when ex.MessageText.StartsWith("a lock's time", StringComparison.Ordinal) => PlayerAccountOutcome.BadUntil,
        (PostgresErrorCodes.InvalidParameterValue, _) when ex.MessageText.StartsWith("a ban's time", StringComparison.Ordinal) => PlayerAccountOutcome.BadUntil,
        (PostgresErrorCodes.InvalidParameterValue, _) when ex.MessageText.StartsWith("games of", StringComparison.Ordinal) => PlayerAccountOutcome.BadGames,
        (PostgresErrorCodes.InvalidParameterValue, _) when ex.MessageText.StartsWith("a reason", StringComparison.Ordinal) => PlayerAccountOutcome.BadReason,
        (PostgresErrorCodes.CheckViolation, "ck_player_restriction_until") => PlayerAccountOutcome.BadUntil,
        (PostgresErrorCodes.CheckViolation, "ck_player_restriction_reason") => PlayerAccountOutcome.BadReason,
        (PostgresErrorCodes.UniqueViolation, "uq_player_display_name") => PlayerAccountOutcome.NameTaken,
        (PostgresErrorCodes.CheckViolation, "ck_player_display_name" or "ck_player_display_name_not_username") => PlayerAccountOutcome.BadName,
        _ => null,
    };

    private static string Target(long playerId) => "player:" + playerId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Detail(JsonObject detail) => detail.ToJsonString(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static NpgsqlParameter Bigint(long value) => new() { Value = value, NpgsqlDbType = NpgsqlDbType.Bigint };

    private static NpgsqlParameter Text(string value) => new() { Value = value, NpgsqlDbType = NpgsqlDbType.Text };

    private static NpgsqlParameter Smallints(short[] values) => new() { Value = values, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint };

    private static NpgsqlParameter Boolean(bool value) => new() { Value = value, NpgsqlDbType = NpgsqlDbType.Boolean };

    private static JsonArray GameArray(short[] games) => new([.. games.Select(game => JsonValue.Create(game))]);

    private static NpgsqlParameter Instant(DateTimeOffset? value) =>
        new() { Value = value.HasValue ? value.Value.ToUniversalTime() : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz };

    private static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Warning,
            Message = "The admin's {Action} of player {PlayerId} committed; telling the game hosts failed — their sweeps find it.")]
        public static partial void NotTold(ILogger logger, long playerId, string action, Exception exception);
    }
}
