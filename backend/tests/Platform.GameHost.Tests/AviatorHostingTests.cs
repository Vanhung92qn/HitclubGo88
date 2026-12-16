using System.Reflection;
using Games.Aviator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Tests;

/// <summary>
/// Every Aviator version's family parts — its options, draws, numbers, stores and round driver — are registered under its gid and never
/// without one (AviatorHosting, as BauCuaHosting): a part that forgot its key fails at startup instead of being handed another version's.
/// On the running host every version's driver runs and drains, each over its own store; and Sun Phung's own parts, the Sunwin wire, hold
/// only game 506's (docs/cong/SO-LUAT-NHOM-A.md §23: the Sunwin wire never tells a 2506 round).
/// </summary>
public sealed class AviatorHostingTests
{
    private static readonly Type[] FamilyParts =
    [
        typeof(AviatorOptions), typeof(IRandomSource), typeof(AviatorMetrics), typeof(IAviatorRoundStore), typeof(AviatorHistoryStore), typeof(AviatorDriver),
    ];

    [Fact]
    public void The_sunwin_wires_gid_is_sun_phungs_version()
    {
        Assert.Equal(AviatorVersions.SunPhungGameId, AviatorSunPhungWire.GameId);
        Assert.Equal(AviatorVersions.SunPhungGameId, AviatorSunPhungGame.GameId);
        Assert.Same(AviatorVersions.Of(AviatorVersions.SunPhungGameId), AviatorSunPhungGame.Production.Version);
    }

    [Fact]
    public void No_family_part_of_a_version_is_registered_without_its_games_key()
    {
        var services = new ServiceCollection().AddAviator(new ConfigurationBuilder().Build());

        foreach (var part in FamilyParts)
        {
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == part && !descriptor.IsKeyedService);
            Assert.Equal(
                AviatorVersions.All.Select(gameId => (object)gameId),
                services.Where(descriptor => descriptor.ServiceType == part).Select(descriptor => descriptor.ServiceKey));
        }

        // Every version whose rules have a jackpot — both — gives its driver one, under its own gid.
        Assert.All(AviatorVersions.All, gameId => Assert.NotNull(AviatorVersions.Of(gameId).Jackpot));
        Assert.Equal(
            AviatorVersions.All.Select(gameId => (object)gameId),
            services.Where(descriptor => descriptor.ServiceType == typeof(IAviatorJackpotClose)).Select(descriptor => descriptor.ServiceKey));
    }

    /// <summary>
    /// 🔴 Two drivers run and drain (not AddHostedService, which keeps one hosted service an implementation type; not a keyed drain
    /// participant, which the host's drain never asks), each over its own version's store, options, numbers and jackpot.
    /// </summary>
    [Fact]
    public async Task Every_version_drives_and_drains_its_own_rounds()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;
        var driving = services.GetServices<IHostedService>().OfType<AviatorDriver>().ToList();
        var draining = services.GetServices<IDrainParticipant>().OfType<AviatorDriver>().ToList();
        Assert.Equal(AviatorVersions.All.Length, driving.Count);
        Assert.Equal(AviatorVersions.All.Length, draining.Count);

        foreach (var gameId in AviatorVersions.All)
        {
            var driver = services.GetRequiredKeyedService<AviatorDriver>(gameId);
            Assert.Contains(driving, running => ReferenceEquals(running, driver));
            Assert.Contains(draining, drained => ReferenceEquals(drained, driver));

            var store = services.GetRequiredKeyedService<IAviatorRoundStore>(gameId);
            var options = services.GetRequiredKeyedService<AviatorOptions>(gameId);
            Assert.Equal(gameId, store.GameId);
            Assert.Equal(gameId, options.GameId);
            Assert.Same(AviatorVersions.Of(gameId), options.Version);
            Assert.Equal(gameId, services.GetRequiredKeyedService<AviatorMetrics>(gameId).GameId);
            Assert.Same(store, FieldOf(driver, "_store"));
            Assert.Same(options, FieldOf(driver, "_options"));
            Assert.Same(services.GetRequiredKeyedService<AviatorMetrics>(gameId), FieldOf(driver, "_metrics"));
        }

        Assert.Same(services.GetRequiredService<AviatorSunPhungJackpot>(), FieldOf(services.GetRequiredKeyedService<AviatorDriver>(AviatorVersions.SunPhungGameId), "_jackpot"));
        Assert.Same(services.GetRequiredService<AviatorClassicJackpot>(), FieldOf(services.GetRequiredKeyedService<AviatorDriver>(AviatorVersions.ClassicGameId), "_jackpot"));
    }

    /// <summary>
    /// 🔴 Classic's jackpot is game 2506's — its pool, its history — and OFF unless its own switch is on (docs/cong/go88/HOP-DONG-AVIATOR.md
    /// §8: it opens closed); with it off it shares a pop between the wallets alone, no guests shown.
    /// </summary>
    [Fact]
    public async Task Classics_jackpot_is_its_own_games_and_off()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;
        var jackpot = services.GetRequiredService<AviatorClassicJackpot>();

        Assert.False(jackpot.On);
        Assert.Same(jackpot, services.GetRequiredKeyedService<IAviatorJackpotClose>(AviatorVersions.ClassicGameId));
        Assert.Equal(AviatorVersions.ClassicGameId, (short)FieldOf(jackpot, "_gameId")!);
        Assert.Same(services.GetRequiredKeyedService<AviatorHistoryStore>(AviatorVersions.ClassicGameId), FieldOf(jackpot, "_history"));
        Assert.Same(JackpotClose.Nothing, jackpot.ShownToTheClose(1));
        Assert.Null(await jackpot.PotAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>🔴 Whatever of the family Sun Phung's wire holds — its narrator's, its requests', its jackpot's, its top's — is game 506's.</summary>
    [Fact]
    public async Task Sun_phungs_wire_holds_only_its_own_games_parts()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;
        object[] consumers =
        [
            services.GetRequiredService<AviatorSunPhungNarrator>(),
            services.GetServices<IDualGame>().OfType<AviatorSunPhungXGame>().Single(),
            services.GetRequiredService<AviatorSunPhungBetCommand>(),
            services.GetRequiredService<AviatorSunPhungCashOutCommand>(),
            services.GetRequiredService<AviatorSunPhungAutoCashOutCommand>(),
            services.GetRequiredService<AviatorSunPhungHistoryCommand>(),
            services.GetRequiredService<AviatorSunPhungTopCommand>(),
            services.GetRequiredService<AviatorSunPhungBragCommand>(),
            services.GetRequiredService<AviatorSunPhungJackpot>(),
            services.GetRequiredService<AviatorSunPhungVirtualTable>(),
            services.GetRequiredService<AviatorSunPhungVirtualTop>(),
        ];

        var seen = 0;
        foreach (var consumer in consumers)
        {
            foreach (var field in consumer.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (field.GetValue(consumer) is not { } part || FamilyParts.FirstOrDefault(type => type.IsInstanceOfType(part)) is not { } type)
                {
                    continue;
                }

                seen++;
                Assert.True(
                    ReferenceEquals(services.GetRequiredKeyedService(type, AviatorVersions.SunPhungGameId), part),
                    $"{consumer.GetType().Name}.{field.Name} holds a {type.Name} that is not game 506's.");
            }
        }

        // A check that looked at nothing proves nothing: the narrator alone holds the store, the history, the options and the numbers.
        Assert.True(seen >= 10, $"{seen} family parts seen");
    }

    private static object? FieldOf(object owner, string name) =>
        (owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new MissingFieldException(owner.GetType().Name, name)).GetValue(owner);
}
