using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The players' Telegram bot at the admin panel — Hệ thống › Bot Telegram (docs/THIET-KE-XAC-MINH-SDT.md §9; owner 2026-11-24: the bot is
/// changed here, not in the .env).
/// <list type="bullet">
/// <item><c>GET /api/admin/telegram-bot</c> — <see cref="TelegramBotView"/>: what the page shows; never the token.</item>
/// <item><c>GET /api/admin/telegram-bot/today</c> — <see cref="PhoneDayStats"/>: what the bot and the players did in today's business day
///   (Phase 2, V491).</item>
/// <item><c>POST /api/admin/telegram-bot/token</c> {token} — a new token, sealed by this host. 204; 400 <c>not_a_token</c>; 409 <c>no_key</c>;
///   403 <c>step_up_required</c> without a step-up (B6).</item>
/// <item><c>POST /api/admin/telegram-bot/enabled</c> {enabled} — the switch. 204; 409 <c>no_token</c>.</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; a read needs a session. A token is a dangerous write
/// (B6): it needs a step-up too. The token in a request body is
/// read once, sealed, and dropped: no answer, refusal or log line repeats it (this host logs no request body at all).
/// </summary>
public static class AdminTelegramBotEndpoints
{
    public const string Path = "/api/admin/telegram-bot";

    private const string DeniedKey = "telegrambot.denied";

    public static WebApplication MapAdminTelegramBotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(Path + "/today", TodayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/token", SetTokenAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/enabled", SetEnabledAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, TelegramBotAdmin bot, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await bot.ReadAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }

    private static async Task<IResult> TodayAsync(HttpContext http, BackofficeAuth auth, PhoneAdmin phones, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await phones.TodayAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }

    private static async Task<IResult> SetTokenAsync(HttpContext http, BackofficeAuth auth, TelegramBotAdmin bot, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        // A bot's token is a dangerous write (B6): a fresh TOTP code first, before the body (the token) is read at all.
        if (AdminHttp.StepUpRefusal(writer) is { } stepUp)
        {
            return stepUp;
        }

        var request = await ReadBodyAsync<TokenRequest>(http, ct).ConfigureAwait(false);
        return await bot.SetTokenAsync(request?.Token, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false) switch
        {
            TelegramBotAdminOutcome.Done => Results.NoContent(),
            TelegramBotAdminOutcome.NotAToken => AdminHttp.Error(StatusCodes.Status400BadRequest, "not_a_token"),
            TelegramBotAdminOutcome.NoKey => AdminHttp.Error(StatusCodes.Status409Conflict, "no_key"),
            var outcome => throw new InvalidOperationException($"A token change came to {outcome}, which no answer is written for."),
        };
    }

    private static async Task<IResult> SetEnabledAsync(HttpContext http, BackofficeAuth auth, TelegramBotAdmin bot, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadBodyAsync<EnabledRequest>(http, ct).ConfigureAwait(false) is not { Enabled: { } enabled })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await bot.SetEnabledAsync(enabled, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false) switch
        {
            TelegramBotAdminOutcome.Done => Results.NoContent(),
            TelegramBotAdminOutcome.NoToken => AdminHttp.Error(StatusCodes.Status409Conflict, "no_token"),
            var outcome => throw new InvalidOperationException($"A switch came to {outcome}, which no answer is written for."),
        };
    }

    private static async Task<AdminSession?> WriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null || !session.Principal.IsSuperadmin || !AdminHttp.CsrfOk(http, session))
        {
            http.Items[DeniedKey] = session is null ? "unauthenticated" : !session.Principal.IsSuperadmin ? "forbidden" : "csrf";
            return null;
        }

        return session;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static async Task<T?> ReadBodyAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            // The exception's message may quote the body: it is dropped, and so is the body.
            return null;
        }
    }

    public sealed record TokenRequest(string? Token)
    {
        /// <summary>Never shows the token (a record's ToString would).</summary>
        public override string ToString() => "TokenRequest";
    }

    public sealed record EnabledRequest(bool? Enabled);
}
