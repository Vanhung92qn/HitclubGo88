using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Giftcodes;

namespace Platform.Admin;

/// <summary>
/// The admin's giftcode page (docs/THIET-KE-GIFTCODE.md §8). Reads need a session — the codes, their CSV and the uses (which
/// name their codes) a superadmin's: a code not used up is coins to whoever types it; writes a superadmin and the CSRF token, each audited.
/// <list type="bullet">
/// <item><c>GET /api/admin/giftcodes?before=&amp;limit=</c> — the newest campaigns (counters, today's uses, codes).</item>
/// <item><c>GET /api/admin/giftcodes/{id}</c> — one campaign. <c>…/{id}/codes?search=&amp;before=&amp;limit=</c> — its codes;
///   <c>…/{id}/codes.csv</c> — all of them as CSV; <c>…/{id}/uses?player=&amp;before=&amp;limit=</c> — its uses.</item>
/// <item><c>POST /api/admin/giftcodes</c> — a campaign and its first codes (<see cref="CreateRequest"/>; the click's requestId makes it
///   once). <c>POST …/{id}/codes</c> — more codes. <c>POST …/{id}/status</c> — pause (2), run (1), end (3, final). <c>POST …/{id}/settings</c>
///   — what may change (never the kind, the amounts, the secret). <c>POST /api/admin/giftcode-codes/{codeId}/revoke</c>.</item>
/// </list>
/// A refusal is 400 (what cannot be: <c>bad_&lt;problem&gt;</c>, <c>not_persons</c>), 404, or 409 (<c>conflict</c>, <c>code_taken</c>,
/// <c>already_named</c>, <c>ended</c>, <c>below_used_uses</c> / <c>below_used_budget</c>); names a refusal lists are in <c>reason</c>.
/// </summary>
public static class AdminGiftcodeEndpoints
{
    public const string CampaignsPath = "/api/admin/giftcodes";
    public const string CampaignPath = "/api/admin/giftcodes/{id:long}";
    public const string CodesPath = "/api/admin/giftcodes/{id:long}/codes";
    public const string CsvPath = "/api/admin/giftcodes/{id:long}/codes.csv";
    public const string UsesPath = "/api/admin/giftcodes/{id:long}/uses";
    public const string StatusPath = "/api/admin/giftcodes/{id:long}/status";
    public const string SettingsPath = "/api/admin/giftcodes/{id:long}/settings";
    public const string RevokePath = "/api/admin/giftcode-codes/{codeId:long}/revoke";

    /// <summary>The most codes one CSV holds (a campaign of batches added over time; 20 pages of the read's 5.000).</summary>
    public const int MostCsvCodes = 100_000;

    public static WebApplication MapAdminGiftcodeEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(CampaignsPath, CampaignsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(CampaignPath, CampaignAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(CodesPath, CodesAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(CsvPath, CsvAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(UsesPath, UsesAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CampaignsPath, CreateAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CodesPath, AddCodesAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(StatusPath, StatusAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SettingsPath, SettingsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RevokePath, RevokeAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> CampaignsAsync(long? before, int? limit, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Results.Content(await giftcodes.CampaignsAsync(before, limit ?? 50, ct).ConfigureAwait(false), "application/json");

    private static async Task<IResult> CampaignAsync(long id, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return await giftcodes.CampaignAsync(id, ct).ConfigureAwait(false) is { } line
            ? Results.Content(line, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> CodesAsync(
        long id, string? search, long? before, int? limit, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct) =>
        await SuperadminAsync(http, auth, ct).ConfigureAwait(false) is { } refused
            ? refused
            : Results.Content(await giftcodes.CodesAsync(id, search, before, limit ?? 100, ct).ConfigureAwait(false), "application/json");

    // A read of the codes: a superadmin's session, or the refusal (null when allowed).
    private static async Task<IResult?> SuperadminAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        return session is null ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : session.Principal.IsSuperadmin ? null
            : AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
    }

    private static async Task<IResult> UsesAsync(
        long id, long? player, long? before, int? limit, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct) =>
        await SuperadminAsync(http, auth, ct).ConfigureAwait(false) is { } refused
            ? refused
            : Results.Content(await giftcodes.RedemptionsAsync(id, player, before, limit ?? 100, ct).ConfigureAwait(false), "application/json");

    // Every code of a campaign, oldest first: code, account, uses, used, revoked, who took it last and when (Vietnam) — a file the admin
    // hands out, and reads back to see which were used.
    private static async Task<IResult> CsvAsync(
        long id, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, Platform.Core.Time.BusinessCalendar calendar, CancellationToken ct)
    {
        if (await SuperadminAsync(http, auth, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (await giftcodes.CampaignAsync(id, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var lines = new List<string>();
        long? before = null;
        while (lines.Count < MostCsvCodes)
        {
            var page = JsonNode.Parse(await giftcodes.CodesAsync(id, null, before, 5_000, ct).ConfigureAwait(false))!.AsArray();
            if (page.Count == 0)
            {
                break;
            }

            foreach (var code in page)
            {
                lines.Add(string.Join(',', code!["code"]!.GetValue<string>(), Cell(code["username"]), code["mostUses"]!.ToJsonString(), code["used"]!.ToJsonString(),
                    code["revokedAt"] is null ? "" : "revoked", Cell(code["takenBy"]), WhenOf(code["takenAt"], calendar)));
            }

            before = page[^1]!["id"]!.GetValue<long>();
        }

        lines.Reverse();
        var csv = "code,username,most_uses,used,revoked,taken_by,taken_at\n" + string.Join('\n', lines) + "\n";
        return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"giftcode-{id}.csv");
    }

    private static async Task<IResult> CreateAsync(HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<CreateRequest>(http, ct).ConfigureAwait(false) is not { Codes: { } codes } request || request.RulesOf() is not { } rules
            || !Enum.IsDefined((GiftcodeKind)request.Kind))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var answer = await giftcodes.CreateAsync(
            request.RequestId,
            new GiftcodeCampaignInput(request.Name ?? "", request.Note, (GiftcodeKind)request.Kind, rules, request.Mail, codes.Input()),
            writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(answer);
    }

    private static async Task<IResult> AddCodesAsync(long id, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<AddCodesRequest>(http, ct).ConfigureAwait(false) is not { Codes: { } codes } request)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await giftcodes.AddCodesAsync(
            request.RequestId, id, codes.Input(), writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> StatusAsync(long id, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<StatusRequest>(http, ct).ConfigureAwait(false) is not { } request || request.Status is < 1 or > 3)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await giftcodes.SetStatusAsync(
            id, (GiftcodeCampaignStatus)request.Status, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SettingsAsync(long id, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<CreateRequest>(http, ct).ConfigureAwait(false) is not { } request || request.RulesOf() is not { } rules)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await giftcodes.ChangeAsync(
            id, new GiftcodeCampaignChange(request.Name ?? "", request.Note, rules, request.Mail),
            writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> RevokeAsync(long codeId, HttpContext http, BackofficeAuth auth, GiftcodeAdmin giftcodes, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        return Answer(await giftcodes.RevokeAsync(codeId, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static IResult Answer(GiftcodeAdminAnswer answer) => answer.Result switch
    {
        GiftcodeAdminResult.Done => TypedResults.Json(new DoneResponse(answer.CampaignId, answer.Codes), AdminHttp.Json),
        GiftcodeAdminResult.Invalid => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_" + answer.Problem),
        GiftcodeAdminResult.NotPersons => AdminHttp.Error(StatusCodes.Status400BadRequest, "not_persons", Names(answer)),
        GiftcodeAdminResult.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
        GiftcodeAdminResult.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "conflict"),
        GiftcodeAdminResult.CodeTaken => AdminHttp.Error(StatusCodes.Status409Conflict, "code_taken", Names(answer)),
        GiftcodeAdminResult.AlreadyNamed => AdminHttp.Error(StatusCodes.Status409Conflict, "already_named", Names(answer)),
        GiftcodeAdminResult.Ended => AdminHttp.Error(StatusCodes.Status409Conflict, "ended"),
        GiftcodeAdminResult.BelowUsed => AdminHttp.Error(StatusCodes.Status409Conflict, "below_used_" + answer.Problem),
        _ => throw new InvalidOperationException($"A giftcode write came to {answer.Result}, which no answer is written for."),
    };

    private static string Names(GiftcodeAdminAnswer answer) => string.Join(", ", answer.Names ?? []);

    // A time as the admin reads it: Vietnam's, "dd/MM/yyyy HH:mm"; empty for none.
    private static string WhenOf(JsonNode? value, Platform.Core.Time.BusinessCalendar calendar) =>
        value?.GetValue<DateTimeOffset>() is { } at
            ? TimeZoneInfo.ConvertTime(at, calendar.TimeZone).ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : "";

    private static string Cell(JsonNode? value) =>
        value?.GetValue<string>() is { } text ? text.Replace(",", " ", StringComparison.Ordinal) : "";

    // A superadmin with the CSRF token, or null — the reason is said by Denied.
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

    private const string DeniedKey = "giftcode.denied";

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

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

    /// <summary>The codes of a click as the page sends them (see <see cref="GiftcodeCodesInput"/>).</summary>
    public sealed record CodesRequest(string? Code, int Count, int RandomLength, string? Prefix, int Uses, IReadOnlyList<string>? Players)
    {
        public GiftcodeCodesInput Input() => new(Code, Count, RandomLength == 0 ? GiftcodeCodes.DefaultRandom : RandomLength, Prefix, Uses, Players);
    }

    /// <summary>A campaign as the page sends it: for a creation all of it; for a change, all but the kind and the codes (the amounts are not read).</summary>
    public sealed record CreateRequest(
        Guid RequestId, string? Name, string? Note, short Kind, long AmountLeast, long AmountMost, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
        short? DailyFrom, short? DailyTo, int? MostUses, long? Budget, short PerPlayer, int? DailyMost, short? NewWithinDays, bool NeedsPhone,
        long? LeastDeposit, IReadOnlyList<short>? Labels, bool Mail, CodesRequest? Codes)
    {
        /// <summary>The rules, or null when the page sent no time.</summary>
        public GiftcodeCampaignRules? RulesOf() =>
            StartsAt == default || EndsAt == default
                ? null
                : new GiftcodeCampaignRules(AmountLeast, AmountMost, StartsAt, EndsAt, DailyFrom, DailyTo, MostUses, Budget, PerPlayer, DailyMost,
                    NewWithinDays, NeedsPhone, LeastDeposit, Labels is { Count: > 0 } ? Labels : null);
    }

    public sealed record AddCodesRequest(Guid RequestId, CodesRequest? Codes);

    public sealed record StatusRequest(short Status);

    public sealed record DoneResponse(long? CampaignId, int Codes);
}
