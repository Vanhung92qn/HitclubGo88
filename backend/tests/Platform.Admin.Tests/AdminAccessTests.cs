using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Every admin endpoint declares its access once (B9, docs/THIET-KE-VONG-DOI-DU-LIEU.md §22) and answers as it declares, through the real
/// admin host and database. Nobody signed in gets 401 from every endpoint but the login. An admin who is no superadmin gets 403
/// <c>forbidden</c> from every superadmin endpoint, and through every endpoint of any admin. A superadmin without the CSRF token gets 403
/// <c>csrf</c> from every write and through every read. A superadmin without a step-up gets 403 <c>step_up_required</c> from every endpoint
/// that always asks one. The declarations guard nothing — the handlers do —: this is what holds the two to each other. None of these
/// requests writes anything: each is refused before its handler reads a body, or is a read, or is answered "bad request" for its body.
/// </summary>
public sealed class AdminAccessTests(PostgresFixture fixture)
{
    private const string Admin = "/api/admin";

    private const string Login = "POST /api/admin/login";

    private const string Logout = "POST /api/admin/logout";

    // The endpoints that ask a step-up on some requests only, by what the request asks; their own tests prove each condition.
    private static readonly string[] SometimesStepUp =
    [
        "POST /api/admin/background-tasks/{task}/{action}", // run, pause: BackgroundTaskEndpointTests, StepUpEndpointTests
        "POST /api/admin/money-adjustments/{id:long}/decide", // approving a large amount: StepUpEndpointTests
        "POST /api/admin/players/{id:long}/adjust", // a large amount, either way: StepUpEndpointTests
        "POST /api/admin/promo-budget/move", // a large amount, either way: StepUpEndpointTests
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_admin_endpoint_declares_its_access_once_and_as_its_method_says()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var endpoints = EndpointsOf(admin);

        // The check saw the endpoints: all of them, and the ones it knows.
        Assert.True(endpoints.Count >= 194, $"{endpoints.Count} admin endpoints seen");
        var problems = new List<string>();
        foreach (var endpoint in endpoints)
        {
            var declared = endpoint.Endpoint.Metadata.GetOrderedMetadata<AdminAccess>();
            if (declared.Count != 1)
            {
                problems.Add($"{endpoint.Key}: {declared.Count} declarations");
                continue;
            }

            var access = declared[0];
            var fits = (access.Level, endpoint.Method) switch
            {
                (AdminLevel.Open, _) => endpoint.Key == Login,
                (AdminLevel.Read or AdminLevel.SuperadminRead, var method) => method == "GET",
                (AdminLevel.Write or AdminLevel.SuperadminWrite, var method) => method != "GET",
                _ => false,
            };
            if (!fits || (access.StepUp is not AdminStepUp.Never && access.Level is not (AdminLevel.Write or AdminLevel.SuperadminWrite)))
            {
                problems.Add($"{endpoint.Key}: {access} does not fit the endpoint");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(new AdminAccess(AdminLevel.Open, AdminStepUp.Never), AccessOf(endpoints, Login));
        Assert.Equal(new AdminAccess(AdminLevel.SuperadminRead, AdminStepUp.Never), AccessOf(endpoints, "GET /api/admin/audit"));
        Assert.Equal(new AdminAccess(AdminLevel.SuperadminWrite, AdminStepUp.Always), AccessOf(endpoints, "POST /api/admin/games/{id:int}/switch"));
        Assert.Equal(
            SometimesStepUp,
            endpoints.Where(e => e.Endpoint.Metadata.GetMetadata<AdminAccess>()?.StepUp is AdminStepUp.Sometimes).Select(e => e.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Every_admin_endpoint_refuses_what_its_declaration_says_it_refuses()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var superadmin = await admin.SignedInAsync(Ct);
        var superadminCsrf = admin.Csrf!;
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        var viewerCsrf = admin.Csrf!;
        using var nobody = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        // The logout last: it ends the session it is sent with.
        var endpoints = EndpointsOf(admin).OrderBy(e => e.Key == Logout).ToList();
        var problems = new List<string>();
        var sent = 0;
        foreach (var (key, method, endpoint) in endpoints)
        {
            var access = endpoint.Metadata.GetMetadata<AdminAccess>()!;
            var path = PathOf(endpoint);
            var writes = access.Level is AdminLevel.Write or AdminLevel.SuperadminWrite;
            var forSuperadmins = access.Level is AdminLevel.SuperadminRead or AdminLevel.SuperadminWrite;

            // Nobody signed in.
            var anonymous = await Send(nobody, method, path, csrf: null);
            Expect(key, "nobody", anonymous, access.Level is AdminLevel.Open ? null : (401, "unauthenticated"));
            if (access.Level is AdminLevel.Open)
            {
                Through(key, "nobody", anonymous);
            }

            // A superadmin without the CSRF token: refused from every write, let through every read.
            if (access.Level is not AdminLevel.Open && key != Logout)
            {
                var noToken = await Send(superadmin, method, path, csrf: null);
                if (writes)
                {
                    Expect(key, "a superadmin without the CSRF token", noToken, (403, "csrf"));
                }
                else
                {
                    Through(key, "a superadmin", noToken);
                }
            }

            // A superadmin with the token, without a step-up: refused from every endpoint that always asks one.
            if (access.StepUp is AdminStepUp.Always)
            {
                Expect(key, "a superadmin without a step-up", await Send(superadmin, method, path, superadminCsrf), (403, "step_up_required"));
            }

            // An admin who is no superadmin, with the token.
            if (access.Level is not AdminLevel.Open)
            {
                var other = await Send(viewer, method, path, viewerCsrf);
                if (forSuperadmins)
                {
                    Expect(key, "an admin who is no superadmin", other, (403, "forbidden"));
                }
                else
                {
                    Through(key, "an admin who is no superadmin", other);
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.True(sent >= 600, $"{sent} requests sent");
        return;

        async Task<(int Status, string? Error)> Send(HttpClient client, string method, string path, string? csrf)
        {
            sent++;
            return await SendAsync(client, method, path, csrf);
        }

        void Expect(string key, string who, (int Status, string? Error) answer, (int Status, string Error)? refusal)
        {
            if (refusal is { } expected && answer != (expected.Status, expected.Error))
            {
                problems.Add($"{key} to {who}: {answer.Status} {answer.Error}, {expected.Status} {expected.Error} declared");
            }
        }

        void Through(string key, string who, (int Status, string? Error) answer)
        {
            if (answer.Status is 401 or 403)
            {
                problems.Add($"{key} to {who}: {answer.Status} {answer.Error}, its declaration lets it through");
            }
        }
    }

    /// <summary>Every endpoint under /api/admin, once per method: "POST /api/admin/login".</summary>
    private static List<(string Key, string Method, RouteEndpoint Endpoint)> EndpointsOf(AdminOverDatabase admin) =>
        admin.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } route && route.StartsWith(Admin, StringComparison.Ordinal))
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"]).Select(method => (Key: $"{method} {e.RoutePattern.RawText}", Method: method, Endpoint: e)))
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ToList();

    private static AdminAccess? AccessOf(List<(string Key, string Method, RouteEndpoint Endpoint)> endpoints, string key) =>
        endpoints.Single(e => e.Key == key).Endpoint.Metadata.GetMetadata<AdminAccess>();

    /// <summary>
    /// A path the endpoint answers: each route value a number where its constraint wants one, a word elsewhere; each value its handler
    /// binds from the query (a number, a word, a day) — a request the binding refused would never reach the handler's checks.
    /// </summary>
    private static string PathOf(RouteEndpoint endpoint)
    {
        var path = new StringBuilder();
        foreach (var segment in endpoint.RoutePattern.PathSegments)
        {
            path.Append('/');
            foreach (var part in segment.Parts)
            {
                path.Append(part switch
                {
                    RoutePatternLiteralPart literal => literal.Content,
                    RoutePatternParameterPart parameter => parameter.ParameterPolicies.Any(p => p.Content is "int" or "long") ? "1" : "word",
                    _ => throw new InvalidOperationException($"{endpoint.RoutePattern.RawText}: a route part this test does not fill"),
                });
            }
        }

        var routed = endpoint.RoutePattern.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var query = (endpoint.Metadata.GetMetadata<MethodInfo>()?.GetParameters() ?? [])
            .Where(p => p.Name is { } name && !routed.Contains(name))
            .Select(p => (p.Name, Type: Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType))
            .Where(p => p.Type.IsPrimitive || p.Type == typeof(string) || p.Type == typeof(DateOnly))
            .Select(p => $"{p.Name}={(p.Type == typeof(bool) ? "true" : p.Type == typeof(DateOnly) ? "2026-12-01" : "1")}")
            .ToList();
        return query.Count == 0 ? path.ToString() : $"{path}?{string.Join('&', query)}";
    }

    /// <summary>The status and the error an endpoint answers; a write carries the body "null", which no write takes.</summary>
    private static async Task<(int Status, string? Error)> SendAsync(HttpClient client, string method, string path, string? csrf)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method != "GET")
        {
            request.Content = new StringContent("null", Encoding.UTF8, "application/json");
        }

        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        using var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        string? error = null;
        if (body.StartsWith('{'))
        {
            using var json = JsonDocument.Parse(body);
            error = json.RootElement.TryGetProperty("error", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString() : null;
        }

        return ((int)response.StatusCode, error);
    }
}
