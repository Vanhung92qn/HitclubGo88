using System.Globalization;
using System.Text.Json;
using Games.Slots;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The slots' page (docs/THIET-KE-MINI-SLOT.md §8, docs/THIET-KE-SLOT-LON.md §9, §19): the board of a span of business days; a game's
/// auto-lose; a big slot's X2 lose lever; an order for a player's next spin; a game's bots and its virtual board. Reads for a session, writes for a superadmin with its CSRF token; audited in <see cref="SlotAdmin"/>.
/// </summary>
public static class AdminSlotEndpoints
{
    public const string BoardPath = "/api/admin/slots/{id:int}/board";
    public const string AutoLosePath = "/api/admin/slots/{id:int}/auto-lose";
    public const string GambleLosePath = "/api/admin/slots/{id:int}/gamble-lose";
    public const string OrderPath = "/api/admin/slots/{id:int}/order";
    public const string BotsPath = "/api/admin/slots/{id:int}/bots";
    public const string VirtualPath = "/api/admin/slots/{id:int}/virtual";
    public const string WatchPath = "/api/admin/slots/watch";

    /// <summary>The widest span of business days a watch reads: a quarter.</summary>
    private const int WatchMostDays = 92;

    public static WebApplication MapAdminSlotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(WatchPath, GetWatchAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BoardPath, GetBoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AutoLosePath, SetAutoLoseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(GambleLosePath, SetGambleLoseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, OrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, CancelOrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BotsPath, SetBotsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(VirtualPath, SetVirtualBoardAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    // A game's virtual jackpot history and top (docs/THIET-KE-SLOT-LON.md §19, VH3), {enabled}: a version of the cc30 family's too (V1129).
    private static async Task<IResult> SetVirtualBoardAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(SlotAdmin.KeepsVirtualBoard(id), http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<BotsRequest>(http, ct).ConfigureAwait(false);
        if (request?.Enabled is not { } enabled)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await slots.SetVirtualBoardAsync((short)id, enabled, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    private static async Task<IResult> SetBotsAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<BotsRequest>(http, ct).ConfigureAwait(false);
        if (request?.Enabled is not { } enabled)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await slots.SetBotsAsync((short)id, enabled, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    // The page's watch (V174): one game, or every mini slot without ?game; the business days from..to, both given.
    private static async Task<IResult> GetWatchAsync(HttpContext http, BackofficeAuth auth, SlotAdmin slots, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        short? game = null;
        if (!string.IsNullOrEmpty(query["game"]))
        {
            if (!int.TryParse(query["game"], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || SlotMachines.Of(id) is null)
            {
                return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
            }

            game = (short)id;
        }

        if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to < from
            || to.DayNumber - from.DayNumber >= WatchMostDays)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await slots.WatchAsync(game, time.GetUtcNow(), from, to, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetBoardAsync(
        int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (SlotMachines.Of(id) is null)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!DateOnly.TryParseExact(http.Request.Query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(http.Request.Query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || !AdminDays.Answers(from, to, AdminDays.Today(calendar, time)))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await slots.BoardAsync((short)id, from, to, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetAutoLoseAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<AutoLoseRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await slots.SetAutoLoseAsync((short)id, request.Bp, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    private static async Task<IResult> SetGambleLoseAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<AutoLoseRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await slots.SetGambleLoseAsync((short)id, request.Bp, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    private static async Task<IResult> OrderAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<OrderRequest>(http, ct).ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.Username))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await slots.OrderAsync((short)id, request.Username.Trim(), request.Symbols, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    private static async Task<IResult> CancelOrderAsync(int id, HttpContext http, BackofficeAuth auth, SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var username = http.Request.Query["username"].ToString();
        if (string.IsNullOrWhiteSpace(username))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await slots.CancelOrderAsync((short)id, username.Trim(), session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? Results.NoContent()
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static IResult Answer(SlotOrderResult result) => result switch
    {
        SlotOrderResult.Ok => Results.NoContent(),
        SlotOrderResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        SlotOrderResult.NoSuchPlayer => AdminHttp.Error(StatusCodes.Status404NotFound, "no_such_player"),
        _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request"),
    };

    private static Task<(AdminSession? Session, IResult? Refused)> WriterAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct) =>
        WriterAsync(SlotMachines.Of(id) is not null, http, auth, ct);

    // Whether the route serves the game is asked last: a stranger learns nothing of which games there are.
    private static async Task<(AdminSession? Session, IResult? Refused)> WriterAsync(bool serves, HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"));
        }

        if (!session.Principal.IsSuperadmin)
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"));
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"));
        }

        return serves ? (session, null) : (null, AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"));
    }

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record AutoLoseRequest(int Bp);

    private sealed record OrderRequest(string? Username, short[]? Symbols);

    private sealed record BotsRequest(bool? Enabled);
}

/// <summary>
/// The slots' admin block (the Slot section, docs/THIET-KE-ADMIN-SLOT.md): the mini and big slots' page (this file), the cc30 family's
/// (AdminCc30SlotEndpoints) and the section's reads (AdminSlotSectionEndpoints).
/// </summary>
internal sealed class SlotsAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<SlotAdmin>();
        builder.Services.AddSingleton<Cc30SlotAdmin>();
        builder.Services.AddSingleton<SlotSectionAdmin>();
    }

    public void MapEndpoints(WebApplication app)
    {
        app.MapAdminSlotEndpoints();
        app.MapAdminCc30SlotEndpoints();
        app.MapAdminSlotSectionEndpoints();
    }
}
