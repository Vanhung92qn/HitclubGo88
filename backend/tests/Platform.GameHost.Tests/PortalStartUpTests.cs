using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.Infrastructure.Hosting;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// A portal's game host started as its deploy starts it: the settings the compose files write for a colour, a database every migration
/// ran on, every game's switch open, the real clock. A background service that throws ends its whole process (the host's own
/// BackgroundServiceExceptionBehavior, StopHost), so a colour with one is never healthy and the deploy stops at it: on 2026-12-28 the
/// guests of Baccarat Live (324) and Long Bảo (328), whose store asked for a paytable their games have none of. A game's own tests
/// start hosts of their own settings; this one starts the deploy's.
/// </summary>
public sealed partial class PortalStartUpTests(PostgresFixture fixture)
{
    /// <summary>How long the services are watched, in real time: the first pass of each, and the rounds their drivers open.</summary>
    private static readonly TimeSpan Watched = TimeSpan.FromSeconds(8);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("hitclub")]
    [InlineData("go88")]
    public async Task No_background_service_of_a_portals_game_host_fails_at_its_start(string portal)
    {
        var settings = Deployed();
        // The settings were read, the base file's and the portal's over them.
        Assert.Equal("true", settings["Baccarat:Live:Bots:Enabled"]);
        Assert.Equal("true", settings["Baccarat:Classic:Bots:Enabled"]);
        Assert.Equal("true", settings["Jackpot:Games:100:Enabled"]);

        await using var db = await fixture.CreateDatabaseAsync();
        await using (var open = db.App.CreateCommand(
                         """
                         UPDATE game.game_switch
                            SET open = true, changed_at = clock_timestamp(), changed_by = 'the tests', note = 'open for the tests'
                          WHERE NOT open
                         """))
        {
            Assert.InRange(await open.ExecuteNonQueryAsync(Ct), 50, int.MaxValue);
        }

        await using var host = new PortalColour(db, portal, settings);
        using var client = host.CreateClient();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var services = host.Services.GetServices<IHostedService>().OfType<BackgroundService>().ToList();
        Assert.InRange(services.Count, 100, int.MaxValue);

        var watched = Stopwatch.StartNew();
        while (watched.Elapsed < Watched && !stopping.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }

        var failed = services
            .Where(service => service.ExecuteTask is { IsFaulted: true })
            .Select(service => $"{service.GetType().Name}: {service.ExecuteTask!.Exception!.GetBaseException()}")
            .ToList();
        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed));
        Assert.False(stopping.IsCancellationRequested, "The host stopped by itself.");

        // The live tables' guests were among them, and on: a roster whose table has no guests returns at once.
        Assert.False(Assert.Single(services, service => service is BaccaratLiveCrowdRoster).ExecuteTask!.IsCompleted);

        // What a deploy waits on before it sends the players to the new colour (HealthProbe).
        using var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    /// <summary>
    /// What the compose files write for a portal's game host: the app's environment of deploy/compose.yml, then the portal's of
    /// deploy/compose.portal.yml over it. A value .env must give (<c>${NAME:?…}</c>) is left to the test; one it may give
    /// (<c>${NAME:-value}</c>) is the file's own.
    /// </summary>
    private static Dictionary<string, string> Deployed()
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, anchor) in new[] { ("compose.yml", "app-env"), ("compose.portal.yml", "portal-env"), ("compose.portal.yml", "portal-app-env") })
        {
            var lines = File.ReadAllLines(Path.Combine(FaqImageFiles.Root, "deploy", file));
            var head = Array.FindIndex(lines, line => line.EndsWith($": &{anchor}", StringComparison.Ordinal));
            Assert.True(head >= 0, $"deploy/{file}: no &{anchor}");
            var written = lines[(head + 1)..]
                .Where(line => line.Trim() is { Length: > 0 } text && text[0] != '#')
                .TakeWhile(line => Indent(line) > Indent(lines[head]))
                .Select(line => Setting().Match(line))
                .Where(match => match.Success)
                .ToList();
            Assert.NotEmpty(written);
            foreach (var setting in written)
            {
                var value = Optional().Replace(setting.Groups["value"].Value, match => match.Groups["value"].Value);
                if (!value.Contains("${", StringComparison.Ordinal))
                {
                    settings[setting.Groups["name"].Value.Replace("__", ":", StringComparison.Ordinal)] = value;
                }
                else if (Pool().Match(value) is { Success: true } pool)
                {
                    settings[PoolSize] = pool.Groups["size"].Value;
                }
            }
        }

        return settings;
    }

    /// <summary>The connections a host of the portal may hold, kept out of its settings: the test's own connection string carries it.</summary>
    private const string PoolSize = "the pool's size";

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    [GeneratedRegex("""^\s*(?<name>[A-Za-z0-9]+(?:__[A-Za-z0-9]+)+):\s+"(?<value>.*)"\s*$""")]
    private static partial Regex Setting();

    [GeneratedRegex(@"\$\{[A-Z0-9_]+:?-(?<value>[^}]*)\}")]
    private static partial Regex Optional();

    [GeneratedRegex(@"Maximum Pool Size=(?<size>\d+)")]
    private static partial Regex Pool();

    /// <summary>One colour of the portal's game host, on the test's database.</summary>
    private sealed class PortalColour(TestDatabase db, string portal, Dictionary<string, string> settings) : GameHostFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            foreach (var (name, value) in settings.Where(setting => setting.Key != PoolSize))
            {
                builder.UseSetting(name, value);
            }

            var database = new NpgsqlConnectionStringBuilder(db.AppConnectionString)
            {
                MaxPoolSize = int.Parse(settings[PoolSize], CultureInfo.InvariantCulture),
            };
            builder.UseSetting("ConnectionStrings:Platform", database.ConnectionString);
            builder.UseSetting("Platform:Portal", portal);
            builder.UseSetting("Platform:PublicOrigin", "https://portal.test");
            builder.UseSetting("Tables:Slot", "1");
            // The fixture's databases are stamped with Sunwin's name: the guard reads this one's as the portal's.
            builder.ConfigureTestServices(services => services.AddSingleton<IPortalStampReader>(new NamedPortalStamp(portal)));
        }
    }
}
