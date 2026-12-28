using System.Globalization;
using System.Text.Json;
using Games.Slots.Cc30;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The cc30 slot family's panel on the slots' page (docs/THIET-KE-SLOT-CC30.md §9): its versions, a game's board over a span of
/// business days, its auto-lose, an order for a player's next paid spin. Reads for a session, writes for a superadmin with its CSRF
/// token, as the mini slots' (<see cref="AdminSlotEndpoints"/>); audited in <see cref="Cc30SlotAdmin"/>.
/// </summary>
public static class AdminCc30SlotEndpoints
{
    public const string GamesPath = "/api/admin/cc30-slots";
    public const string BoardPath = "/api/admin/cc30-slots/{id:int}/board";
    public const string AutoLosePath = "/api/admin/cc30-slots/{id:int}/auto-lose";
    public const string OrderPath = "/api/admin/cc30-slots/{id:int}/order";
    public const string GridsPath = "/api/admin/cc30-slots/{id:int}/grids";

    public static WebApplication MapAdminCc30SlotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(GamesPath, GetGamesAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BoardPath, GetBoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(GridsPath, GetGridsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AutoLosePath, SetAutoLoseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, OrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, CancelOrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>
    /// The family's versions: gid, the service id their client names them by, the orders each takes, and - read in one go from the
    /// database (V962) - their switch, auto-lose, waiting orders and what their pools hold. The page opens with this, and so does
    /// the Auto thua page, which writes the lever through <see cref="AutoLosePath"/>.
    /// </summary>
    private static async Task<IResult> GetGamesAsync(HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var levers = JsonSerializer.Deserialize<List<LeverLine>>(
            await slots.LeversAsync([.. Cc30Slots.All.Select(slot => slot.GameId)], ct).ConfigureAwait(false), AdminHttp.Json) ?? [];
        var byGame = levers.ToDictionary(lever => lever.GameId);
        return Results.Ok(Cc30Slots.All.Select(slot => new GameLine(
            slot.GameId,
            slot.ServiceId,
            byGame.TryGetValue(slot.GameId, out var lever) && lever.Open,
            byGame.TryGetValue(slot.GameId, out var bp) ? bp.AutoLoseBp : 0,
            byGame.TryGetValue(slot.GameId, out var waiting) ? waiting.WaitingOrders : 0,
            byGame.TryGetValue(slot.GameId, out var pool) ? pool.Pool : 0,
            [.. slot.Orders.Select(order => new OrderLine(order.Kind, (short?)order.Tier))])).ToList());
    }

    private static async Task<IResult> GetBoardAsync(
        int id, HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (Cc30Slots.Of(id) is null)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!DateOnly.TryParseExact(http.Request.Query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(http.Request.Query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || !AdminDays.Answers(from, to, AdminDays.Today(calendar, time)))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await slots.BoardAsync((short)id, time.GetUtcNow(), from, to, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>
    /// The grids of the sessions <c>ids</c> names (a comma-separated list, at most <see cref="Cc30SlotAdmin.MostSessions"/> long):
    /// for each, the steps read from the version's own shown by the version itself (<see cref="ICc30Slot.ReadGrid"/>), so the page
    /// is sent cells and nothing of that JSON. <c>steps</c> says how many steps of a session to read, from its first - 1, the paid
    /// spin alone, for the table; more for a session the operator opened.
    /// </summary>
    private static async Task<IResult> GetGridsAsync(int id, HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (Cc30Slots.Of(id) is not { } slot)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var asked = http.Request.Query["ids"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (asked.Length > Cc30SlotAdmin.MostSessions)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var ids = new List<long>(asked.Length);
        foreach (var one in asked)
        {
            if (!long.TryParse(one, CultureInfo.InvariantCulture, out var sessionId) || sessionId <= 0)
            {
                return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
            }

            ids.Add(sessionId);
        }

        var steps = 1;
        if (http.Request.Query.TryGetValue("steps", out var many)
            && (!int.TryParse(many.ToString(), CultureInfo.InvariantCulture, out steps) || steps is < 1 or > Cc30SlotAdmin.MostSteps))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var read = JsonSerializer.Deserialize<List<SessionSteps>>(
            await slots.StepsAsync((short)id, ids, steps, ct).ConfigureAwait(false), AdminHttp.Json) ?? [];
        return Results.Ok(read.Select(session => new SessionLine(
            session.Id,
            [.. session.Steps.Select(step => new StepLine(
                step.Version,
                step.Command,
                step.Won,
                step.JackpotTier,
                step.JackpotWon,
                Grid(slot, step.Shown)))])).ToList());
    }

    /// <summary>The grid of a step, or null for a step that shows none and for a shown this version cannot read back.</summary>
    private static GridLine? Grid(ICc30Slot slot, JsonElement shown)
    {
        try
        {
            return slot.ReadGrid(shown.GetRawText()) is { } grid
                ? new GridLine(grid.Reels, grid.Rows, grid.Cells, grid.Lit, grid.Marks, grid.Free, grid.Gilt ?? [])
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static async Task<IResult> SetAutoLoseAsync(int id, HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, CancellationToken ct)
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

        return Answer(await slots.SetAutoLoseAsync((short)id, request.Bp, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderAsync(int id, HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<OrderRequest>(http, ct).ConfigureAwait(false);
        if (request is not { Kind: { } kind } || string.IsNullOrWhiteSpace(request.Username))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await slots.OrderAsync((short)id, request.Username.Trim(), kind, request.Tier, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelOrderAsync(int id, HttpContext http, BackofficeAuth auth, Cc30SlotAdmin slots, CancellationToken ct)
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

    private static async Task<(AdminSession? Session, IResult? Refused)> WriterAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct)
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

        return Cc30Slots.Of(id) is null ? (null, AdminHttp.Error(StatusCodes.Status404NotFound, "not_found")) : (session, null);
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

    private sealed record GameLine(short GameId, string ServiceId, bool Open, int AutoLoseBp, int WaitingOrders, long Pool, IReadOnlyList<OrderLine> Orders);

    /// <summary>An order kind the version takes, with the jackpot it names (none: null).</summary>
    private sealed record OrderLine(short Kind, short? Tier);

    /// <summary>A line of <c>game.admin_cc30_slot_levers</c> (V962).</summary>
    private sealed record LeverLine(short GameId, bool Open, int AutoLoseBp, int WaitingOrders, long Pool);

    /// <summary>A session of <c>game.admin_cc30_slot_steps</c> (V963), as read from the database.</summary>
    private sealed record SessionSteps(long Id, IReadOnlyList<StepRow> Steps);

    /// <summary>A step of it: its money, and the version's own shown, which only the version reads.</summary>
    private sealed record StepRow(int Version, short Command, long Won, short? JackpotTier, long JackpotWon, JsonElement Shown);

    /// <summary>A session as the page gets it: its steps, each with the grid it showed.</summary>
    private sealed record SessionLine(long Id, IReadOnlyList<StepLine> Steps);

    private sealed record StepLine(int Version, short Command, long Won, short? JackpotTier, long JackpotWon, GridLine? Grid);

    /// <summary>A grid as the page draws it: cells in the version's own symbol codes, the cells a win covers, the sub-symbol's cells.</summary>
    private sealed record GridLine(
        int Reels, int Rows, IReadOnlyList<short> Cells, IReadOnlyList<int> Lit, IReadOnlyList<int> Marks, bool Free, IReadOnlyList<int> Gilt);

    private sealed record AutoLoseRequest(int Bp);

    private sealed record OrderRequest(string? Username, short? Kind, short? Tier);
}
