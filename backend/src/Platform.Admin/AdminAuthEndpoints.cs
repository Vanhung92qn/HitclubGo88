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
/// </list>
/// Errors carry a short code (the SPA renders the Vietnamese text), never which factor failed. Shared cookie/CSRF/JSON
/// plumbing lives in <see cref="AdminHttp"/>.
/// </summary>
public static class AdminAuthEndpoints
{
    public const string LoginPath = "/api/admin/login";
    public const string LogoutPath = "/api/admin/logout";
    public const string MePath = "/api/admin/me";

    private const string AddressPolicy = AdminHttp.AddressPolicy;

    public static WebApplicationBuilder AddAdminAuthEndpoints(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddBackofficeAdmin(builder.Configuration);
        builder.Services.AddRateLimiter(options =>
        {
            // Per client address: a flood brake only. Guessing a password is stopped per account by SignInThrottle, and
            // a second factor (TOTP) makes it moot; the owner is one operator, so this can be tight.
            options.AddPolicy(AddressPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                ClientAddress.PartitionOf(http),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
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
        app.MapPost(LoginPath, LoginAsync).RequireRateLimiting(AddressPolicy);
        app.MapGet(MePath, MeAsync).RequireRateLimiting(AddressPolicy);
        app.MapPost(LogoutPath, LogoutAsync).RequireRateLimiting(AddressPolicy);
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

    private static AdminUserDto Dto(AdminPrincipal principal) =>
        new(principal.Username, principal.DisplayName, principal.IsSuperadmin);

    public sealed record LoginRequest(string? Username, string? Password, string? Totp);

    public sealed record AdminUserDto(string Username, string DisplayName, bool IsSuperadmin);

    public sealed record UserResponse(AdminUserDto User);
}
