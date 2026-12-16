using System.Globalization;
using System.Text.Json;
using Games.Aviator;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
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
    public const string AutoLosePath = "/api/admin/games/{id:int}/auto-lose";
    public const string BauCuaResultPath = "/api/admin/games/{id:int}/baucua-result";
    public const string BauCuaTablePath = "/api/admin/games/{id:int}/baucua-table";
    public const string XocDiaResultPath = "/api/admin/games/{id:int}/xocdia-result";
    public const string XocDiaTablePath = "/api/admin/games/{id:int}/xocdia-table";
    public const string JackpotPopPath = "/api/admin/games/{id:int}/jackpot-pop";
    public const string BaccaratResultPath = "/api/admin/games/{id:int}/baccarat-result";
    public const string BaccaratTablePath = "/api/admin/games/{id:int}/baccarat-table";
    public const string RouletteResultPath = "/api/admin/games/{id:int}/roulette-result";
    public const string RouletteTablePath = "/api/admin/games/{id:int}/roulette-table";
    public const string KenoTablePath = "/api/admin/games/{id:int}/keno-table";
    public const string KenoPreviewPath = "/api/admin/games/{id:int}/keno-preview";
    public const string KenoBestPath = "/api/admin/games/{id:int}/keno-best";
    public const string KenoResultPath = "/api/admin/games/{id:int}/keno-result";
    public const string KenoJackpotPath = "/api/admin/games/{id:int}/keno-jackpot";
    public const string RongHoResultPath = "/api/admin/games/{id:int}/rongho-result";
    public const string RongHoTablePath = "/api/admin/games/{id:int}/rongho-table";
    public const string AviatorTablePath = "/api/admin/games/{id:int}/aviator-table";
    public const string AviatorCrashPath = "/api/admin/games/{id:int}/aviator-crash";
    public const string AviatorDayPath = "/api/admin/games/{id:int}/aviator-day";
    public const string AviatorRoundPath = "/api/admin/games/{id:int}/aviator-round/{gn:long}";
    public const string SunRongTablePath = "/api/admin/games/{id:int}/sunrong-table";
    public const string SunRongResultPath = "/api/admin/games/{id:int}/sunrong-result";
    public const string SunRongDayPath = "/api/admin/games/{id:int}/sunrong-day";
    public const string SunRongRoundPath = "/api/admin/games/{id:int}/sunrong-round/{gn:long}";
    public const string QilinTablePath = "/api/admin/games/{id:int}/qilin-table";
    public const string QilinResultPath = "/api/admin/games/{id:int}/qilin-result";
    public const string QilinDayPath = "/api/admin/games/{id:int}/qilin-day";
    public const string QilinRoundPath = "/api/admin/games/{id:int}/qilin-round/{gn:long}";
    public const string LoDeBoardPath = "/api/admin/games/{id:int}/lode-board";
    public const string LoDeResultPath = "/api/admin/games/{id:int}/lode-result";
    public const string LoDeExposurePath = "/api/admin/games/{id:int}/lode-exposure";
    public const string XengResultPath = "/api/admin/games/{id:int}/xeng-result";
    public const string XengTablePath = "/api/admin/games/{id:int}/xeng-table";

    /// <summary>Lô Đề's games with a board: Lô Đề (302) and Lô Đề Nhanh (303); only 303's results are set (302's are the state's).</summary>
    private const int LoDeClassicGameId = 302;
    private const int LoDeSieuTocGameId = 303;

    /// <summary>Lô Đề Nhanh's streams, their seconds (LoDeSieuTocOptions.Production): a set result names one.</summary>
    private static readonly string[] LoDeStreams = ["60", "180", "300"];

    /// <summary>Rồng Hổ's gid: its set result and board answer for it alone (one table, one game).</summary>
    private const int RongHoGameId = 507;

    /// <summary>Sun Rồng's gid: its set result (a colour) and board answer for it alone.</summary>
    private const int SunRongGameId = 501;

    /// <summary>Kỳ Lân's gid: its set result (a tile, three alike or not) and board answer for it alone.</summary>
    private const int QilinGameId = 508;

    /// <summary>Baccarat's versions with a board: Kim Tài alone (docs/THIET-KE-BACCARAT.md — the live versions wait for the live stream).</summary>
    private const int BaccaratKimTaiGameId = 420;

    /// <summary>Roulette's versions with a board and a set result: 3D alone (docs/THIET-KE-ROULETTE.md §4.13).</summary>
    private const int RouletteThreeDGameId = 427;

    /// <summary>Xèng's versions with a board and a set result: Xèng Tài Xỉu alone (docs/THIET-KE-XENG.md §4.11).</summary>
    private const int XengTaiXiuGameId = 404;

    /// <summary>Keno's versions with a board and a set result: gid 415 alone (docs/THIET-KE-KENO.md §4.13).</summary>
    private const int KenoGameId = 415;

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

    /// <summary>Tài Xỉu's set result and live table (gid 100, and the portals' Tài Xỉu MD5, 2100).</summary>
    public static WebApplication MapAdminTaiXiuEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ResultPath, GetResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TablePath, GetTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Bầu Cua's set result and board.</summary>
    public static WebApplication MapAdminBauCuaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BauCuaTablePath, GetBauCuaTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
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

    /// <summary>Rồng Hổ's set result and board.</summary>
    public static WebApplication MapAdminRongHoEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(RongHoTablePath, GetRongHoTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RongHoResultPath, GetRongHoResultAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RongHoResultPath, SetRongHoResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(RongHoResultPath, ClearRongHoResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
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

    /// <summary>Roulette's set result and board.</summary>
    public static WebApplication MapAdminRouletteEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(RouletteTablePath, GetRouletteTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RouletteResultPath, SetRouletteResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(RouletteResultPath, ClearRouletteResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Keno's set result, board, preview, best draw and jackpot pop.</summary>
    public static WebApplication MapAdminKenoEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(KenoTablePath, GetKenoTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(KenoPreviewPath, GetKenoPreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(KenoBestPath, GetKenoBestAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(KenoResultPath, SetKenoResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(KenoResultPath, ClearKenoResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(KenoJackpotPath, PopKenoJackpotAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Aviator's crash lever, board, day and rounds, for every version (AviatorVersions), each on its own numbers.</summary>
    public static WebApplication MapAdminAviatorEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(AviatorTablePath, GetAviatorTableAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AviatorCrashPath, SetAviatorCrashAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(AviatorCrashPath, ClearAviatorCrashAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AviatorDayPath, GetAviatorDayAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AviatorRoundPath, GetAviatorRoundAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Sun Rồng's set result, board, day and rounds.</summary>
    public static WebApplication MapAdminSunRongEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(SunRongTablePath, GetSunRongTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SunRongResultPath, SetSunRongResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(SunRongResultPath, ClearSunRongResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SunRongDayPath, GetSunRongDayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SunRongRoundPath, GetSunRongRoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Kỳ Lân's set result, board, day and rounds.</summary>
    public static WebApplication MapAdminQilinEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(QilinTablePath, GetQilinTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(QilinResultPath, SetQilinResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(QilinResultPath, ClearQilinResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(QilinDayPath, GetQilinDayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(QilinRoundPath, GetQilinRoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Lô Đề's boards, set result and exposure.</summary>
    public static WebApplication MapAdminLoDeEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(LoDeBoardPath, GetLoDeBoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(LoDeResultPath, SetLoDeResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(LoDeResultPath, ClearLoDeResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(LoDeExposurePath, GetLoDeExposureAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Xèng's set result and board.</summary>
    public static WebApplication MapAdminXengEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(XengTablePath, GetXengTableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(XengResultPath, SetXengResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(XengResultPath, ClearXengResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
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
            .Select(r => new GameDto(r.GameId, r.Open, r.ChangedAt, r.ChangedBy, r.Note, r.TableHosted, r.Driven))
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

        if (request is null || !IsAnimal(request.Die1) || !IsAnimal(request.Die2) || !IsAnimal(request.Die3) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await baucua.SetAsync(
            (short)id, request.Die1!.Value, request.Die2!.Value, request.Die3!.Value,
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

        if (room is < 0 or > 5)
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

        if (room is < 0 or > 5)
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

        if (request is null || room is < 0 or > 5 || !IsCoin(request.Coin1) || !IsCoin(request.Coin2) || !IsCoin(request.Coin3) || !IsCoin(request.Coin4) || request.Note is { Length: > MaxNoteLength })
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

        if (room is < 0 or > 5)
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

        // Rồng Hổ pops on its three sides (1 Rồng, 2 Hổ, 3 Hòa) and has one table; the others on eid 0..5, Xóc Đĩa per room.
        // Roulette on a number's straight gate, the number + 1. Aviator, every version, on gate 0 alone: every bet of the round. Sun Rồng
        // on a colour, 1 to 7.
        // Kỳ Lân on a gate, 0 Chẵn to 6 Lam. Tài Xỉu on a side, 1 Tài or 2 Xỉu.
        var gateOk = id == JackpotPopAdmin.TaiXiuGameId
            ? request?.Gate is 1 or 2 && request.Room is null
            : id == RongHoGameId
            ? request?.Gate is >= 1 and <= 3 && request.Room is null
            : id == RouletteThreeDGameId
            ? request?.Gate is >= 1 and <= 37 && request.Room is null
            : AviatorVersions.Find(id) is not null
            ? request?.Gate == 0 && request.Room is null
            : id == JackpotPopAdmin.SunRongGameId
            ? request?.Gate is >= 1 and <= 7 && request.Room is null
            : id == JackpotPopAdmin.QilinGameId
            ? request?.Gate is >= 0 and <= 6 && request.Room is null
            : request?.Gate is >= 0 and <= 5;
        if (request?.Gate is null || !gateOk || request.Room is < 0 or > 5 || request.Note is { Length: > MaxNoteLength })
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

    // ---- Rồng Hổ set result (a coup kind 0..4, or the two cards 0..51) + table; superadmin + CSRF; audited. ----

    private static async Task<IResult> GetRongHoTableAsync(int id, HttpContext http, BackofficeAuth auth, RongHoResultAdmin rongho, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RongHoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await rongho.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> GetRongHoResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoResultAdmin rongho, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RongHoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(new RongHoResultResponse(ToRongHoDto(await rongho.PendingAsync((short)id, ct).ConfigureAwait(false))));
    }

    private static async Task<IResult> SetRongHoResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoResultAdmin rongho, CancellationToken ct)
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

        if (id != RongHoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetRongHoResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetRongHoResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // Exactly one choice: a coup kind alone, or both cards alone.
        var byKind = request?.CoupKind is >= 0 and <= 4 && request.DragonCard is null && request.TigerCard is null;
        var byCards = request?.CoupKind is null && IsCard(request?.DragonCard) && IsCard(request?.TigerCard);
        if (request is null || !(byKind || byCards) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await rongho.SetAsync(
            (short)id, request.CoupKind, request.DragonCard, request.TigerCard,
            session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        // The set is for the round running: refused between two rounds or in its last second ("closed"), and while the round
        // has a jackpot ask ("popping").
        return outcome.Result switch
        {
            RongHoResultSetResult.Ok => TypedResults.Ok(new RongHoResultResponse(ToRongHoDto(outcome.Pending), outcome.Gn)),
            RongHoResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            RongHoResultSetResult.Popping => AdminHttp.Error(StatusCodes.Status409Conflict, "popping"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearRongHoResultAsync(int id, HttpContext http, BackofficeAuth auth, RongHoResultAdmin rongho, CancellationToken ct)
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

        if (id != RongHoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await rongho.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    private static bool IsCard(int? value) => value is >= 0 and <= 51;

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

        // Every Aviator version has a board, each its own rounds (AviatorVersions): Sun Phung's 506, Classic's 2506.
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

        return outcome.Result switch
        {
            AviatorCrashSetResult.Waiting => TypedResults.Ok(new AviatorCrashResponse("ground", outcome.Gn, null)),
            AviatorCrashSetResult.Moved => TypedResults.Ok(new AviatorCrashResponse("flight", outcome.Gn, outcome.FromRate)),
            AviatorCrashSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            AviatorCrashSetResult.TooSoon => AdminHttp.Error(StatusCodes.Status409Conflict, "soon"),
            AviatorCrashSetResult.Jackpot => AdminHttp.Error(StatusCodes.Status409Conflict, "jackpot"),
            // The database's ceiling is not this host's: said so, not as a closed round.
            AviatorCrashSetResult.Rate => AdminHttp.Error(StatusCodes.Status409Conflict, "rate"),
            AviatorCrashSetResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            _ => throw new InvalidOperationException($"No answer for {outcome.Result}."),
        };
    }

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

    // ---- Sun Rồng set result (a colour 1..7 for the round taking bets) + table; superadmin + CSRF to set; audited. ----

    private static async Task<IResult> GetSunRongTableAsync(int id, HttpContext http, BackofficeAuth auth, SunRongResultAdmin sunRong, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != SunRongGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await sunRong.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    // The business day so far: who bet, what each one won or lost, the colours landed. A session, as the board (no result before a close).
    private static async Task<IResult> GetSunRongDayAsync(
        int id, HttpContext http, BackofficeAuth auth, SunRongResultAdmin sunRong, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var refused = await SunRongBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await sunRong.DayAsync((short)id, since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history.
    private static async Task<IResult> GetSunRongRoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, SunRongResultAdmin sunRong, CancellationToken ct)
    {
        var refused = await SunRongBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var round = gn >= 1 ? await sunRong.RoundAsync((short)id, gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    // The reads' gate: a session and Sun Rồng's gid; null when the read may go on.
    private static async Task<IResult?> SunRongBoardRefusalAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return id != SunRongGameId ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : null;
    }

    private static async Task<IResult> SetSunRongResultAsync(int id, HttpContext http, BackofficeAuth auth, SunRongResultAdmin sunRong, CancellationToken ct)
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

        if (id != SunRongGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetSunRongResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetSunRongResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Gem is not (>= 1 and <= 7) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await sunRong.SetAsync(
            (short)id, request.Gem.Value, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        // The set is for the round taking bets: refused between two rounds or in its last second ("closed").
        return outcome.Result switch
        {
            SunRongResultSetResult.Set => TypedResults.Ok(new SunRongResultResponse(outcome.Gn)),
            SunRongResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearSunRongResultAsync(int id, HttpContext http, BackofficeAuth auth, SunRongResultAdmin sunRong, CancellationToken ct)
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

        if (id != SunRongGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await sunRong.ClearAsync((short)id, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Kỳ Lân set result (a tile 1..32, three alike or not, for the round taking bets) + table; superadmin + CSRF to set; audited. ----

    private static async Task<IResult> GetQilinTableAsync(int id, HttpContext http, BackofficeAuth auth, QilinResultAdmin qilin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != QilinGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await qilin.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    // The business day so far: who bet, what each one won or lost, the tiles landed. A session, as the board (no result before a close).
    private static async Task<IResult> GetQilinDayAsync(
        int id, HttpContext http, BackofficeAuth auth, QilinResultAdmin qilin, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var refused = await QilinBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await qilin.DayAsync((short)id, since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history.
    private static async Task<IResult> GetQilinRoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, QilinResultAdmin qilin, CancellationToken ct)
    {
        var refused = await QilinBoardRefusalAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var round = gn >= 1 ? await qilin.RoundAsync((short)id, gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    // The reads' gate: a session and Kỳ Lân's gid; null when the read may go on.
    private static async Task<IResult?> QilinBoardRefusalAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return id != QilinGameId ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : null;
    }

    private static async Task<IResult> SetQilinResultAsync(int id, HttpContext http, BackofficeAuth auth, QilinResultAdmin qilin, CancellationToken ct)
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

        if (id != QilinGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetQilinResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetQilinResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Tile is not (>= 1 and <= 32) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await qilin.SetAsync(
            (short)id, request.Tile.Value, request.Triple ?? false, session.Principal.UserId, session.Principal.Username, request.Note,
            http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        // The set is for the round taking bets: refused between two rounds or in its last second ("closed"), or for a tile the qilin
        // cannot reach from where the round starts, with three alike or not as asked ("unreachable").
        return outcome.Result switch
        {
            QilinResultSetResult.Set => TypedResults.Ok(new QilinResultResponse(outcome.Gn)),
            QilinResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            QilinResultSetResult.Unreachable => AdminHttp.Error(StatusCodes.Status409Conflict, "unreachable"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearQilinResultAsync(int id, HttpContext http, BackofficeAuth auth, QilinResultAdmin qilin, CancellationToken ct)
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

        if (id != QilinGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await qilin.ClearAsync((short)id, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // ---- Lô Đề: the board of 302 or 303 (a span of business days); 303's set result; superadmin + CSRF to set; audited. ----

    private static async Task<IResult> GetLoDeBoardAsync(
        int id, HttpContext http, BackofficeAuth auth, LoDeResultAdmin lode, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id is not (LoDeClassicGameId or LoDeSieuTocGameId))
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

    private static async Task<IResult> SetLoDeResultAsync(int id, HttpContext http, BackofficeAuth auth, LoDeResultAdmin lode, CancellationToken ct)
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

        if (id != LoDeSieuTocGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetLoDeResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetLoDeResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // A stream of the game, a special prize of five digits, and a whole sheet only as the North's 27 numbers, the special
        // first: the set function reads every number again (V133).
        if (request is null
            || request.Stream is null || !LoDeStreams.Contains(request.Stream)
            || request.Special is null || request.Special.Length != 5 || !request.Special.All(char.IsAsciiDigit)
            || request.Numbers is { } numbers && (numbers.Count != 27 || numbers[0] != request.Special || numbers.Any(number => number is null || number.Length is < 2 or > 5 || !number.All(char.IsAsciiDigit)))
            || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await lode.SetAsync(
            request.Stream, request.Special, request.Numbers, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        // The set is for the stream's draw on sale: refused between two draws or in its last second ("closed").
        return outcome.Result switch
        {
            LoDeResultSetResult.Ok => TypedResults.Ok(new LoDeResultResponse(request.Stream, outcome.DrawKey)),
            LoDeResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            LoDeResultSetResult.Refused => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearLoDeResultAsync(int id, HttpContext http, BackofficeAuth auth, LoDeResultAdmin lode, CancellationToken ct)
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

        if (id != LoDeSieuTocGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        string? stream = http.Request.Query["stream"];
        if (stream is null || !LoDeStreams.Contains(stream))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await lode.ClearAsync(stream, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    // Lô Đề Nhanh's draws on sale, number by number: what a special prize would pay (the board's admins read it, as they read the board).
    private static async Task<IResult> GetLoDeExposureAsync(int id, HttpContext http, BackofficeAuth auth, LoDeResultAdmin lode, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != LoDeSieuTocGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var streams = await lode.ExposureAsync(ct).ConfigureAwait(false);
        return TypedResults.Ok(new LoDeExposureResponse([.. streams.Select(s => new LoDeStreamExposureDto(
            s.Stream, s.DrawKey, s.ClosesAt, s.Exposure.Tickets, s.Exposure.Cost, s.Exposure.SpecialCost, s.Exposure.TripleCost,
            s.Exposure.Numbers, s.Exposure.Triples, [.. s.Exposure.Kinds.Select(k => new LoDeKindCountDto((int)k.Kind, k.Tickets, k.Cost))]))]));
    }

    private static RongHoResultDto? ToRongHoDto(RongHoResultOverrideRow? row) =>
        row is null ? null : new RongHoResultDto(row.CoupKind, row.DragonCard, row.TigerCard, row.CreatedBy, row.CreatedAt, row.Note);

    // ---- Roulette set-result (chỉnh cầu: one of the 37 numbers, laid at the next close); superadmin + CSRF; audited. ----

    private static async Task<IResult> GetRouletteTableAsync(int id, HttpContext http, BackofficeAuth auth, RouletteResultAdmin roulette, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RouletteThreeDGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await roulette.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetRouletteResultAsync(int id, HttpContext http, BackofficeAuth auth, RouletteResultAdmin roulette, CancellationToken ct)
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

        if (id != RouletteThreeDGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetRouletteResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetRouletteResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Number: >= 0 and <= 36 } || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await roulette.SetAsync(
            (short)id, request.Number.Value, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            RouletteResultSetResult.Ok when outcome.Pending is { } pending =>
                TypedResults.Ok(new RouletteResultResponse(new RouletteResultDto(pending.Number, pending.CreatedBy, pending.CreatedAt, pending.Note))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearRouletteResultAsync(int id, HttpContext http, BackofficeAuth auth, RouletteResultAdmin roulette, CancellationToken ct)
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

        var cleared = await roulette.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    // ---- Xèng set-result (chỉnh cầu: a score and/or the stop's picture, LUCKY's pictures; laid at the next close); superadmin + CSRF; audited. ----

    private static async Task<IResult> GetXengTableAsync(int id, HttpContext http, BackofficeAuth auth, XengResultAdmin xeng, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != XengTaiXiuGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await xeng.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetXengResultAsync(int id, HttpContext http, BackofficeAuth auth, XengResultAdmin xeng, CancellationToken ct)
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

        if (id != XengTaiXiuGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetXengResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetXengResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var lucky = request?.Lucky ?? [];
        if (request is null || !XengResultAdmin.IsOrder(request.Score, request.Stop, lucky) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await xeng.SetAsync(
            (short)id, request.Score, request.Stop, lucky, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);

        return outcome.Result switch
        {
            XengResultSetResult.Ok when outcome.Pending is { } pending =>
                TypedResults.Ok(new XengResultResponse(new XengResultDto(pending.Score, pending.StopSymbol, pending.LuckySymbols, pending.CreatedBy, pending.CreatedAt, pending.Note))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearXengResultAsync(int id, HttpContext http, BackofficeAuth auth, XengResultAdmin xeng, CancellationToken ct)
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

        if (id != XengTaiXiuGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await xeng.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    // ---- Keno set-result (chỉnh cầu: ten balls, laid at the next close in an order it draws); superadmin + CSRF; audited. What ten balls would do and the house's best
    // of the fair draws are reads, worked out by the game's own rules (KenoResultAdmin). ----

    private static async Task<IResult> GetKenoTableAsync(int id, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await keno.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What ten balls (<c>?balls=1,2,…</c>) would do to the newest round's money.</summary>
    private static async Task<IResult> GetKenoPreviewAsync(int id, string? balls, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return KenoBalls(balls) is { } ten
            ? TypedResults.Ok(await keno.PreviewAsync((short)id, ten, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    /// <summary>The draw the house keeps the most on of the fair draws auto-lose weighs ("Nhà lời nhất").</summary>
    private static async Task<IResult> GetKenoBestAsync(int id, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var best = await keno.BestForTheHouseAsync((short)id, new Games.Keno.CryptoRandomSource(), ct).ConfigureAwait(false);
        return best is null ? AdminHttp.Error(StatusCodes.Status409Conflict, "none") : TypedResults.Ok(best);
    }

    private static async Task<IResult> SetKenoResultAsync(int id, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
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

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetKenoResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetKenoResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Balls is not { } balls || !IsKenoResult(balls) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await keno.SetAsync(
            (short)id, balls, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);

        return outcome.Result switch
        {
            KenoResultSetResult.Ok when outcome.Pending is { } pending =>
                TypedResults.Ok(new KenoResultResponse(new KenoResultDto(pending.Balls, pending.CreatedBy, pending.CreatedAt, pending.Note))),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearKenoResultAsync(int id, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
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

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await keno.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>Ten different balls of 1..40.</summary>
    /// <summary>
    /// Keno's "nổ hũ" (docs/THIET-KE-KENO.md §4.15): JP6 or JP8 asked of the open round, laid by its close on a ticket of the tier. Superadmin + CSRF; audited;
    /// 409 "disabled" while the game's jackpots do not run.
    /// </summary>
    private static async Task<IResult> PopKenoJackpotAsync(int id, HttpContext http, BackofficeAuth auth, KenoResultAdmin keno, CancellationToken ct)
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

        if (id != KenoGameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        PopKenoJackpotRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<PopKenoJackpotRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Tier is not (6 or 8) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await keno.AskJackpotAsync(
            (short)id, request.Tier.Value, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result.Result switch
        {
            JackpotPopAskResult.Asked => TypedResults.Ok(new JackpotPopResponse("asked", null, result.Gn)),
            JackpotPopAskResult.NotAsked => TypedResults.Ok(new JackpotPopResponse("not_asked", result.Refused, result.Gn)),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static bool IsKenoResult(IReadOnlyList<int> balls) =>
        balls.Count == Games.Keno.Balls.Drawn && balls.Distinct().Count() == Games.Keno.Balls.Drawn && balls.All(Games.Keno.Balls.IsBall);

    /// <summary>"1,2,…" as ten different balls of 1..40, or null.</summary>
    private static int[]? KenoBalls(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 64)
        {
            return null;
        }

        var balls = new List<int>();
        foreach (var part in text.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var ball))
            {
                return null;
            }

            balls.Add(ball);
        }

        return IsKenoResult(balls) ? [.. balls] : null;
    }

    // ---- Baccarat set-result (chỉnh cầu: a class of coup — winner 1..3, a pair on each hand or not); superadmin + CSRF; audited. ----

    private static async Task<IResult> GetBaccaratTableAsync(int id, HttpContext http, BackofficeAuth auth, BaccaratResultAdmin baccarat, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != BaccaratKimTaiGameId)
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

        if (!IsGameId(id))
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

        var cleared = await baccarat.ClearAsync((short)id, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new ClearResultResponse(cleared));
    }

    private static BaccaratResultDto? ToBaccaratDto(BaccaratResultOverrideRow? row) =>
        row is null ? null : new BaccaratResultDto(row.Winner, row.PlayerPair, row.BankerPair, row.CreatedBy, row.CreatedAt, row.Note);

    private static bool IsAnimal(int? value) => value is >= 0 and <= 5;

    private static BauCuaResultDto? ToBauCuaDto(BauCuaResultOverrideRow? row) =>
        row is null ? null : new BauCuaResultDto(row.Die1, row.Die2, row.Die3, row.CreatedBy, row.CreatedAt, row.Note);

    private static bool IsCoin(int? value) => value is 0 or 1;

    private static XocDiaResultDto? ToXocDiaDto(XocDiaResultOverrideRow? row) =>
        row is null ? null : new XocDiaResultDto(row.Room, row.Coin1, row.Coin2, row.Coin3, row.Coin4, row.CreatedBy, row.CreatedAt, row.Note);

    private static bool IsFace(int? value) => value is >= 1 and <= 6;

    private static ResultDto? ToDto(GameResultOverrideRow? row) =>
        row is null ? null : new ResultDto(row.Die1, row.Die2, row.Die3, row.CreatedBy, row.CreatedAt, row.Note);

    public sealed record GameDto(short Id, bool Open, DateTimeOffset ChangedAt, string ChangedBy, string? Note, bool TableHosted, bool Driven);

    public sealed record GamesResponse(IReadOnlyList<GameDto> Items);

    public sealed record SetSwitchRequest(bool? Open, string? Note);

    public sealed record SwitchResponse(bool Open, bool Changed);

    public sealed record SetResultRequest(int? Die1, int? Die2, int? Die3, string? Note);

    public sealed record ResultDto(int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record ResultResponse(ResultDto? Result);

    public sealed record ClearResultResponse(bool Cleared);

    public sealed record SetAutoLoseRequest(int? Percent);

    public sealed record AutoLoseResponse(int Percent);

    public sealed record SetBauCuaResultRequest(int? Die1, int? Die2, int? Die3, string? Note);

    public sealed record BauCuaResultDto(int Die1, int Die2, int Die3, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record BauCuaResultResponse(BauCuaResultDto? Result);

    public sealed record SetXocDiaResultRequest(int? Coin1, int? Coin2, int? Coin3, int? Coin4, string? Note);

    public sealed record XocDiaResultDto(int Room, int Coin1, int Coin2, int Coin3, int Coin4, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record XocDiaResultResponse(XocDiaResultDto? Result);

    public sealed record PopJackpotRequest(int? Gate, int? Room, string? Note);

    /// <summary><paramref name="Reason"/>: why Rồng Hổ's ask was not asked (JackpotPopAsked.Refused); <paramref name="Gn"/>: its round.</summary>
    public sealed record JackpotPopResponse(string Status, string? Reason = null, long? Gn = null);

    public sealed record SetAviatorCrashRequest(int? CrashRate, string? Note);

    public sealed record AviatorCrashResponse(string Phase, long? Gn, int? FromRate);

    public sealed record SetSunRongResultRequest(int? Gem, string? Note);

    public sealed record SunRongResultResponse(long? Gn);

    public sealed record SetQilinResultRequest(int? Tile, bool? Triple, string? Note);

    public sealed record QilinResultResponse(long? Gn);

    public sealed record SetRongHoResultRequest(int? CoupKind, int? DragonCard, int? TigerCard, string? Note);

    public sealed record RongHoResultDto(int? CoupKind, int? DragonCard, int? TigerCard, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    /// <summary><paramref name="Gn"/>: the round a set is for.</summary>
    public sealed record RongHoResultResponse(RongHoResultDto? Result, long? Gn = null);

    public sealed record SetBaccaratResultRequest(int? Winner, bool? PlayerPair, bool? BankerPair, string? Note);

    public sealed record SetRouletteResultRequest(int? Number, string? Note);

    public sealed record RouletteResultDto(int Number, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record RouletteResultResponse(RouletteResultDto Result);

    /// <param name="Score">1..13, or null to draw it.</param>
    /// <param name="Stop">The stop's picture (Games.Xeng.SymbolKind 1..19), or null to draw the ring.</param>
    /// <param name="Lucky">With the stop on LUCKY (19) only: 2 or 3 different ordinary pictures in the order they light; none draws them.</param>
    public sealed record SetXengResultRequest(int? Score, int? Stop, IReadOnlyList<int>? Lucky, string? Note);

    /// <summary>The pending order as the board's <c>pending</c> names it (game.xeng_admin_table, V252).</summary>
    public sealed record XengResultDto(int? Score, int? StopSymbol, IReadOnlyList<int> LuckySymbols, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record XengResultResponse(XengResultDto Result);

    public sealed record SetKenoResultRequest(IReadOnlyList<int>? Balls, string? Note);

    /// <summary>Keno's jackpot ask: the tier, 6 (JP6) or 8 (JP8).</summary>
    public sealed record PopKenoJackpotRequest(int? Tier, string? Note);

    public sealed record KenoResultDto(IReadOnlyList<int> Balls, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record KenoResultResponse(KenoResultDto Result);

    public sealed record BaccaratResultDto(int Winner, bool PlayerPair, bool BankerPair, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record BaccaratResultResponse(BaccaratResultDto? Result);

    /// <summary><paramref name="Numbers"/>: the whole sheet, the North's 27 (the special first), or null — every other number drawn at the close.</summary>
    public sealed record SetLoDeResultRequest(string? Stream, string? Special, IReadOnlyList<string>? Numbers, string? Note);

    /// <summary><paramref name="DrawKey"/>: the draw the set is for.</summary>
    public sealed record LoDeResultResponse(string Stream, string? DrawKey);

    /// <summary>Lô Đề Nhanh's draws on sale, a stream each (Games.LoDe.Exposure: what each number would cost the house).</summary>
    public sealed record LoDeExposureResponse(IReadOnlyList<LoDeStreamExposureDto> Streams);

    /// <param name="SpecialCost">What the đầu, đuôi and đề đặc biệt tickets cost.</param>
    /// <param name="TripleCost">What the 3 càng tickets cost.</param>
    /// <param name="Numbers">The two-digit numbers some ticket stakes on or pays on; one not listed is all zero.</param>
    public sealed record LoDeStreamExposureDto(
        string Stream,
        string DrawKey,
        DateTimeOffset ClosesAt,
        int Tickets,
        long Cost,
        long SpecialCost,
        long TripleCost,
        IReadOnlyList<Games.LoDe.NumberExposure> Numbers,
        IReadOnlyList<Games.LoDe.TripleExposure> Triples,
        IReadOnlyList<LoDeKindCountDto> Kinds);

    /// <param name="Kind">Games.LoDe.BetKind's value (game.lode_ticket.bet_kind).</param>
    public sealed record LoDeKindCountDto(int Kind, int Tickets, long Cost);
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

/// <summary>Rồng Hổ's admin block: its back-office service and endpoints.</summary>
internal sealed class RongHoAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<RongHoResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminRongHoEndpoints();
}

/// <summary>Baccarat's admin block: its back-office service and endpoints.</summary>
internal sealed class BaccaratAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<BaccaratResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminBaccaratEndpoints();
}

/// <summary>Roulette's admin block: its back-office service and endpoints.</summary>
internal sealed class RouletteAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<RouletteResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminRouletteEndpoints();
}

/// <summary>Keno's admin block: its back-office service and endpoints.</summary>
internal sealed class KenoAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<KenoResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminKenoEndpoints();
}

/// <summary>Aviator's admin block: its back-office service and endpoints.</summary>
internal sealed class AviatorAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<AviatorCrashAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminAviatorEndpoints();
}

/// <summary>Sun Rồng's admin block: its back-office service and endpoints.</summary>
internal sealed class SunRongAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<SunRongResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminSunRongEndpoints();
}

/// <summary>Kỳ Lân's admin block: its back-office service and endpoints.</summary>
internal sealed class QilinAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<QilinResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminQilinEndpoints();
}

/// <summary>Lô Đề's admin block: its back-office service and endpoints.</summary>
internal sealed class LoDeAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<LoDeResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminLoDeEndpoints();
}

/// <summary>Xèng's admin block: its back-office service and endpoints.</summary>
internal sealed class XengAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<XengResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminXengEndpoints();
}
