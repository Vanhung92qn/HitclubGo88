using System.Text.Json;
using Npgsql;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The player detail page's writes to an account, part B1 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3; the owner, 2026-11-27, §9.0). Each needs a
/// session, a superadmin and the CSRF token, carries a reason (1 to 500 characters), and is audited:
/// <list type="bullet">
/// <item><c>POST /api/admin/players/{id}/lock</c> — {until?, reason}: locked until a time (ISO 8601) or for good; its logins ended.</item>
/// <item><c>POST …/unlock</c> — {reason}: every lock lifted; the player signs in again.</item>
/// <item><c>POST …/logout</c> — {reason}: its logins ended (a forced logout).</item>
/// <item><c>POST …/password</c> — {reason}: a new password the server draws, answered ONCE in this response (no-store), its logins ended.</item>
/// <item><c>POST …/rename</c> — {displayName, reason}: a new display name, its logins ended so the name shows at once.</item>
/// <item><c>POST …/close</c> — {reason, confirm}: the account closed for good (confirm: its username, typed); its money stays.</item>
/// <item><c>POST …/game-bans</c> — {games, until?, reason}: banned from these games (part B2, §4), until a time or for good.</item>
/// <item><c>POST …/game-bans/lift</c> — {games, reason}: those bans lifted.</item>
/// <item><c>POST …/chat-bans</c> — {everywhere, games, until?, reason}: chat closed everywhere or in these games (part B3, §5).</item>
/// <item><c>POST …/chat-bans/lift</c> — {everywhere, games, reason}: the everywhere chat ban and/or those of these games lifted.</item>
/// <item><c>GET …/restrictions</c> — its restrictions, newest first (a session).</item>
/// </list>
/// Refusals: 400 <c>bad_reason</c> · <c>bad_until</c> · <c>bad_name</c> · <c>bad_confirm</c> · <c>bad_games</c>; 404 <c>not_found</c>; 409 <c>closed</c> ·
/// <c>not_locked</c> · <c>name_taken</c> · <c>not_banned</c>.
/// </summary>
public static class AdminPlayerAccountEndpoints
{
    public const string LockPath = "/api/admin/players/{id:long}/lock";
    public const string UnlockPath = "/api/admin/players/{id:long}/unlock";
    public const string LogoutPath = "/api/admin/players/{id:long}/logout";
    public const string PasswordPath = "/api/admin/players/{id:long}/password";
    public const string RenamePath = "/api/admin/players/{id:long}/rename";
    public const string ClosePath = "/api/admin/players/{id:long}/close";
    public const string RestrictionsPath = "/api/admin/players/{id:long}/restrictions";
    public const string GameBansPath = "/api/admin/players/{id:long}/game-bans";
    public const string GameBansLiftPath = "/api/admin/players/{id:long}/game-bans/lift";
    public const string ChatBansPath = "/api/admin/players/{id:long}/chat-bans";
    public const string ChatBansLiftPath = "/api/admin/players/{id:long}/chat-bans/lift";

    public static WebApplication MapAdminPlayerAccountEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(LockPath, LockAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(UnlockPath, UnlockAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(LogoutPath, LogoutAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PasswordPath, PasswordAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RenamePath, RenameAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ClosePath, CloseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(GameBansPath, BanGamesAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(GameBansLiftPath, LiftGameBansAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ChatBansPath, BanChatAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ChatBansLiftPath, LiftChatBansAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RestrictionsPath, RestrictionsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static Task<IResult> LockAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<LockRequest>(http, auth, (request, session) =>
            accounts.LockAsync(id, request.Until, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> UnlockAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<ReasonRequest>(http, auth, (request, session) =>
            accounts.UnlockAsync(id, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> LogoutAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<ReasonRequest>(http, auth, (request, session) =>
            accounts.EndLoginsAsync(id, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static async Task<IResult> PasswordAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct)
    {
        // The password rides this one answer: never cached, never kept by a proxy.
        http.Response.Headers.CacheControl = "no-store";
        return await WriteAsync<ReasonRequest>(http, auth, (request, session) =>
            accounts.ResetPasswordAsync(id, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct).ConfigureAwait(false);
    }

    private static Task<IResult> RenameAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<RenameRequest>(http, auth, (request, session) =>
            accounts.RenameAsync(id, request.DisplayName, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> CloseAsync(
        long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, NpgsqlDataSource db, CancellationToken ct) =>
        WriteAsync<CloseRequest>(http, auth, async (request, session) =>
        {
            // For good: the admin types the account's username, as it is, to say so.
            await using var read = db.CreateCommand("SELECT username FROM identity.player WHERE id = $1 AND kind = 1");
            read.Parameters.AddWithValue(id);
            var username = await read.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
            if (username is null)
            {
                return new PlayerAccountResult(PlayerAccountOutcome.NotFound);
            }

            return request.Confirm?.Trim() != username
                ? new PlayerAccountResult(PlayerAccountOutcome.BadConfirm)
                : await accounts.CloseAsync(id, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        }, ct);

    private static Task<IResult> BanGamesAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<GameBanRequest>(http, auth, (request, session) =>
            accounts.BanGamesAsync(id, request.Games, request.Until, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> BanChatAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<ChatBanRequest>(http, auth, (request, session) =>
            accounts.BanChatAsync(id, new ChatScope(request.Everywhere, request.Games), request.Until, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> LiftChatBansAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<ChatLiftRequest>(http, auth, (request, session) =>
            accounts.LiftChatBansAsync(id, new ChatScope(request.Everywhere, request.Games), request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static Task<IResult> LiftGameBansAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        WriteAsync<GameLiftRequest>(http, auth, (request, session) =>
            accounts.LiftGameBansAsync(id, request.Games, request.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct), ct);

    private static async Task<IResult> RestrictionsAsync(long id, HttpContext http, BackofficeAuth auth, PlayerAccountAdmin accounts, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Results.Content((await accounts.RestrictionsAsync(id, ct).ConfigureAwait(false)).ToJsonString(), "application/json");

    /// <summary>The session, a superadmin, the CSRF token, the body; then the write, and its outcome as the page reads it.</summary>
    private static async Task<IResult> WriteAsync<T>(
        HttpContext http, BackofficeAuth auth, Func<T, AdminSession, Task<PlayerAccountResult>> write, CancellationToken ct)
        where T : class
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        T? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await write(request, session).ConfigureAwait(false);
        return result.Outcome switch
        {
            PlayerAccountOutcome.BadConfirm => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_confirm"),
            PlayerAccountOutcome.Done => TypedResults.Json(
                new AccountResponse(result.RestrictionId, result.EndedLogins, result.Password, result.Games), AdminHttp.Json),
            PlayerAccountOutcome.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            PlayerAccountOutcome.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            PlayerAccountOutcome.NotLocked => AdminHttp.Error(StatusCodes.Status409Conflict, "not_locked"),
            PlayerAccountOutcome.NameTaken => AdminHttp.Error(StatusCodes.Status409Conflict, "name_taken"),
            PlayerAccountOutcome.BadReason => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_reason"),
            PlayerAccountOutcome.BadUntil => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_until"),
            PlayerAccountOutcome.BadName => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_name"),
            PlayerAccountOutcome.BadGames => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_games"),
            PlayerAccountOutcome.NotBanned => AdminHttp.Error(StatusCodes.Status409Conflict, "not_banned"),
            _ => throw new InvalidOperationException($"An account write came to {result.Outcome}, which no answer is written for."),
        };
    }

    public sealed record ReasonRequest(string? Reason);

    /// <summary>until: null for good.</summary>
    public sealed record LockRequest(string? Reason, DateTimeOffset? Until);

    public sealed record RenameRequest(string? DisplayName, string? Reason);

    /// <summary>confirm: the account's username, typed by the admin.</summary>
    public sealed record CloseRequest(string? Reason, string? Confirm);

    /// <summary>games: the game ids; until: null for good.</summary>
    public sealed record GameBanRequest(short[]? Games, string? Reason, DateTimeOffset? Until);

    public sealed record GameLiftRequest(short[]? Games, string? Reason);

    /// <summary>A chat ban (part B3): everywhere (no game), or the games named.</summary>
    public sealed record ChatBanRequest(bool Everywhere, short[]? Games, string? Reason, DateTimeOffset? Until);

    /// <summary>A lift of chat bans: the everywhere one and/or those of the games named.</summary>
    public sealed record ChatLiftRequest(bool Everywhere, short[]? Games, string? Reason);

    /// <summary>password: only for a new password, this once. games: how many a ban or a lift changed.</summary>
    public sealed record AccountResponse(long? RestrictionId, int EndedLogins, string? Password, int Games);
}
