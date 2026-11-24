using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>
/// The Bot API client as the hosts register it (AddPhoneVerification), over the real HTTP stack to <see cref="FakeTelegram"/>: answers and
/// failures come back as their kind, and the token — which sits in the URL's path — reaches no log line, at any level, of any category,
/// and no exception (docs/THIET-KE-XAC-MINH-SDT.md §6.1).
/// </summary>
public sealed class TelegramBotApiTests
{
    private const string Token = "123456789:AAEtokentokentokentokentokentoken-_x";
    private const string Secret = "AAEtokentokentokentokentokentoken-_x";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_answer_and_failure_comes_back_as_its_kind_and_the_token_reaches_no_log_and_no_exception()
    {
        await using var fake = await FakeTelegram.StartAsync();
        fake.Bot(Token, 123456789, "lienhe_test_bot");
        var logs = new CapturedLogs();
        await using var provider = Services(fake.Base, logs, TimeSpan.FromMilliseconds(400));
        var api = provider.GetRequiredService<TelegramBotApi>();
        var failures = new List<TelegramCallException>();

        var me = await api.GetMeAsync(Token, Ct);
        Assert.Equal((123456789L, true, "lienhe_test_bot"), (me.Id, me.IsBot, me.Username));
        await api.SendMessageAsync(Token, 42, "chào", PhoneBotWords.ShareButton, Ct);
        Assert.Equal(new FakeTelegram.Sent(Token, 42, "chào", ShareButton: true), Assert.Single(fake.Messages));
        Assert.Empty(await api.GetUpdatesAsync(Token, 0, 0, Ct));

        async Task Expect(TelegramFailure failure, Func<Task> call, int? status)
        {
            var ex = await Assert.ThrowsAsync<TelegramCallException>(call);
            Assert.True(failure == ex.Failure, $"expected {failure}, got {ex.Failure} (HTTP {ex.Status})");
            Assert.Equal(status, ex.Status);
            Assert.Null(ex.InnerException);
            failures.Add(ex);
        }

        // Telegram HTML, no link preview; HTML Telegram cannot parse is a 400 like any other, and nothing is sent.
        var sent = Assert.Single(fake.Calls, c => c.Method == "sendMessage").Body;
        Assert.Equal("HTML", sent.GetProperty("parse_mode").GetString());
        Assert.True(sent.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
        await Expect(TelegramFailure.BadRequest, () => api.SendMessageAsync(Token, 42, "<i>x", null, Ct), 400);

        await Expect(TelegramFailure.Unauthorized, () => api.GetMeAsync("987654321:AAEanotherbotanotherbotanotherbot-1", Ct), 401);

        fake.Fail("sendMessage", 403, "Forbidden: bot was blocked by the user");
        await Expect(TelegramFailure.Forbidden, () => api.SendMessageAsync(Token, 42, "x", null, Ct), 403);
        fake.Fail("sendMessage", 400, "Bad Request: chat not found");
        await Expect(TelegramFailure.ChatNotFound, () => api.SendMessageAsync(Token, 42, "x", null, Ct), 400);
        fake.Fail("sendMessage", 400, "Bad Request: message text is empty");
        await Expect(TelegramFailure.BadRequest, () => api.SendMessageAsync(Token, 42, "x", null, Ct), 400);
        fake.FailWithBody("sendMessage", 429, """{"ok":false,"error_code":429,"description":"Too Many Requests: retry after 7","parameters":{"retry_after":7}}""");
        var limited = await Assert.ThrowsAsync<TelegramCallException>(() => api.SendMessageAsync(Token, 42, "x", null, Ct));
        Assert.Equal((TelegramFailure.RateLimited, TimeSpan.FromSeconds(7)), (limited.Failure, limited.RetryAfter));
        failures.Add(limited);
        fake.Fail("sendMessage", 500, "Internal Server Error");
        await Expect(TelegramFailure.ServerError, () => api.SendMessageAsync(Token, 42, "x", null, Ct), 500);
        Assert.True(failures[^1].MayHaveActed);
        fake.FailWithBody("sendMessage", 502, "<html>Bad Gateway</html>");
        await Expect(TelegramFailure.ServerError, () => api.SendMessageAsync(Token, 42, "x", null, Ct), 502);
        fake.Heal("sendMessage");

        fake.Fail("getUpdates", 409, "Conflict: terminated by other getUpdates request");
        await Expect(TelegramFailure.Conflict, () => api.GetUpdatesAsync(Token, 0, 0, Ct), 409);

        fake.Delay("getMe", TimeSpan.FromSeconds(3));
        await Expect(TelegramFailure.Unreachable, () => api.GetMeAsync(Token, Ct), null);
        Assert.True(failures[^1].MayHaveActed);

        // Nothing listens there any more: connection refused.
        var closed = fake.Base;
        await fake.DisposeAsync();
        await using (var gone = Services(closed, logs, TimeSpan.FromSeconds(2)))
        {
            await Expect(TelegramFailure.Unreachable, () => gone.GetRequiredService<TelegramBotApi>().GetMeAsync(Token, Ct), null);
        }

        // A value that is not a token is never put in a URL — nor repeated.
        var notAToken = await Assert.ThrowsAsync<ArgumentException>(() => api.GetMeAsync(Token + "\n", Ct));
        Assert.DoesNotContain(Secret, notAToken.Message, StringComparison.Ordinal);

        // The logs were seen (the failures are logged by method and kind), and none of them, nor any exception, holds the token.
        Assert.Contains(logs.Messages, m => m.Contains("sendMessage", StringComparison.Ordinal) && m.Contains("Forbidden", StringComparison.Ordinal));
        Assert.True(logs.Messages.Count >= failures.Count);
        Assert.DoesNotContain(logs.Messages, m => m.Contains(Secret, StringComparison.Ordinal) || m.Contains("123456789:", StringComparison.Ordinal));
        Assert.All(failures, ex => Assert.DoesNotContain(Secret, ex.ToString(), StringComparison.Ordinal));
        Assert.All(failures, ex => Assert.DoesNotContain("bot123456789", ex.ToString(), StringComparison.Ordinal));
    }

    /// <summary>The client as a host gets it, with every log line of every category captured at Trace.</summary>
    internal static ServiceProvider Services(Uri apiBase, CapturedLogs logs, TimeSpan? callLimit = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.ApiBaseConfigKey] = apiBase.ToString() })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddPhoneVerification(configuration);
        if (callLimit is { } limit)
        {
            services.AddSingleton(provider => new TelegramBotApi(
                provider.GetRequiredService<IHttpClientFactory>(), provider.GetRequiredService<ILogger<TelegramBotApi>>(), limit));
        }

        return services.BuildServiceProvider();
    }
}
