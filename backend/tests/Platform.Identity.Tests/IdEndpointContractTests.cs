using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// services.id over HTTP, through the real API pipeline, against a real database: the exact reply shapes the client
/// reads (docs/HOP-DONG-DANG-NHAP.md), and never a body status 500 — the client answers that by refreshing through /id
/// itself (GameHTTPNetwork.ts:116-120), so a 500 here would loop.
/// </summary>
public sealed class IdEndpointContractTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetTime_returns_the_server_time_in_milliseconds_as_a_string()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var reply = await ReadAsync(await client.GetAsync("/id?command=getTime", Ct));

        AssertKeys(reply.RootElement, "status", "data");
        Assert.Equal(0, reply.RootElement.GetProperty("status").GetInt32());
        AssertKeys(reply.RootElement.GetProperty("data"), "message");
        var millis = long.Parse(reply.RootElement.GetProperty("data").GetProperty("message").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(millis, before - 1_000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1_000);
    }

    [Fact]
    public async Task Register_login_loginToken_refreshToken_and_logout_have_the_shapes_the_client_reads()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();

        using var registered = await PostAsync(client, new { command = "register", username = "Contract01", password = "secret123", displayName = "ContractShow1", platformId = 5, deviceId = "d-1", hash = "ignored", timestamp = "1" });
        var tokens = AssertLoginReply(registered, "contract01", "contractshow1");

        using var loggedIn = await PostAsync(client, new { command = "login", username = "contract01", password = "secret123", platformId = "4", deviceId = "d-1" });
        // P4.2: the sign-in replaced the sign-up's login (one live login per player, docs/THIET-KE-P4.md §4.5.1).
        tokens = AssertLoginReply(loggedIn, "contract01", "contractshow1");

        using var resumed = await PostAsync(client, new { command = "loginToken", refreshToken = tokens.Refresh, platformId = 4, deviceId = "d-1", hash = "x", timestamp = "1" });
        var resumedTokens = AssertLoginReply(resumed, "contract01", "contractshow1");
        Assert.Equal(tokens.Ws, resumedTokens.Ws);

        using var refreshed = await ReadAsync(await client.GetAsync($"/id?command=refreshToken&refreshToken={resumedTokens.Refresh}", Ct));
        AssertKeys(refreshed.RootElement, "status", "data");
        Assert.Equal(0, refreshed.RootElement.GetProperty("status").GetInt32());
        AssertKeys(refreshed.RootElement.GetProperty("data"), "accessToken");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/id")
        {
            Content = JsonContent.Create(new { command = "logout", refreshToken = resumedTokens.Refresh }),
        };
        request.Headers.TryAddWithoutValidation("Authorization", resumedTokens.Access);
        using var loggedOut = await ReadAsync(await client.SendAsync(request, Ct));
        AssertKeys(loggedOut.RootElement, "status", "data");
        Assert.Equal(0, loggedOut.RootElement.GetProperty("status").GetInt32());
        AssertKeys(loggedOut.RootElement.GetProperty("data"));

        using var afterLogout = await PostAsync(client, new { command = "loginToken", refreshToken = resumedTokens.Refresh });
        AssertError(afterLogout, 401, IdentityMessages.SessionEnded);
    }

    [Fact]
    public async Task Errors_are_a_message_with_status_1_401_for_an_ended_login_or_404_for_a_locked_account_and_never_500()
    {
        await using var api = await ApiAsync();
        var client = api.CreateClient();
        using var _ = await PostAsync(client, new { command = "register", username = "errors001", password = "secret123", displayName = "errorsshow1" });

        using var wrongPassword = await PostAsync(client, new { command = "login", username = "errors001", password = "secret124" });
        using var taken = await PostAsync(client, new { command = "register", username = "errors001", password = "secret123", displayName = "errorsshow2" });
        using var free = await PostAsync(client, new { command = "checkUserByUsernameOnWeb", username = "errors002", brand = "sun.win", hash = "x" });
        using var notFree = await PostAsync(client, new { command = "checkUserByUsernameOnWeb", username = "errors001" });
        using var unknownCommand = await PostAsync(client, new { command = "submitOTP", otp = "1" });
        using var notJson = await PostRawAsync(client, "{this is not json");
        using var wrongTypes = await PostRawAsync(client, """{"command":"login","username":12,"password":["x"]}""");
        using var huge = await PostRawAsync(client, "{\"command\":\"login\",\"username\":\"" + new string('a', 40_000) + "\"}");
        using var unknownGet = await ReadAsync(await client.GetAsync("/id?command=nothing", Ct));
        using var badRefresh = await ReadAsync(await client.GetAsync("/id?command=refreshToken&refreshToken=rt_bogus", Ct));

        AssertError(wrongPassword, 1, IdentityMessages.WrongCredentials);
        AssertError(taken, 1, IdentityMessages.UsernameTaken);
        Assert.Equal(0, free.RootElement.GetProperty("status").GetInt32());
        AssertError(notFree, 1, IdentityMessages.UsernameTaken);
        AssertError(unknownCommand, 1, IdentityMessages.Unsupported);
        AssertError(notJson, 1, IdentityMessages.Unsupported);
        AssertError(wrongTypes, 1, IdentityMessages.Unsupported);
        AssertError(huge, 1, IdentityMessages.Unsupported);
        AssertError(unknownGet, 1, IdentityMessages.Unsupported);
        AssertError(badRefresh, 401, IdentityMessages.SessionEnded);

        await using (var lockIt = api.Db.Admin.CreateCommand("UPDATE identity.player SET status = 2 WHERE username = 'errors001'"))
        {
            await lockIt.ExecuteNonQueryAsync(Ct);
        }

        using var locked = await PostAsync(client, new { command = "login", username = "errors001", password = "secret123" });
        AssertError(locked, 404, IdentityMessages.Locked);
    }

    [Fact]
    public async Task No_credential_reaches_the_logs_even_the_refresh_token_sent_in_a_query()
    {
        var logs = new CapturedLogs();
        await using var api = await ApiAsync(logs);
        var client = api.CreateClient();
        using var registered = await PostAsync(client, new { command = "register", username = "logs00001", password = "secret123", displayName = "logsshow01" });
        var tokens = AssertLoginReply(registered, "logs00001", "logsshow01");

        using var refreshed = await ReadAsync(await client.GetAsync($"/id?command=refreshToken&refreshToken={tokens.Refresh}", Ct));
        using var resumed = await PostAsync(client, new { command = "loginToken", refreshToken = tokens.Refresh });

        // The capture saw the request pipeline at all (a capture that saw nothing would also find no token).
        Assert.Contains(logs.Messages, m => m.Contains("signed up", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(tokens.Refresh, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains(tokens.Access, StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Messages, m => m.Contains("secret123", StringComparison.Ordinal));
    }

    private static (string Access, string Refresh, string Ws) AssertLoginReply(JsonDocument reply, string username, string displayName)
    {
        var root = reply.RootElement;
        AssertKeys(root, "status", "data");
        Assert.Equal(0, root.GetProperty("status").GetInt32());
        var data = root.GetProperty("data");
        AssertKeys(data, "signature", "accessToken", "refreshToken", "wsToken", "info");
        AssertKeys(data.GetProperty("info"), "username", "displayName");
        Assert.Equal(username, data.GetProperty("info").GetProperty("username").GetString());
        Assert.Equal(displayName, data.GetProperty("info").GetProperty("displayName").GetString());
        // StringUtils.decodeJWT must return null: no dots (a JWT has two).
        Assert.DoesNotContain('.', data.GetProperty("wsToken").GetString()!);
        return (data.GetProperty("accessToken").GetString()!, data.GetProperty("refreshToken").GetString()!, data.GetProperty("wsToken").GetString()!);
    }

    private static void AssertError(JsonDocument reply, int status, string message)
    {
        AssertKeys(reply.RootElement, "status", "data");
        Assert.Equal(status, reply.RootElement.GetProperty("status").GetInt32());
        AssertKeys(reply.RootElement.GetProperty("data"), "message");
        Assert.Equal(message, reply.RootElement.GetProperty("data").GetProperty("message").GetString());
    }

    /// <summary>Exactly these keys, spelled exactly so: a renamed or extra key fails here, not in the client.</summary>
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static async Task<JsonDocument> PostAsync(HttpClient client, object body) =>
        await ReadAsync(await client.PostAsJsonAsync("/id", body, Ct));

    private static async Task<JsonDocument> PostRawAsync(HttpClient client, string body) =>
        await ReadAsync(await client.PostAsync("/id", new StringContent(body, Encoding.UTF8, "application/json"), Ct));

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            // Every reply is HTTP 200: the client shows data.message, but only a generic error for an HTTP failure.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        }
    }

    private async Task<ApiOverDatabase> ApiAsync(CapturedLogs? logs = null) => new(await fixture.CreateDatabaseAsync(), logs);

}

/// <summary>Every log message of a host, formatted, with the exception text, at every level.</summary>
internal sealed class CapturedLogs : ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => [.. _messages];

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Capture(CapturedLogs owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner._messages.Enqueue($"{category} {formatter(state, exception)} {exception}");
    }
}
