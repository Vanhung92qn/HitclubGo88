using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The worker's live registrations (docs/THIET-KE-LIVE.md §4.2, §4.7): off, the lane registers nothing; on, it needs the seed
/// directory or the host dies at startup naming the key; on, the C5 feeds run off ONE seed reloader and the Sunwin feeds only with
/// their own switch (one process holds the seed's Sunwin sockets), each an isolated provider; the video broker stays off until its
/// own switch. No database: only what is registered, and the providers it builds.
/// </summary>
public sealed class LiveRegistrationTests
{
    [Fact]
    public void Live_off_registers_no_feed_no_seed_and_no_broker()
    {
        var services = Register(new Dictionary<string, string?>());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ILiveStreamProvider));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(LiveSeedFile));
        Assert.Empty(HostedOfTheLane(services));
    }

    [Fact]
    public void Live_on_without_a_seed_directory_stops_the_host_at_startup_naming_the_key()
    {
        var failed = Assert.Throws<InvalidOperationException>(() => Register(new Dictionary<string, string?> { ["Live:Enabled"] = "true" }));

        Assert.Contains("Live:SeedDirectory", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Live_on_runs_the_seven_C5_tables_alone_off_one_seed_reloader_and_opens_no_Sunwin_socket_nor_broker()
    {
        var values = new Dictionary<string, string?>
        {
            ["Live:Enabled"] = "true",
            ["Live:SeedDirectory"] = "/live-seed",
            ["Live:ProxyUrl"] = "socks5://live-gost:1080",
        };
        var services = Register(values);

        // The upstream feeds only the newest socket of a token: the seed's Sunwin sockets are another process's until
        // Live:Sunwin:Enabled says otherwise (docs/THIET-KE-LIVE.md §4.7) — no Sunwin game is served, nothing can open one.
        Assert.Equal(C5GameOptions.All.Select(g => g.GameId).Order(), GamesServed(values));
        Assert.Contains(328, GamesServed(values));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(SunwinFeedClient));
        var hosted = HostedOfTheLane(services);
        Assert.Single(hosted, t => t == typeof(LiveSeedReloader));
        Assert.Single(hosted, t => t == typeof(LiveIngestionService));
        Assert.DoesNotContain(typeof(LiveTokenBroker), hosted);
    }

    [Fact]
    public void The_Sunwin_switch_adds_the_Sunwin_feeds_beside_the_C5_ones_as_isolated_providers()
    {
        var values = new Dictionary<string, string?>
        {
            ["Live:Enabled"] = "true",
            ["Live:SeedDirectory"] = "/live-seed",
            ["Live:Sunwin:Enabled"] = "true",
        };

        Assert.Equal(C5GameOptions.All.Select(g => g.GameId).Append(305).Append(306).Order(), GamesServed(values));
        Assert.Equal(2, Register(values).Count(d => d.ServiceType == typeof(ILiveStreamProvider)));
    }

    [Fact]
    public void The_Sunwin_switch_alone_turns_nothing_on()
    {
        var services = Register(new Dictionary<string, string?> { ["Live:Sunwin:Enabled"] = "true", ["Live:SeedDirectory"] = "/live-seed" });

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ILiveStreamProvider));
        Assert.Empty(HostedOfTheLane(services));
    }

    [Fact]
    public void The_video_broker_runs_only_with_its_own_switch_and_shares_the_one_seed_reloader()
    {
        var services = Register(new Dictionary<string, string?>
        {
            ["Live:Enabled"] = "true",
            ["Live:SeedDirectory"] = "/live-seed",
            ["Live:Video:Enabled"] = "true",
        });

        var hosted = HostedOfTheLane(services);
        Assert.Single(hosted, t => t == typeof(LiveTokenBroker));
        Assert.Single(hosted, t => t == typeof(LiveSeedReloader));
    }

    [Fact]
    public void The_broker_and_the_feeds_share_one_C5_client_and_the_broker_is_built_whole()
    {
        var services = Register(new Dictionary<string, string?>
        {
            ["Live:Enabled"] = "true",
            ["Live:SeedDirectory"] = "/live-seed",
            ["Live:Video:Enabled"] = "true",
        });
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton(NpgsqlDataSource.Create("Host=127.0.0.1;Database=never-opened"));
        using var provider = services.BuildServiceProvider();

        // The broker mints the C5 tables' video too (C3a.2): it is built with everything it needs, nothing connected.
        Assert.Single(provider.GetServices<IHostedService>().OfType<LiveTokenBroker>());
        // Both registrations want the C5 client: registered once, its default headers once (not a doubled User-Agent).
        using var c5 = provider.GetRequiredService<IHttpClientFactory>().CreateClient(Platform.Infrastructure.Games.Live.C5.C5AuthClient.ClientName);
        var headers = c5.DefaultRequestHeaders.ToString();
        Assert.Equal(1, CountOf(headers, "Mozilla/5.0"));
        Assert.Equal(1, CountOf(headers, "application/json"));
    }

    private static int CountOf(string text, string part) => (text.Length - text.Replace(part, "", StringComparison.Ordinal).Length) / part.Length;

    // As the worker's Program.cs calls them, in its order.
    private static ServiceCollection Register(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLiveTokenBroker(configuration);
        services.AddLiveIngestion(configuration);
        return services;
    }

    /// <summary>
    /// The games the registered feeds serve, the providers built as the worker's host would build them — over a database that
    /// is never opened here (building a provider connects nothing; only running one does).
    /// </summary>
    private static List<int> GamesServed(Dictionary<string, string?> values)
    {
        var services = Register(values);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(NpgsqlDataSource.Create("Host=127.0.0.1;Database=never-opened"));
        using var provider = services.BuildServiceProvider();
        return [.. provider.GetServices<ILiveStreamProvider>().SelectMany(p => p.GameIds).Order()];
    }

    private static List<Type> HostedOfTheLane(ServiceCollection services) =>
        services.Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .Where(t => t is not null && t.Namespace == typeof(LiveSeedFile).Namespace)
            .Select(t => t!)
            .ToList();
}
