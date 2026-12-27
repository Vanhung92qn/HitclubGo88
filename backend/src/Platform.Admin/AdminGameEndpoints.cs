using System.Globalization;
using System.Text.Json;
using Games.Aviator;
using Games.BatMon;
using Games.BauCua;
using Games.BauCua.Bonus;
using Games.BauCua.Mini;
using Games.TaiXiu.Classic;
using Games.TaiXiu.Md5;
using Games.TamHoa;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's game open/close (P8 Phase 3):
/// <list type="bullet">
/// <item><c>GET /api/admin/games</c> — every game's switch (open, who/when, note) with the two signals the UI gates
///   "open" on: table-hosted and driven. Needs a session.</item>
/// <item><c>POST /api/admin/games/{id}/switch</c> — {open, note?} opens or closes. Needs a session, a superadmin, the
///   CSRF token and a step-up (B6: 403 <c>step_up_required</c> without one); audited. Opening a game that is table-hosted or has no driver yet is refused 409 (the API is the
///   boundary, not the SPA); closing is always allowed. A flip takes effect from the NEXT round — the running round
///   plays out.</item>
/// </list>
/// </summary>
public static class AdminGameEndpoints
{
    public const string ListPath = "/api/admin/games";
    public const string SwitchPath = "/api/admin/games/{id:int}/switch";
    public const string ResultPath = "/api/admin/games/{id:int}/result";
    public const string TablePath = "/api/admin/games/{id:int}/table";
    public const string TaiXiuBoardPath = "/api/admin/games/{id:int}/taixiu-board";
    public const string TaiXiuDayPath = "/api/admin/games/{id:int}/taixiu-day";
    public const string TaiXiuRoundPath = "/api/admin/games/{id:int}/taixiu-round/{sid:long}";
    public const string AutoLosePath = "/api/admin/games/{id:int}/auto-lose";
    public const string BauCuaResultPath = "/api/admin/games/{id:int}/baucua-result";
    public const string BauCuaTablePath = "/api/admin/games/{id:int}/baucua-table";
    public const string BauCuaDayPath = "/api/admin/games/{id:int}/baucua-day";
    public const string BauCuaRoundPath = "/api/admin/games/{id:int}/baucua-round/{gn:long}";
    public const string XocDiaResultPath = "/api/admin/games/{id:int}/xocdia-result";
    public const string XocDiaTablePath = "/api/admin/games/{id:int}/xocdia-table";
    public const string JackpotPopPath = "/api/admin/games/{id:int}/jackpot-pop";
    public const string BaccaratResultPath = "/api/admin/games/{id:int}/baccarat-result";
    public const string BaccaratTablePath = "/api/admin/games/{id:int}/baccarat-table";
    public const string RongHoKtekResultPath = "/api/admin/games/{id:int}/rongho-result";
    public const string RongHoKtekTablePath = "/api/admin/games/{id:int}/rongho-table";
    public const string AviatorTablePath = "/api/admin/games/{id:int}/aviator-table";
    public const string AviatorCrashPath = "/api/admin/games/{id:int}/aviator-crash";
    public const string AviatorCrashNowPath = "/api/admin/games/{id:int}/aviator-crash-now";
    public const string AviatorDayPath = "/api/admin/games/{id:int}/aviator-day";
    public const string AviatorRoundPath = "/api/admin/games/{id:int}/aviator-round/{gn:long}";
    public const string LoDeBoardPath = "/api/admin/games/{id:int}/lode-board";

    /// <summary>Lô Đề's game with a board: Lô Đề (302), whose results are the state's.</summary>
    private const int LoDeClassicGameId = 302;

    /// <summary>
    /// Baccarat's versions with a board: the ones the family BANKS — Kim Tài 420 and Classic 2420 (<see cref="Games.Baccarat.BaccaratVariants.Has"/>,
    /// docs/THIET-KE-BACCARAT.md; the live versions wait for the live stream and are not here). One board a version, by the gid in the
    /// path: game.baccarat_admin_table takes the game id, and so does every row the set result writes, so a version's call never reaches
    /// another's rounds. 🔴 A gid outside the family is 404 before anything is read or written — a pending override laid on a game no
    /// Baccarat host reads would sit there forever (CLAUDE.md rule 16: a brake that cannot tell closes). The writes answer it AFTER the
    /// superadmin and CSRF checks, as every other set-result endpoint does: who may not write learns nothing about which gids there are.
    /// </summary>
    private static bool IsBaccarat(int id) => IsGameId(id) && Games.Baccarat.BaccaratVariants.Has((short)id);

    /// <summary>
    /// Rồng Hổ's version with a board: the Ktek bundle alone (2507, one table, one game). The Dual bundle 507 left this line with
    /// cleanup 2E, and Rồng Hổ Live 320's results come from the live source, not from here.
    /// </summary>
    private const int RongHoKtekGameId = 2507;

    private const int MaxNoteLength = 500;

    /// <summary>
    /// Whether a route's game id fits the smallint every store takes it as. Past it the cast wraps onto another game ((short)65552 is 16):
    /// a handler that hands the id on without first matching it to a gid of its own refuses it here, as not found, before anything is read.
    /// </summary>
    private static bool IsGameId(int id) => id is >= short.MinValue and <= short.MaxValue;

    /// <summary>
    /// The shell's own, whichever games a line serves: every game's switch, a game's auto-lose (the Auto thua page) and a jackpot's pop
    /// (Games/Jackpot). Each game's own endpoints are its admin block's (<see cref="IAdminModule"/>, at the end of this file).
    /// </summary>
    public static WebApplication MapAdminGameEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ListPath, ListAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SwitchPath, SetSwitchAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AutoLosePath, GetAutoLoseAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AutoLosePath, SetAutoLoseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(JackpotPopPath, PopJackpotAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Tài Xỉu's set result and live table (gid 100, and the portals' Tài Xỉu MD5, 2100); both pages' board, day and rounds (V970, V971).</summary>
    public static WebApplication MapAdminTaiXiuEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ResultPath, GetResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TablePath, GetTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TaiXiuBoardPath, GetTaiXiuBoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TaiXiuDayPath, GetTaiXiuDayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TaiXiuRoundPath, GetTaiXiuRoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Bầu Cua's set result and board.</summary>
    public static WebApplication MapAdminBauCuaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BauCuaTablePath, GetBauCuaTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BauCuaDayPath, GetBauCuaDayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BauCuaRoundPath, GetBauCuaRoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BauCuaResultPath, GetBauCuaResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BauCuaResultPath, SetBauCuaResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(BauCuaResultPath, ClearBauCuaResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Xóc Đĩa's set result and board.</summary>
    public static WebApplication MapAdminXocDiaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(XocDiaTablePath, GetXocDiaTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(XocDiaResultPath, GetXocDiaResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(XocDiaResultPath, SetXocDiaResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(XocDiaResultPath, ClearXocDiaResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Baccarat's set result and board.</summary>
    public static WebApplication MapAdminBaccaratEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BaccaratTablePath, GetBaccaratTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BaccaratResultPath, GetBaccaratResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BaccaratResultPath, SetBaccaratResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(BaccaratResultPath, ClearBaccaratResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Rồng Hổ Ktek's set result and board.</summary>
    public static WebApplication MapAdminRongHoKtekEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(RongHoKtekTablePath, GetRongHoKtekTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RongHoKtekResultPath, GetRongHoKtekResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RongHoKtekResultPath, SetRongHoKtekResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(RongHoKtekResultPath, ClearRongHoKtekResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Aviator's crash lever, board, day and rounds, for every version (AviatorVersions), each on its own numbers.</summary>
    public static WebApplication MapAdminAviatorEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(AviatorTablePath, GetAviatorTableAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AviatorCrashPath, SetAviatorCrashAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(AviatorCrashPath, ClearAviatorCrashAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AviatorCrashNowPath, CrashAviatorNowAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AviatorDayPath, GetAviatorDayAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AviatorRoundPath, GetAviatorRoundAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Lô Đề's board.</summary>
    public static WebApplication MapAdminLoDeEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(LoDeBoardPath, GetLoDeBoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ListAsync(HttpContext http, BackofficeAuth auth, GameAdmin games, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var rows = await games.ListAsync(ct).ConfigureAwait(false);
        var items = rows
            .Select(r => new GameDto(r.GameId, r.Open, r.ChangedAt, r.ChangedBy, r.Note, r.TableHosted, r.Driven, r.LastDealerRoundAt))
            .ToArray();
        return TypedResults.Ok(new GamesResponse(items));
    }

    private static async Task<IResult> SetSwitchAsync(int id, HttpContext http, BackofficeAuth auth, GameAdmin games, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        // A game's switch is a dangerous write (B6): a fresh TOTP code first.
        if (AdminHttp.StepUpRefusal(session) is { } stepUp)
        {
            return stepUp;
        }

        SetSwitchRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetSwitchRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Open is null || (request.Note is { Length: > MaxNoteLength }))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await games.SetAsync(
            (short)id, request.Open.Value, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            GameSwitchResult.Ok => TypedResults.Ok(new SwitchResponse(outcome.Row!.Open, outcome.Changed)),
            GameSwitchResult.NotOpenable => AdminHttp.Error(StatusCodes.Status409Conflict, "not_openable", outcome.Reason),
            _ => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
        };
    }

    // ---- Set-result (chỉnh cầu, level 2): the live table, and pre-setting the dice of the current round, gated off real bettors; audited. ----

    private static async Task<IResult> GetTableAsync(int id, HttpContext http, BackofficeAuth auth, GameResultAdmin results, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await results.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetTaiXiuBoardAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, GameResultAdmin results, TaiXiuMd5Admin md5, CancellationToken ct) =>
        await TaiXiuReadAsync(
            id, http, auth, games,
            async game => game == TaiXiuMd5Game.GameId
                ? await md5.PageAsync(game, ct).ConfigureAwait(false)
                : await results.BoardAsync(game, ct).ConfigureAwait(false),
            ct).ConfigureAwait(false);

    private static async Task<IResult> GetTaiXiuDayAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, GameResultAdmin results, BusinessCalendar calendar, TimeProvider time,
        CancellationToken ct) =>
        await TaiXiuReadAsync(
            id, http, auth, games,
            async game => await results.DayAsync(game, calendar.StartOf(AdminDays.Today(calendar, time)), ct).ConfigureAwait(false),
            ct).ConfigureAwait(false);

    private static async Task<IResult> GetTaiXiuRoundAsync(
        int id, long sid, HttpContext http, BackofficeAuth auth, PortalGames games, GameResultAdmin results, TaiXiuMd5Admin md5, CancellationToken ct) =>
        await TaiXiuReadAsync(
            id, http, auth, games,
            game => game == TaiXiuMd5Game.GameId ? md5.RoundAsync(game, sid, ct) : results.RoundAsync(game, sid, ct),
            ct).ConfigureAwait(false);

    /// <summary>
    /// A read of a Tài Xỉu's page: a session; Tài Xỉu 100, or Tài Xỉu MD5 where this portal's hosts serve it; what is not there is 404.
    /// </summary>
    private static async Task<IResult> TaiXiuReadAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, Func<short, Task<string?>> read, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var paged = id == TaiXiuClassicGame.GameId || (id == TaiXiuMd5Game.GameId && games.Serves(TaiXiuMd5Game.GameId));
        var json = paged ? await read((short)id).ConfigureAwait(false) : null;
        return json is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(json, "application/json");
    }

    private static async Task<IResult> GetResultAsync(int id, HttpContext http, BackofficeAuth auth, GameResultAdmin results, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new ResultResponse(ToDto(await results.PendingAsync((short)id, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetResultAsync(int id, HttpContext http, BackofficeAuth auth, GameResultAdmin results, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        SetResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || !IsFace(request.Die1) || !IsFace(request.Die2) || !IsFace(request.Die3) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await results.SetAsync(
            (short)id, request.Die1!.Value, request.Die2!.Value, request.Die3!.Value,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            GameResultSetResult.Ok => TypedResults.Ok(new ResultResponse(ToDto(outcome.Pending))),
            GameResultSetResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "real_bettor"),
        };
    }

    private static async Task<IResult> ClearResultAsync(int id, HttpContext http, BackofficeAuth auth, GameResultAdmin results, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        var cleared = await results.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Auto thua (auto-lose, standing per game): a toggle page apart from set-result; superadmin + CSRF; audited. ----

    private static async Task<IResult> GetAutoLoseAsync(int id, HttpContext http, BackofficeAuth auth, GameAutoLoseAdmin autoLose, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new AutoLoseResponse(await autoLose.GetAsync((short)id, ct).ConfigureAwait(false)));
    }

    private static async Task<IResult> SetAutoLoseAsync(int id, HttpContext http, BackofficeAuth auth, GameAutoLoseAdmin autoLose, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        SetAutoLoseRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetAutoLoseRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Percent is not (>= 0 and <= 100))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var percent = await autoLose.SetAsync(
            (short)id, request.Percent.Value, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new AutoLoseResponse(percent));
    }

    // ---- Bầu Cua set-result (chỉnh cầu, three animals eid 0..5) + jackpot pop (nổ hũ): superadmin + CSRF; audited. ----

    private static async Task<IResult> GetBauCuaTableAsync(int id, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await baucua.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    // The business day so far, from its start by the business calendar (CLAUDE.md rule 14).
    private static async Task<IResult> GetBauCuaDayAsync(
        int id, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await baucua.DayAsync((short)id, since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history or its search.
    private static async Task<IResult> GetBauCuaRoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var round = IsGameId(id) && gn >= 1 ? await baucua.RoundAsync((short)id, gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    private static async Task<IResult> GetBauCuaResultAsync(int id, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new BauCuaResultResponse(ToBauCuaDto(await baucua.PendingAsync((short)id, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetBauCuaResultAsync(int id, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        SetBauCuaResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetBauCuaResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || !IsAnimal(request.Die1) || !IsAnimal(request.Die2) || !IsAnimal(request.Die3) || request.Note is { Length: > MaxNoteLength }
            || !TryBauCuaCells((short)id, request.Cells, out var cells))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await baucua.SetAsync(
            (short)id, request.Die1!.Value, request.Die2!.Value, request.Die3!.Value, cells,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            BauCuaResultSetResult.Ok => TypedResults.Ok(new BauCuaResultResponse(ToBauCuaDto(outcome.Pending))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearBauCuaResultAsync(int id, HttpContext http, BackofficeAuth auth, BauCuaResultAdmin baucua, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        var cleared = await baucua.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Xóc Đĩa set-cầu (four coins 0/1) per ROOM + table; superadmin + CSRF; audited. ----

    private static async Task<IResult> GetXocDiaTableAsync(int id, int room, HttpContext http, BackofficeAuth auth, XocDiaResultAdmin xocdia, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (room < 0 || room > XocDiaResultAdmin.MostRoomOf(id))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await xocdia.TableAsync((short)id, (short)room, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetXocDiaResultAsync(int id, int room, HttpContext http, BackofficeAuth auth, XocDiaResultAdmin xocdia, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (room < 0 || room > XocDiaResultAdmin.MostRoomOf(id))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return TypedResults.Ok(new XocDiaResultResponse(ToXocDiaDto(await xocdia.PendingAsync((short)id, (short)room, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetXocDiaResultAsync(int id, int room, HttpContext http, BackofficeAuth auth, XocDiaResultAdmin xocdia, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        SetXocDiaResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetXocDiaResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || room < 0 || room > XocDiaResultAdmin.MostRoomOf(id) || !IsCoin(request.Coin1) || !IsCoin(request.Coin2) || !IsCoin(request.Coin3) || !IsCoin(request.Coin4) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await xocdia.SetAsync(
            (short)id, (short)room, request.Coin1!.Value, request.Coin2!.Value, request.Coin3!.Value, request.Coin4!.Value,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            XocDiaResultSetResult.Ok => TypedResults.Ok(new XocDiaResultResponse(ToXocDiaDto(outcome.Pending))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearXocDiaResultAsync(int id, int room, HttpContext http, BackofficeAuth auth, XocDiaResultAdmin xocdia, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        if (room < 0 || room > XocDiaResultAdmin.MostRoomOf(id))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await xocdia.ClearAsync((short)id, (short)room, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    private static async Task<IResult> PopJackpotAsync(int id, HttpContext http, BackofficeAuth auth, JackpotPopAdmin jackpot, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsGameId(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        PopJackpotRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<PopJackpotRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // Tài Xỉu pops on a side, 1 Tài or 2 Xỉu; Aviator, every version, and Bầu Cua Mini 4012, on gate 0 alone: every bet of the
        // round — Mini's shares go by a player's TOTAL stake, not by an animal (the lead, 2026-12-27); Bát Môn on its eight
        // gates, 0..7 (the client's eid less 100); Tam Hoa on its three, 1..3 (the client's eid); Xóc Đĩa 2009 in its Phoenix room 9 alone,
        // on gate 7, "the bowl's gate" — the close pops it on the gate of the bowl as it ends (V803) —; Live Tài Xỉu 2305 on a side, 1..2, and
        // Live Xóc Đĩa 2306 on a gate, 1..7 (V811); the others on eid 0..5, Xóc Đĩa per room.
        var phoenix = id == XocDiaSevenGatesJackpotRoom.GameId;
        var gateOk = id == JackpotPopAdmin.TaiXiuGameId
            ? request?.Gate is 1 or 2 && request.Room is null
            : AviatorVersions.Find(id) is not null
            ? request?.Gate == 0 && request.Room is null
            : id == BauCuaMiniGame.GameId
            ? request?.Gate == BauCuaMiniGame.JackpotGate && request.Room is null
            : id == BatMonGame.GameId
            ? request?.Gate is >= 0 and <= 7 && request.Room is null
            : id == TamHoaGame.GameId
            ? request?.Gate is >= 1 and <= 3 && request.Room is null
            : LiveJackpotAdmin.Gates(id) is > 0 and var liveGates
            ? request?.Gate >= 1 && request.Gate <= liveGates && request.Room is null
            : phoenix
            ? request?.Gate == XocDiaSevenGatesJackpotRoom.BowlGate && request.Room == XocDiaSevenGatesJackpotRoom.Room
            : request?.Gate is >= 0 and <= 5 && request.Room is null or (>= 0 and <= 5);
        if (request?.Gate is null || !gateOk || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await jackpot.AskAsync(
            (short)id, request.Gate.Value, request.Room, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return result.Result switch
        {
            JackpotPopAskResult.Asked => TypedResults.Ok(new JackpotPopResponse("asked", null, result.Gn)),
            JackpotPopAskResult.NotAsked => TypedResults.Ok(new JackpotPopResponse("not_asked", result.Refused, result.Gn)),
            JackpotPopAskResult.UnknownGame => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    // ---- Aviator's crash (for the round running: before its flight, or moved in flight) + table; superadmin + CSRF; audited. ----

    private static async Task<IResult> GetAviatorTableAsync(int id, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        // It shows the crash of a round in flight, before it happens: only who may move it.
        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        // Every Aviator version has a board, each its own rounds (AviatorVersions): Classic's 2506.
        if (AviatorVersions.Find(id) is null)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await aviator.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    // The business day so far: who bet, what each one won or lost. Superadmin, as the board: a round's bets beside its crash.
    private static async Task<IResult> GetAviatorDayAsync(
        int id, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var refused = await AviatorBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await aviator.DayAsync((short)id, since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history.
    private static async Task<IResult> GetAviatorRoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, CancellationToken ct)
    {
        var refused = await AviatorBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var round = gn >= 1 ? await aviator.RoundAsync((short)id, gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    // The board's gate: a session, a superadmin, an Aviator version's gid; null when the read may go on.
    private static async Task<IResult?> AviatorBoardRefusalAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct)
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

        return AviatorVersions.Find(id) is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : null;
    }

    private static async Task<IResult> SetAviatorCrashAsync(int id, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, CancellationToken ct)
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

        // The version's own numbers: its curve and its ceiling (Sun Phung ×100; Classic ×900, ordinary rounds held below its jackpot).
        if (AviatorVersions.Find(id) is not { } version)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetAviatorCrashRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetAviatorCrashRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.CrashRate is not { } rate || !CrashLevers.IsCrashRate(rate, version) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await aviator.SetAsync(
            (short)id, version.Curve, rate, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return AviatorCrashAnswer(outcome);
    }

    // The bird in flight, crashed about a second and a quarter from now. fromRate null: it crashes sooner on its own, left as it is.
    private static async Task<IResult> CrashAviatorNowAsync(int id, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, CancellationToken ct)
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

        if (AviatorVersions.Find(id) is not { } version)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return AviatorCrashAnswer(await aviator.CrashNowAsync(
            (short)id, version, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static IResult AviatorCrashAnswer(AviatorCrashSetOutcome outcome) =>
        outcome.Result switch
        {
            AviatorCrashSetResult.Waiting => TypedResults.Ok(new AviatorCrashResponse("ground", outcome.Gn, null, null)),
            AviatorCrashSetResult.Moved => TypedResults.Ok(new AviatorCrashResponse("flight", outcome.Gn, outcome.FromRate, outcome.CrashRate)),
            AviatorCrashSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            AviatorCrashSetResult.TooSoon => AdminHttp.Error(StatusCodes.Status409Conflict, "soon"),
            AviatorCrashSetResult.Jackpot => AdminHttp.Error(StatusCodes.Status409Conflict, "jackpot"),
            // The database's ceiling is not this host's: said so, not as a closed round.
            AviatorCrashSetResult.Rate => AdminHttp.Error(StatusCodes.Status409Conflict, "rate"),
            AviatorCrashSetResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            _ => throw new InvalidOperationException($"No answer for {outcome.Result}."),
        };

    private static async Task<IResult> ClearAviatorCrashAsync(int id, HttpContext http, BackofficeAuth auth, AviatorCrashAdmin aviator, CancellationToken ct)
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

        if (AviatorVersions.Find(id) is null)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await aviator.ClearAsync((short)id, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Lô Đề: the board of 302 or, on a portal that serves it, 2303 (a span of business days). ----

    private static async Task<IResult> GetLoDeBoardAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, LoDeResultAdmin lode, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != LoDeClassicGameId && !(id == LoDeMd5ResultAdmin.GameId && games.Serves(LoDeMd5ResultAdmin.GameId)))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!DateOnly.TryParseExact(http.Request.Query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(http.Request.Query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || !AdminDays.Answers(from, to, AdminDays.Today(calendar, time)))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await lode.BoardAsync((short)id, from, to, ct).ConfigureAwait(false), "application/json");
    }

    // ---- Baccarat set-result (chỉnh cầu: a class of coup — winner 1..3, a pair on each hand or not); superadmin + CSRF; audited. ----

    private static async Task<IResult> GetBaccaratTableAsync(int id, HttpContext http, BackofficeAuth auth, BaccaratResultAdmin baccarat, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsBaccarat(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await baccarat.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetBaccaratResultAsync(int id, HttpContext http, BackofficeAuth auth, BaccaratResultAdmin baccarat, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!IsBaccarat(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new BaccaratResultResponse(ToBaccaratDto(await baccarat.PendingAsync((short)id, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetBaccaratResultAsync(int id, HttpContext http, BackofficeAuth auth, BaccaratResultAdmin baccarat, CancellationToken ct)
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

        if (!IsBaccarat(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetBaccaratResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetBaccaratResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Winner: >= 1 and <= 3, PlayerPair: { } playerPair, BankerPair: { } bankerPair } || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await baccarat.SetAsync(
            (short)id, request.Winner.Value, playerPair, bankerPair,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            BaccaratResultSetResult.Ok => TypedResults.Ok(new BaccaratResultResponse(ToBaccaratDto(outcome.Pending))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearBaccaratResultAsync(int id, HttpContext http, BackofficeAuth auth, BaccaratResultAdmin baccarat, CancellationToken ct)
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

        if (!IsBaccarat(id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await baccarat.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Rồng Hổ Ktek set result (a coup kind 0..4, or the two cards 0..51) + table; superadmin + CSRF; audited. ----

    private static async Task<IResult> GetRongHoKtekTableAsync(int id, HttpContext http, BackofficeAuth auth, RongHoKtekResultAdmin rongho, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RongHoKtekGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await rongho.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetRongHoKtekResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoKtekResultAdmin rongho, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RongHoKtekGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new RongHoKtekResultResponse(ToRongHoKtekDto(await rongho.PendingAsync((short)id, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetRongHoKtekResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoKtekResultAdmin rongho, CancellationToken ct)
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

        if (id != RongHoKtekGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetRongHoKtekResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetRongHoKtekResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // Exactly one choice: a coup kind alone, or both cards alone.
        var byKind = request?.CoupKind is >= 0 and <= 4 && request.DragonCard is null && request.TigerCard is null;
        var byCards = request?.CoupKind is null && IsRongHoCard(request?.DragonCard) && IsRongHoCard(request?.TigerCard);
        if (request is null || !(byKind || byCards) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await rongho.SetAsync(
            (short)id, request.CoupKind, request.DragonCard, request.TigerCard,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        // The set is for the round running: refused between two rounds or in its last second ("closed"), and while the round
        // has a jackpot ask ("popping") — 2507 has no jackpot, so only the family's older versions ever meet that one.
        return outcome.Result switch
        {
            RongHoKtekResultSetResult.Ok => TypedResults.Ok(new RongHoKtekResultResponse(ToRongHoKtekDto(outcome.Pending), outcome.Gn)),
            RongHoKtekResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            RongHoKtekResultSetResult.Popping => AdminHttp.Error(StatusCodes.Status409Conflict, "popping"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearRongHoKtekResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoKtekResultAdmin rongho, CancellationToken ct)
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

        if (id != RongHoKtekGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await rongho.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    private static bool IsRongHoCard(int? value) => value is >= 0 and <= 51;

    private static RongHoKtekResultDto? ToRongHoKtekDto(RongHoKtekResultOverrideRow? row) =>
        row is null ? null : new RongHoKtekResultDto(row.CoupKind, row.DragonCard, row.TigerCard, row.CreatedBy, row.CreatedAt, row.Note);

    private static BaccaratResultDto? ToBaccaratDto(BaccaratResultOverrideRow? row) =>
        row is null ? null : new BaccaratResultDto(row.Winner, row.PlayerPair, row.BankerPair, row.CreatedBy, row.CreatedAt, row.Note);

    private static bool IsAnimal(int? value) => value is >= 0 and <= 5;

    private static BauCuaResultDto? ToBauCuaDto(BauCuaResultOverrideRow? row) =>
        row is null
            ? null
            : new BauCuaResultDto(
                row.Die1, row.Die2, row.Die3, row.CreatedBy, row.CreatedAt, row.Note,
                [.. row.Cells.Select(cell => new BauCuaCellDto(cell.Gate, cell.Dice, cell.Payout))]);

    /// <summary>
    /// The bonus cells a set carries (V956): as many as the version's table lights a round, each on its own gate, naming 1 to 3 dice,
    /// paying what the version allows — or nothing, to be drawn from the table at the close. A version without cells takes none.
    /// </summary>
    private static bool TryBauCuaCells(short gameId, IReadOnlyList<BauCuaCellDto>? sent, out IReadOnlyList<BauCuaOverrideCell> cells)
    {
        cells = [];
        if (sent is null || sent.Count == 0)
        {
            return true;
        }

        if (gameId != BauCuaBonusGame.GameId)
        {
            return false;
        }

        var table = BauCuaBonusGame.Table;
        if (sent.Count != table.CellsPerRound || sent.Select(cell => cell.Gate).Distinct().Count() != sent.Count)
        {
            return false;
        }

        foreach (var cell in sent)
        {
            // A payout must be one the version's table gives for that many dice; left out, the table must have a line to draw from.
            // Not a number of its own: the version's gate limits were admitted at the table's own highest return
            // (GateLimits(limits, highestReturn)), so a cell paying beyond the table would pay what no bet was taken under.
            if (!Gates.IsValid(cell.Gate) || cell.Dice is < 1 or > 3
                || !table.Rows.Any(row => row.Dice == cell.Dice && (cell.Payout is not { } payout || row.Payout == payout)))
            {
                return false;
            }
        }

        cells = [.. sent.Select(cell => new BauCuaOverrideCell(cell.Gate, cell.Dice, cell.Payout))];
        return true;
    }

    private static bool IsCoin(int? value) => value is 0 or 1;

    private static XocDiaResultDto? ToXocDiaDto(XocDiaResultOverrideRow? row) =>
        row is null ? null : new XocDiaResultDto(row.Room, row.Coin1, row.Coin2, row.Coin3, row.Coin4, row.CreatedBy, row.CreatedAt, row.Note);

    private static bool IsFace(int? value) => value is >= 1 and <= 6;

    private static ResultDto? ToDto(GameResultOverrideRow? row) =>
        row is null ? null : new ResultDto(row.Die1, row.Die2, row.Die3, row.CreatedBy, row.CreatedAt, row.Note);

    public sealed record GameDto(short Id, bool Open, DateTimeOffset ChangedAt, string ChangedBy, string? Note, bool TableHosted, bool Driven, DateTimeOffset? LastDealerRoundAt);

    public sealed record GamesResponse(IReadOnlyList<GameDto> Items);

    public sealed record SetSwitchRequest(bool? Open, string? Note);

    public sealed record SwitchResponse(bool Open, bool Changed);

    public sealed record SetResultRequest(int? Die1, int? Die2, int? Die3, string? Note);

    public sealed record ResultDto(int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record ResultResponse(ResultDto? Result);

    public sealed record ClearResultResponse(bool Cleared);

    public sealed record SetAutoLoseRequest(int? Percent);

    public sealed record AutoLoseResponse(int Percent);

    public sealed record SetBauCuaResultRequest(int? Die1, int? Die2, int? Die3, string? Note, IReadOnlyList<BauCuaCellDto>? Cells);

    /// <summary>A bonus cell of a set: the gate it lights, the dice it names, what it pays — null to let the close draw it (V956).</summary>
    public sealed record BauCuaCellDto(int Gate, int Dice, int? Payout);

    public sealed record BauCuaResultDto(
        int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note, IReadOnlyList<BauCuaCellDto> Cells);

    public sealed record BauCuaResultResponse(BauCuaResultDto? Result);

    public sealed record SetXocDiaResultRequest(int? Coin1, int? Coin2, int? Coin3, int? Coin4, string? Note);

    public sealed record XocDiaResultDto(int Room, int Coin1, int Coin2, int Coin3, int Coin4, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record XocDiaResultResponse(XocDiaResultDto? Result);

    public sealed record PopJackpotRequest(int? Gate, int? Room, string? Note);

    /// <summary><paramref name="Reason"/>: why the ask was not asked (JackpotPopAsked.Refused); <paramref name="Gn"/>: its round.</summary>
    public sealed record JackpotPopResponse(string Status, string? Reason = null, long? Gn = null);

    public sealed record SetAviatorCrashRequest(int? CrashRate, string? Note);

    public sealed record AviatorCrashResponse(string Phase, long? Gn, int? FromRate, int? CrashRate);

    public sealed record SetBaccaratResultRequest(int? Winner, bool? PlayerPair, bool? BankerPair, string? Note);

    public sealed record BaccaratResultDto(int Winner, bool PlayerPair, bool BankerPair, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record BaccaratResultResponse(BaccaratResultDto? Result);

    public sealed record SetRongHoKtekResultRequest(int? CoupKind, int? DragonCard, int? TigerCard, string? Note);

    public sealed record RongHoKtekResultDto(int? CoupKind, int? DragonCard, int? TigerCard, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record RongHoKtekResultResponse(RongHoKtekResultDto? Result, long? Gn = null);
}

// The admin blocks of the games whose endpoints are mapped above (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3 item 6, step B3): each its back-office
// service and its endpoints. Step C moves each, with its endpoints, to its line.

/// <summary>Tài Xỉu's admin block: its back-office service and endpoints.</summary>
internal sealed class TaiXiuAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<GameResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminTaiXiuEndpoints();
}

/// <summary>Bầu Cua's admin block: its back-office service and endpoints.</summary>
internal sealed class BauCuaAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<BauCuaResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminBauCuaEndpoints();
}

/// <summary>Xóc Đĩa's admin block: its back-office service and endpoints.</summary>
internal sealed class XocDiaAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<XocDiaResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminXocDiaEndpoints();
}

/// <summary>Baccarat's admin block: its back-office service and endpoints.</summary>
internal sealed class BaccaratAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<BaccaratResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminBaccaratEndpoints();
}

/// <summary>Rồng Hổ Ktek's admin block: its back-office service and endpoints.</summary>
internal sealed class RongHoKtekAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<RongHoKtekResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminRongHoKtekEndpoints();
}

/// <summary>Aviator's admin block: its back-office service and endpoints.</summary>
internal sealed class AviatorAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<AviatorCrashAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminAviatorEndpoints();
}

/// <summary>Lô Đề's admin block: its back-office service and endpoints.</summary>
internal sealed class LoDeAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<LoDeResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminLoDeEndpoints();
}
