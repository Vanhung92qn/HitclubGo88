using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Infrastructure.Games.Live;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The worker's live registrations (docs/THIET-KE-LIVE.md §4.2): off, the lane registers nothing; on, it needs the seed directory
/// or the host dies at startup naming the key; on, both feeds (Sunwin, C5) run as isolated providers off ONE seed reloader, and
/// the video broker stays off until its own switch. No database: only what is registered.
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
    public void Live_on_runs_both_feeds_as_isolated_providers_off_one_seed_reloader_and_no_broker_yet()
    {
        var services = Register(new Dictionary<string, string?>
        {
            ["Live:Enabled"] = "true",
            ["Live:SeedDirectory"] = "/live-seed",
            ["Live:ProxyUrl"] = "socks5://live-gost:1080",
        });

        Assert.Equal(2, services.Count(d => d.ServiceType == typeof(ILiveStreamProvider)));
        var hosted = HostedOfTheLane(services);
        Assert.Single(hosted, t => t == typeof(LiveSeedReloader));
        Assert.Single(hosted, t => t == typeof(LiveIngestionService));
        Assert.DoesNotContain(typeof(LiveTokenBroker), hosted);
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

    // As the worker's Program.cs calls them, in its order.
    private static ServiceCollection Register(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLiveTokenBroker(configuration);
        services.AddLiveIngestion(configuration);
        return services;
    }

    private static List<Type> HostedOfTheLane(ServiceCollection services) =>
        services.Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .Where(t => t is not null && t.Namespace == typeof(LiveSeedFile).Namespace)
            .Select(t => t!)
            .ToList();
}
