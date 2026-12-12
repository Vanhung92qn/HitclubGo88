using System.Globalization;
using Microsoft.Extensions.Primitives;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// Hệ thống › Nhật ký kiểm toán (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21): every act audit.event holds, filtered.
/// <list type="bullet">
/// <item><c>GET /api/admin/audit?actor=&amp;action=&amp;target=&amp;kind=&amp;from=&amp;to=&amp;before=&amp;limit=</c> — <see cref="AuditPage"/>,
///   newest first. <c>actor</c> an admin's id or <c>none</c> (no admin known); <c>action</c> a code, or a family ending with a dot;
///   <c>target</c> one target exactly; <c>kind</c> the part of a target before its colon; <c>from</c>, <c>to</c> business days
///   (yyyy-MM-dd), both counted; <c>before</c> an event id; <c>limit</c> 1–200 (100 when not asked).</item>
/// </list>
/// A session and a superadmin (the acts carry the admins' addresses and the names typed at failed logins): 401 <c>unauthenticated</c>, 403
/// <c>forbidden</c>. A filter the page cannot read is refused by its name, never dropped — a page that read past it would show acts it was
/// asked to hide: 400 <c>bad_actor</c>, <c>bad_action</c>, <c>bad_target</c>, <c>bad_kind</c>, <c>bad_range</c>, <c>bad_page</c>.
/// </summary>
public static class AdminAuditEndpoints
{
    public const string Path = "/api/admin/audit";

    public static WebApplication MapAdminAuditEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, AuditAdmin audit, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is not { } session)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (QueryOf(http.Request.Query) is not { } query)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (query.Refusal is not null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, query.Refusal);
        }

        return await audit.ReadAsync(query.Query!, ct).ConfigureAwait(false) is { } page
            ? Results.Json(page, AdminHttp.Json)
            : AdminHttp.Error(StatusCodes.Status400BadRequest, ErrorOf(AuditAdmin.RefusalOf(query.Query!)));
    }

    /// <summary>The query the URL asks, or the name of the first filter it cannot read. Null: a filter given twice.</summary>
    public static (AuditQuery? Query, string? Refusal)? QueryOf(IQueryCollection url)
    {
        ArgumentNullException.ThrowIfNull(url);
        foreach (var key in new[] { "actor", "action", "target", "kind", "from", "to", "before", "limit" })
        {
            if (url[key].Count > 1)
            {
                return null;
            }
        }

        long? actor = null;
        var noActor = false;
        if (One(url["actor"]) is { } actorText)
        {
            if (actorText == "none")
            {
                noActor = true;
            }
            else if (long.TryParse(actorText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
            {
                actor = id;
            }
            else
            {
                return (null, "bad_actor");
            }
        }

        if (!Day(url["from"], out var from) || !Day(url["to"], out var to))
        {
            return (null, "bad_range");
        }

        long? before = null;
        if (One(url["before"]) is { } beforeText)
        {
            if (!long.TryParse(beforeText, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                return (null, "bad_page");
            }

            before = id;
        }

        var limit = AuditAdmin.DefaultPage;
        if (One(url["limit"]) is { } limitText && !int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit))
        {
            return (null, "bad_page");
        }

        var query = new AuditQuery(actor, noActor, One(url["action"]), One(url["target"]), One(url["kind"]), from, to, before, limit);
        var refusal = AuditAdmin.RefusalOf(query);
        return refusal is AuditRefusal.None ? (query, null) : (null, ErrorOf(refusal));
    }

    /// <summary>The error a refusal answers by.</summary>
    public static string ErrorOf(AuditRefusal refusal) => refusal switch
    {
        AuditRefusal.BadActor => "bad_actor",
        AuditRefusal.BadAction => "bad_action",
        AuditRefusal.BadTarget => "bad_target",
        AuditRefusal.BadTargetKind => "bad_kind",
        AuditRefusal.BadRange => "bad_range",
        AuditRefusal.BadPage => "bad_page",
        _ => throw new InvalidOperationException($"No error is written for {refusal}."),
    };

    /// <summary>A filter's one value; an empty one is no filter (the page's empty field).</summary>
    private static string? One(StringValues values) => values.Count == 1 && !string.IsNullOrEmpty(values[0]) ? values[0] : null;

    private static bool Day(StringValues values, out DateOnly? day)
    {
        day = null;
        if (One(values) is not { } text)
        {
            return true;
        }

        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        day = parsed;
        return true;
    }
}
