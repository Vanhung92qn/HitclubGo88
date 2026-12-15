using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// How a host is composed of its blocks (HostModules, docs/KE-HOACH-TAI-CAU-TRUC.md §2.3, step B1): every block's services in the
/// list's order before the host is built, every block's endpoints in the same order after — what the container gives back in order
/// (the hosted services' start, the drain) follows the list — and a block listed twice stops the host before anything is registered.
/// </summary>
public sealed class HostModulesTests
{
    [Fact]
    public void Every_blocks_services_are_added_in_the_lists_order_then_every_blocks_endpoints_mapped_in_the_same_order()
    {
        var calls = new List<string>();
        IHostModule[] modules = [new First(calls), new Second(calls), new Third(calls)];
        var builder = WebApplication.CreateSlimBuilder();

        builder.AddModules(modules);
        Assert.Equal(["add First", "add Second", "add Third"], calls);
        // The container gives a service registered by several blocks back in the list's order.
        Assert.Equal(["First", "Second", "Third"], builder.Services.Where(service => service.ServiceType == typeof(Mark)).Select(service => ((Mark)service.ImplementationInstance!).By));

        var app = builder.Build();
        app.MapModules(modules);
        Assert.Equal(["add First", "add Second", "add Third", "map First", "map Second", "map Third"], calls);
    }

    [Fact]
    public void A_block_listed_twice_stops_the_host_naming_its_type_before_any_block_is_added()
    {
        var calls = new List<string>();
        IHostModule[] modules = [new First(calls), new Second(calls), new First(calls)];
        var builder = WebApplication.CreateSlimBuilder();

        var refused = Assert.Throws<InvalidOperationException>(() => builder.AddModules(modules));

        Assert.Contains(typeof(First).FullName!, refused.Message, StringComparison.Ordinal);
        Assert.Empty(calls);
        Assert.DoesNotContain(builder.Services, service => service.ServiceType == typeof(Mark));
    }

    [Fact]
    public void Two_blocks_of_one_kind_of_host_are_two_types_each_listed_once()
    {
        var calls = new List<string>();
        IGameHostModule[] modules = [new GameVersion(calls), new OtherGameVersion(calls)];

        WebApplication.CreateSlimBuilder().AddModules(modules);

        Assert.Equal(["add GameVersion", "add OtherGameVersion"], calls);
    }

    private sealed record Mark(string By);

    private abstract class Recording(List<string> calls) : IHostModule
    {
        private string Name => GetType().Name;

        public void AddServices(WebApplicationBuilder builder)
        {
            calls.Add($"add {Name}");
            builder.Services.AddSingleton(new Mark(Name));
        }

        public void MapEndpoints(WebApplication app) => calls.Add($"map {Name}");
    }

    private sealed class First(List<string> calls) : Recording(calls);

    private sealed class Second(List<string> calls) : Recording(calls);

    private sealed class Third(List<string> calls) : Recording(calls);

    private sealed class GameVersion(List<string> calls) : Recording(calls), IGameHostModule;

    private sealed class OtherGameVersion(List<string> calls) : Recording(calls), IGameHostModule;
}
