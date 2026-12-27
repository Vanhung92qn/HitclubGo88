using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// Shared HTTP plumbing for the admin API endpoints: the opaque session cookie (HttpOnly) and the readable CSRF cookie,
/// both <c>__Host-</c>; the session lookup; the CSRF check (double submit, bound to the session server-side); the
/// web-cased JSON; and a small error body carrying a code the SPA renders.
/// </summary>
internal static class AdminHttp
{
    // __Host-: the browser then requires Secure + Path=/ + no Domain — a cookie no sub-domain or http page can set.
    public const string SessionCookie = "__Host-admin_session";
    public const string CsrfCookie = "__Host-admin_csrf";
    public const string CsrfHeader = "X-CSRF-Token";

    /// <summary>
    /// The per-client-address rate-limit policy, registered once by AddAdminAuthEndpoints and shared by every admin endpoint but the
    /// login, which has a tighter one of its own (<see cref="AdminAuthEndpoints.RequestsPerMinute"/>, <see cref="AdminAuthEndpoints.SignInsPerMinute"/>).
    /// </summary>
    public const string AddressPolicy = "admin-address";

    /// <summary>
    /// The web-cased JSON every admin endpoint reads and writes with, made whole and sealed here. Left open, the first requests of a process
    /// race for it: the constructor of <see cref="JsonHttpResult{TValue}"/> (every <see cref="Error"/>) finds no resolver and sets one while a
    /// body read on another thread seals the options, the set throws, and that refusal — the 403 that asks for the authenticator's code, say —
    /// goes out as a 500 (ticket 47's admin run, 2026-12-27).
    /// </summary>
    public static readonly JsonSerializerOptions Json = SealedWeb();

    /// <summary>The authenticated session from the session cookie, or null (missing, expired or revoked).</summary>
    public static Task<AdminSession?> SessionAsync(HttpContext http, BackofficeAuth auth, CancellationToken cancellationToken) =>
        auth.AuthenticateAsync(http.Request.Cookies[SessionCookie], cancellationToken);

    /// <summary>Whether the submitted CSRF header matches the token bound to the session.</summary>
    public static bool CsrfOk(HttpContext http, AdminSession session) =>
        BackofficeAuth.VerifyCsrf(session, http.Request.Headers[CsrfHeader]);

    /// <summary>The code a dangerous write answers a session without a step-up (B6): the panel then asks a TOTP code and sends the request again.</summary>
    public const string StepUpRequired = "step_up_required";

    /// <summary>
    /// What a dangerous write answers a session that holds no step-up (B6, <see cref="StepUp"/>): 403 <see cref="StepUpRequired"/>, before it
    /// writes anything — or null when the session holds one. The panel gives a code to <c>POST /api/admin/step-up</c> and sends the same
    /// request again, its request id unchanged.
    /// </summary>
    public static JsonHttpResult<ErrorResponse>? StepUpRefusal(AdminSession session) =>
        session.SteppedUp ? null : Error(StatusCodes.Status403Forbidden, StepUpRequired);

    public static JsonHttpResult<ErrorResponse> Error(int statusCode, string code, string? reason = null) =>
        TypedResults.Json(new ErrorResponse(code, reason), Json, statusCode: statusCode);

    public static CookieOptions Cookie(DateTimeOffset expires, bool httpOnly) => new()
    {
        HttpOnly = httpOnly,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        Expires = expires,
        IsEssential = true,
    };

    private static JsonSerializerOptions SealedWeb()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        options.MakeReadOnly();
        return options;
    }

    public sealed record ErrorResponse(string Error, string? Reason = null);
}
