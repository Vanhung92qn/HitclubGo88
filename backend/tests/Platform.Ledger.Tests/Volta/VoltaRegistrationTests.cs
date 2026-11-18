using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Volta;
using Platform.Infrastructure.Games.Volta;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// The Volta feeds in the worker (docs/THIET-KE-VOLTA.md §B.5.4): each under its own switch, off by default — <c>Live:Enabled</c> alone opens
/// no Volta socket — and on, an isolated provider serving its one game that writes the pages' display tables (the live monitor runs the same
/// feed without them).
/// </summary>
public sealed class VoltaRegistrationTests
{
    private static Dictionary<string, string?> Live(params (string Key, string Value)[] more)
    {
        var values = new Dictionary<string, string?> { ["Live:Enabled"] = "true", ["Live:SeedDirectory"] = "/live-seed" };
        foreach (var (key, value) in more)
        {
            values[key] = value;
        }

        return values;
    }

    [Fact]
    public void Live_on_opens_no_Volta_socket_until_a_Volta_switch_says_so()
    {
        var values = Live();

        Assert.Equal([320, 321, 322, 323, 324, 327, 329], GamesServed(values, out var sink));
        Assert.Null(sink);
        Assert.DoesNotContain(Register(values), d => d.ServiceType == typeof(VoltaFeedWebSocket) || d.ServiceType == typeof(VoltaBalanceFeedWebSocket));
    }

    [Fact]
    public void Each_switch_adds_its_own_game_as_an_isolated_provider_that_writes_the_display_tables()
    {
        Assert.Equal([313, 320, 321, 322, 323, 324, 327, 329], GamesServed(Live(("Live:Volta:Classic:Enabled", "true")), out var classic));
        Assert.IsType<VoltaMatchStore>(classic);
        Assert.Equal([320, 321, 322, 323, 324, 325, 327, 329], GamesServed(Live(("Live:Volta:Balance:Enabled", "true")), out _));

        var both = Live(("Live:Volta:Classic:Enabled", "true"), ("Live:Volta:Balance:Enabled", "true"));
        Assert.Equal([313, 320, 321, 322, 323, 324, 325, 327, 329], GamesServed(both, out _));
        Assert.Equal(3, Register(both).Count(d => d.ServiceType == typeof(ILiveStreamProvider)));
    }

    [Fact]
    public void A_Volta_switch_without_Live_on_turns_nothing_on()
    {
        var values = new Dictionary<string, string?> { ["Live:Volta:Classic:Enabled"] = "true", ["Live:Volta:Balance:Enabled"] = "true" };

        Assert.DoesNotContain(Register(values), d => d.ServiceType == typeof(ILiveStreamProvider) || d.ServiceType == typeof(IVoltaMatchSink));
    }

    private static ServiceCollection Register(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLiveTokenBroker(configuration);
        services.AddLiveIngestion(configuration);
        return services;
    }

    /// <summary>The games the registered feeds serve, built as the worker would build them over a database never opened here.</summary>
    private static List<int> GamesServed(Dictionary<string, string?> values, out IVoltaMatchSink? sink)
    {
        var services = Register(values);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(NpgsqlDataSource.Create("Host=127.0.0.1;Database=never-opened"));
        services.AddLogging();
        using var provider = services.BuildServiceProvider();
        sink = provider.GetService<IVoltaMatchSink>();
        return [.. provider.GetServices<ILiveStreamProvider>().SelectMany(p => p.GameIds).Order()];
    }
}
