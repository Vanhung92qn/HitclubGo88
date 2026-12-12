using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;

namespace Platform.Admin;

/// <summary>
/// The admin panel's auth API (P8 Phase 1). A clean REST contract the SPA calls:
/// <list type="bullet">
/// <item><c>POST /api/admin/login</c> — {username, password, totp}. On success sets the two <c>__Host-</c> cookies
///   (an HttpOnly session token and a readable CSRF token) and returns the user; a wrong credential is 401, the brake
///   429. The body must be JSON (no CORS preflight is granted), which blocks a cross-site login POST.</item>
/// <item><c>GET /api/admin/me</c> — the current user, or 401. The SPA calls it on load to decide login vs. dashboard.</item>
/// <item><c>POST /api/admin/logout</c> — revokes the session; requires the CSRF token and clears both cookies.</item>
/// <item><c>POST /api/admin/step-up</c> — {totp}: a step-up (B6) of the session, for the dangerous writes that answer
///   <c>step_up_required</c>; requires the CSRF token. 200 {until}; 403 <c>bad_totp</c>; 409 <c>totp_used</c> (the code's step was used,
///   at the login or a step-up before: wait for the next code); 429 <c>throttled</c>; 401 when the session ended.</item>
/// </list>
/// Errors carry a short code (the SPA renders the Vietnamese text), never which factor failed. Shared cookie/CSRF/JSON
/// plumbing lives in <see cref="AdminHttp"/>.
/// </summary>
public static class AdminAuthEndpoints
{
    public const string LoginPath = "/api/admin/login";
    public const string LogoutPath = "/api/admin/logout";
    public const string MePath = "/api/admin/me";
    public const string StepUpPath = "/api/admin/step-up";

    /// <summary>
    /// The requests a client address may make a minute to every admin endpoint but the login (<see cref="AdminHttp.AddressPolicy"/>):
    /// a flood brake, far above what the panel asks for — a game page polls every 1.5–2 s, a money page every 5 s, and the owner keeps
    /// several tabs open. One limit of 60 a minute shared with the login was spent by switching pages some ten times; every read was
    /// then refused, /me too, and the panel showed the login form to a session that was still alive.
    /// </summary>
    public const int RequestsPerMinute = 1_200;

    /// <summary>
    /// The login attempts a client address may make a minute, counted apart from the panel's reads so a busy panel never locks its
    /// owner out of signing in again. A flood brake as well: guessing a password is stopped per account by SignInThrottle, and the
    /// second factor (TOTP) makes it moot.
    /// </summary>
    public const int SignInsPerMinute = 20;

    private const string AddressPolicy = AdminHttp.AddressPolicy;
    private const string SignInPolicy = "admin-sign-in";

    public static WebApplicationBuilder AddAdminAuthEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddBackofficeAdmin(builder.Configuration);
        builder.Services.AddRateLimiter(options =>
        {
            options.AddPolicy(AddressPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientAddress.PartitionOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.AddPolicy(SignInPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientAddress.PartitionOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = SignInsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
                await context.HttpContext.Response.WriteAsJsonAsync(new AdminHttp.ErrorResponse("throttled"), AdminHttp.Json, cancellationToken).ConfigureAwait(false);
            };
        });
        return builder;
    }

    public static WebApplication MapAdminAuthEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseRateLimiter();
        app.MapPost(LoginPath, LoginAsync).Access(AdminLevel.Open).RequireRateLimiting(SignInPolicy);
        app.MapGet(MePath, MeAsync).Access(AdminLevel.Read).RequireRateLimiting(AddressPolicy);
        app.MapPost(LogoutPath, LogoutAsync).Access(AdminLevel.Write).RequireRateLimiting(AddressPolicy);
        // A TOTP guess as a login is one: the login's tighter limit per address (and its throttle per account, in BackofficeAuth).
        app.MapPost(StepUpPath, StepUpAsync).Access(AdminLevel.Write).RequireRateLimiting(SignInPolicy);
        return app;
    }

    private static async Task<IResult> LoginAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        LoginRequest? request;
        try
        {
            // Requires application/json: a cross-site page cannot send that without a preflight this server never grants.
            // ReadFromJsonAsync throws InvalidOperationException for a non-JSON content type, JsonException for malformed JSON.
            request = await http.Request.ReadFromJsonAsync<LoginRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await auth.LoginAsync(
            request.Username, request.Password, request.Totp,
            http.Connection.RemoteIpAddress, http.Request.Headers.UserAgent.ToString(), ct).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return result.Failure == LoginFailure.Throttled
                ? AdminHttp.Error(StatusCodes.Status429TooManyRequests, "throttled")
                : AdminHttp.Error(StatusCodes.Status401Unauthorized, "invalid_credentials");
        }

        var expires = DateTimeOffset.UtcNow + BackofficeAuth.AbsoluteLifetime;
        http.Response.Cookies.Append(AdminHttp.SessionCookie, result.SessionToken!, AdminHttp.Cookie(expires, httpOnly: true));
        http.Response.Cookies.Append(AdminHttp.CsrfCookie, result.CsrfToken!, AdminHttp.Cookie(expires, httpOnly: false));
        return TypedResults.Ok(new UserResponse(Dto(result.Principal!)));
    }

    private static async Task<IResult> MeAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        return session is null
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : TypedResults.Ok(new UserResponse(Dto(session.Principal)));
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var token = http.Request.Cookies[AdminHttp.SessionCookie];
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        await auth.LogoutAsync(token, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        var past = DateTimeOffset.UnixEpoch;
        http.Response.Cookies.Append(AdminHttp.SessionCookie, string.Empty, AdminHttp.Cookie(past, httpOnly: true));
        http.Response.Cookies.Append(AdminHttp.CsrfCookie, string.Empty, AdminHttp.Cookie(past, httpOnly: false));
        return TypedResults.NoContent();
    }

    private static async Task<IResult> StepUpAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        StepUpRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<StepUpRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            // The exception's message may quote the body, the code in it: both are dropped.
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await auth.StepUpAsync(session, request.Totp, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result.Outcome switch
        {
            StepUpOutcome.SteppedUp => TypedResults.Ok(new StepUpResponse(result.Until!.Value)),
            StepUpOutcome.BadCode => AdminHttp.Error(StatusCodes.Status403Forbidden, "bad_totp"),
            StepUpOutcome.Used => AdminHttp.Error(StatusCodes.Status409Conflict, "totp_used"),
            StepUpOutcome.Throttled => AdminHttp.Error(StatusCodes.Status429TooManyRequests, "throttled"),
            StepUpOutcome.Ended => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
            _ => throw new InvalidOperationException($"A step-up came to {result.Outcome}, which no answer is written for."),
        };
    }

    private static AdminUserDto Dto(AdminPrincipal principal) =>
        new(principal.Username, principal.DisplayName, principal.IsSuperadmin);

    public sealed record LoginRequest(string? Username, string? Password, string? Totp);

    public sealed record AdminUserDto(string Username, string DisplayName, bool IsSuperadmin);

    public sealed record UserResponse(AdminUserDto User);

    public sealed record StepUpRequest(string? Totp)
    {
        /// <summary>Never shows the code (a record's ToString would).</summary>
        public override string ToString() => "StepUpRequest";
    }

    public sealed record StepUpResponse(DateTimeOffset Until);
}
