using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Identity.Tests;

/// <summary>
/// A Bot API of its own on 127.0.0.1 (docs/THIET-KE-XAC-MINH-SDT.md §10): getMe, getUpdates (a long poll over the updates a test queues),
/// sendMessage (recorded, so a test reads the code the bot sent) and deleteWebhook, at <c>/bot&lt;token&gt;/&lt;method&gt;</c> like the real
/// one. A test makes a method fail with a status and a body, or answer late. The real HTTP stack runs between the bot and it.
/// </summary>
internal sealed class FakeTelegram : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<JsonObject> _updates = new();
    private readonly ConcurrentDictionary<string, (int Status, string Body)> _failures = new();
    private readonly ConcurrentDictionary<string, TimeSpan> _delays = new();
    private readonly ConcurrentDictionary<string, (long Id, string Username)> _bots = new();
    private readonly ConcurrentQueue<Call> _calls = new();
    private int _polling;
    private int _mostPolling;
    private int _stopped;

    private FakeTelegram(WebApplication app, Uri address)
    {
        _app = app;
        Base = address;
    }

    public sealed record Call(string Token, string Method, JsonElement Body);

    public sealed record Sent(string Token, long ChatId, string Text, bool ShareButton);

    public Uri Base { get; }

    public IReadOnlyList<Call> Calls => [.. _calls];

    /// <summary>The most getUpdates that were in flight at once.</summary>
    public int MostPolling => Volatile.Read(ref _mostPolling);

    public IReadOnlyList<Sent> Messages => [.. _calls
        .Where(c => c.Method == "sendMessage")
        .Select(c => new Sent(
            c.Token,
            c.Body.GetProperty("chat_id").GetInt64(),
            c.Body.GetProperty("text").GetString()!,
            c.Body.TryGetProperty("reply_markup", out _)))];

    public static async Task<FakeTelegram> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        FakeTelegram? fake = null;
        // Not "/bot{token}/{method}": ASP.NET matches a complex segment from the right, so a token that holds "bot" itself
        // ("…anotherbot…") would never match. The segment is taken whole and its "bot" cut off here.
        app.MapPost("/{segment}/{method}", async (string segment, string method, HttpContext http) =>
            segment.StartsWith("bot", StringComparison.Ordinal)
                ? await fake!.AnswerAsync(segment["bot".Length..], method, http)
                : Results.NotFound());
        await app.StartAsync();
        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
        fake = new FakeTelegram(app, address);
        return fake;
    }

    /// <summary>A token that is a bot: getMe answers with its id and username.</summary>
    public void Bot(string token, long id, string username) => _bots[token] = (id, username);

    public void Fail(string method, int status, string description) =>
        _failures[method] = (status, new JsonObject { ["ok"] = false, ["error_code"] = status, ["description"] = description }.ToJsonString());

    public void FailWithBody(string method, int status, string body) => _failures[method] = (status, body);

    public void Heal(string method) => _failures.TryRemove(method, out _);

    public void Delay(string method, TimeSpan by) => _delays[method] = by;

    public void Queue(JsonObject update) => _updates.Enqueue(update);

    public static JsonObject Contact(long updateId, long from, string phone, long? contactUser, string chatType = "private", long? chat = null) => new()
    {
        ["update_id"] = updateId,
        ["message"] = new JsonObject
        {
            ["message_id"] = updateId,
            ["from"] = new JsonObject { ["id"] = from, ["is_bot"] = false },
            ["chat"] = new JsonObject { ["id"] = chat ?? from, ["type"] = chatType },
            ["contact"] = contactUser is { } user
                ? new JsonObject { ["phone_number"] = phone, ["user_id"] = user }
                : new JsonObject { ["phone_number"] = phone },
        },
    };

    public static JsonObject Text(long updateId, long from, string text, string chatType = "private") => new()
    {
        ["update_id"] = updateId,
        ["message"] = new JsonObject
        {
            ["message_id"] = updateId,
            ["from"] = new JsonObject { ["id"] = from, ["is_bot"] = false },
            ["chat"] = new JsonObject { ["id"] = from, ["type"] = chatType },
            ["text"] = text,
        },
    };

    /// <summary>Stops listening (a test may do it early, to make the address refuse connections); twice is harmless.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private async Task<IResult> AnswerAsync(string token, string method, HttpContext http)
    {
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(http.Request.Body);
        _calls.Enqueue(new Call(token, method, body));
        if (_delays.TryGetValue(method, out var delay))
        {
            await Task.Delay(delay);
        }

        if (_failures.TryGetValue(method, out var failure))
        {
            return Results.Content(failure.Body, "application/json", statusCode: failure.Status);
        }

        if (!_bots.TryGetValue(token, out var bot))
        {
            return Results.Json(new { ok = false, error_code = 401, description = "Unauthorized" }, statusCode: 401);
        }

        // As Telegram: HTML it cannot parse is a 400, and the message is not sent.
        if (method == "sendMessage"
            && body.TryGetProperty("parse_mode", out var mode) && mode.GetString() == "HTML"
            && TelegramHtml.Problem(body.GetProperty("text").GetString()!) is { } problem)
        {
            return Results.Json(new { ok = false, error_code = 400, description = "Bad Request: can't parse entities: " + problem }, statusCode: 400);
        }

        return method switch
        {
            "getMe" => Ok(new JsonObject { ["id"] = bot.Id, ["is_bot"] = true, ["username"] = bot.Username }),
            "getUpdates" => Ok(await PollAsync(body)),
            "sendMessage" => Ok(new JsonObject { ["message_id"] = 1 }),
            "deleteWebhook" => Ok(JsonValue.Create(true)),
            _ => Results.Json(new { ok = false, error_code = 404, description = "Not Found" }, statusCode: 404),
        };
    }

    private async Task<JsonArray> PollAsync(JsonElement body)
    {
        var now = Interlocked.Increment(ref _polling);
        int seen;
        while ((seen = Volatile.Read(ref _mostPolling)) < now && Interlocked.CompareExchange(ref _mostPolling, now, seen) != seen)
        {
        }

        try
        {
            var offset = body.TryGetProperty("offset", out var o) ? o.GetInt64() : 0;
            var until = DateTime.UtcNow.AddSeconds(body.TryGetProperty("timeout", out var t) ? t.GetInt32() : 0);
            while (true)
            {
                var ready = _updates.Where(u => (long)u["update_id"]! >= offset).OrderBy(u => (long)u["update_id"]!).ToList();
                if (ready.Count > 0 || DateTime.UtcNow >= until)
                {
                    return [.. ready.Select(u => u.DeepClone())];
                }

                await Task.Delay(20);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _polling);
        }
    }

    private static IResult Ok(JsonNode? result) =>
        Results.Content(new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString(), "application/json");
}
