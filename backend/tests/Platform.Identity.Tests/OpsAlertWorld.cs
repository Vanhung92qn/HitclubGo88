using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The operations alerts' world (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17): a migrated database, a fake Bot API, a fake healthchecks.io, the
/// worker's bot resolved from the worker's own registrations (AddPhoneVerification + AddOpsAlerts: the HttpClients without loggers, the
/// no-pool lock source) with every log line of every category captured, and the admin page's service as the admin host's role.
/// </summary>
internal sealed class OpsAlertWorld : IAsyncDisposable
{
    public const string Token = "123456789:AAEopsbotopsbotopsbotopsbotopsbot-_x";
    public const string Secret = "AAEopsbotopsbotopsbotopsbotopsbot-_x";
    public const long BotId = 123456789;
    public const string Username = "ops_test_bot";
    public const string PingUuid = "0f3b9c2e-1a4d-4e5f-9a8b-7c6d5e4f3a2b";
    public const string PingUrl = "https://hc-ping.com/" + PingUuid;

    public static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");

    /// <summary>Rounds paced by the manual clock (one a minute of it), everything else at once.</summary>
    public static readonly OpsAlertTimings Fast = new(
        Tick: TimeSpan.FromMilliseconds(10),
        RoundEvery: TimeSpan.FromMinutes(1),
        LockRetry: TimeSpan.FromMilliseconds(11),
        ErrorPause: TimeSpan.FromMilliseconds(12),
        LongPollSeconds: 0,
        CheckEvery: TimeSpan.FromHours(1));

    private OpsAlertWorld(TestDatabase db, FakeTelegram fake, FakePings pings, long actor, bool workerHasKey)
    {
        Db = db;
        Fake = fake;
        Pings = pings;
        Actor = actor;
        Clock = new ManualClock(new DateTimeOffset(2026, 12, 11, 3, 0, 0, TimeSpan.Zero));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = db.AppConnectionString,
                [TelegramOptions.ApiBaseConfigKey] = fake.Base.ToString(),
                [TelegramOptions.BotKeyConfigKey] = workerHasKey ? Key : null,
                [OpsAlertServiceCollectionExtensions.PingBaseKey] = pings.Base.ToString(),
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(db.App);
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        services.AddPhoneVerification(configuration);
        services.AddOpsAlerts(configuration, Fast);
        Provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Service = Provider.GetServices<IHostedService>().OfType<OpsAlertService>().Single();
        Bots = new OpsBotStore(db.App);
        Secrets = new OpsSecrets(Options(Key));
        Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        Admin = new OpsAlertAdmin(Backoffice, Secrets);
        fake.Bot(Token, BotId, Username);
    }

    public static string Key { get; } = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    public TestDatabase Db { get; }

    public FakeTelegram Fake { get; }

    public FakePings Pings { get; }

    public CapturedLogs Logs { get; } = new();

    public ManualClock Clock { get; }

    public ServiceProvider Provider { get; }

    /// <summary>The worker's bot, as its registrations build it.</summary>
    public OpsAlertService Service { get; }

    public OpsBotStore Bots { get; }

    /// <summary>The admin host's secrets (the same key as the worker's, unless the worker was given none).</summary>
    public OpsSecrets Secrets { get; }

    public NpgsqlDataSource Backoffice { get; }

    public OpsAlertAdmin Admin { get; }

    public long Actor { get; }

    public static async Task<OpsAlertWorld> CreateAsync(PostgresFixture fixture, bool workerHasKey = true)
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
            VALUES ('opsadmin', 'opsadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
            RETURNING id
            """);
        var actor = (long)(await insert.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        return new OpsAlertWorld(db, await FakeTelegram.StartAsync(), await FakePings.StartAsync(), actor, workerHasKey);
    }

    public static TelegramOptions Options(string? key) => TelegramOptions.FromConfiguration(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = key })
        .Build());

    /// <summary>The page's link → the binding's code.</summary>
    public static string CodeOf(OpsBindStarted started) => started.Link[(started.Link.IndexOf("?start=", StringComparison.Ordinal) + "?start=".Length)..];

    /// <summary>
    /// A token checked, a chat bound (777), the quiet hours none, the ping URL set, the switch on — through the page and the worker; the
    /// binding's code.
    /// </summary>
    public async Task<string> ReadyAsync(long chat = 777)
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(OpsAlertAdminOutcome.Done, await Admin.SetTokenAsync(Token, Actor, Ip, ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await Admin.SetQuietHoursAsync(0, 0, Actor, Ip, ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await Admin.SetPingAsync(PingUrl, Actor, Ip, ct));
        Assert.Equal(TimeSpan.Zero, await Service.TurnAsync(ct)); // getMe
        Assert.True((await Bots.ReadAsync(ct)).IsChecked);
        var (outcome, started) = await Admin.StartBindAsync(Actor, Ip, ct);
        Assert.Equal(OpsAlertAdminOutcome.Done, outcome);
        var code = CodeOf(started!);
        Fake.Queue(FakeTelegram.Text(500 + chat, chat, "/start " + code));
        await Service.TurnAsync(ct);
        Assert.Equal(chat, (await Bots.ReadAsync(ct)).ChatId);
        Assert.Equal(OpsAlertAdminOutcome.Done, await Admin.SetEnabledAsync(true, Actor, Ip, ct));
        return code;
    }

    /// <summary>The next round: the manual clock a round on, one turn.</summary>
    public async Task RoundAsync()
    {
        Clock.Advance(Fast.RoundEvery);
        await Service.TurnAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>The messages the bot sent (text, chat, and whether silent), in order.</summary>
    public IReadOnlyList<(long Chat, string Text, bool Silent)> Sent => [.. Fake.Calls
        .Where(c => c.Method == "sendMessage")
        .Select(c => (
            c.Body.GetProperty("chat_id").GetInt64(),
            c.Body.GetProperty("text").GetString()!,
            c.Body.TryGetProperty("disable_notification", out var silent) && silent.GetBoolean()))];

    public async ValueTask DisposeAsync()
    {
        await Provider.DisposeAsync();
        await Backoffice.DisposeAsync();
        await Fake.DisposeAsync();
        await Pings.DisposeAsync();
        await Db.DisposeAsync();
    }
}

/// <summary>A healthchecks.io of its own on 127.0.0.1: every POST recorded (path, body), answering 200 unless a test says otherwise.</summary>
internal sealed class FakePings : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<(string Path, string Body)> _pings = new();
    private int _status = StatusCodes.Status200OK;

    private FakePings(WebApplication app, Uri address)
    {
        _app = app;
        Base = address;
    }

    public Uri Base { get; }

    public IReadOnlyList<(string Path, string Body)> Pings => [.. _pings];

    public void Answer(int status) => Volatile.Write(ref _status, status);

    public static async Task<FakePings> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        FakePings? fake = null;
        app.MapPost("/{**path}", async (string path, HttpContext http) =>
        {
            using var reader = new StreamReader(http.Request.Body);
            fake!._pings.Enqueue(("/" + path, await reader.ReadToEndAsync()));
            return Results.Text("OK", statusCode: Volatile.Read(ref fake._status));
        });
        await app.StartAsync();
        var address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
        fake = new FakePings(app, address);
        return fake;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
