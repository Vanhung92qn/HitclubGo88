using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Board;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Relay;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// The worker's live registrations (docs/THIET-KE-NGUON-LIVE-CHUNG.md §11): off, the lane runs nothing; a relay's receiving server runs the
/// relay's client and the pop recorder over the mirror it fills; a relay half set stops the host at startup. No database: only what is
/// registered.
/// </summary>
public sealed class LiveRegistrationTests
{
    [Fact]
    public void Live_off_runs_nothing_of_the_lane()
    {
        Assert.Empty(HostedOfTheLane(Register(new Dictionary<string, string?> { ["Live:Enabled"] = "true" })));
    }

    [Fact]
    public void A_receiving_server_runs_the_relays_client_and_the_pop_recorder_once_each()
    {
        var hosted = HostedOfTheLane(Register(new Dictionary<string, string?>
        {
            ["Live:Mode"] = "Relay",
            ["Live:Relay:Url"] = "https://source.example",
            ["Live:Relay:Key"] = "lr_key",
        }));

        Assert.Equal([typeof(LiveRelayClient), typeof(LiveSunwinPopRecorder)], hosted.OrderBy(t => t.Name));
    }

    [Fact]
    public void A_relay_half_set_stops_the_host_at_startup()
    {
        Assert.Throws<InvalidOperationException>(() => Register(new Dictionary<string, string?> { ["Live:Relay:Url"] = "https://source.example" }));
    }

    [Fact]
    public void The_livestream_pages_board_is_read_when_its_address_is_set_beside_the_relay_or_without_it()
    {
        const string Page = "https://livestream.example";
        Assert.Equal([typeof(LiveBoardClient)], HostedOfTheLane(Register(new Dictionary<string, string?> { ["Live:Board:Url"] = Page })));
        Assert.Contains(typeof(LiveBoardClient), HostedOfTheLane(Register(new Dictionary<string, string?>
        {
            ["Live:Mode"] = "Relay",
            ["Live:Relay:Url"] = "https://source.example",
            ["Live:Relay:Key"] = "lr_key",
            ["Live:Board:Url"] = Page,
        })));
        Assert.Empty(HostedOfTheLane(Register(new Dictionary<string, string?> { ["Live:Board:Url"] = "" })));
        Assert.Throws<InvalidOperationException>(() => Register(new Dictionary<string, string?> { ["Live:Board:Url"] = "http://livestream.example" }));
    }

    // As the worker's Program.cs calls them, in its order.
    private static ServiceCollection Register(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLiveRelayClient(configuration);
        services.AddLiveBoardClient(configuration);
        services.AddLiveSunwinPopRecorder(configuration);
        return services;
    }

    private static List<Type> HostedOfTheLane(ServiceCollection services) =>
        services.Where(d => d.ServiceType == typeof(IHostedService))
            .Select(d => d.ImplementationType)
            .Where(t => t is not null && t.Namespace!.StartsWith(typeof(LiveOptions).Namespace!, StringComparison.Ordinal))
            .Select(t => t!)
            .ToList();
}
