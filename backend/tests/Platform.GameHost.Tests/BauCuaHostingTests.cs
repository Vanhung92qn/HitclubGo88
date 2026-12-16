using System.Collections;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.BauCua;

namespace Platform.GameHost.Tests;

/// <summary>
/// Each Bầu Cua version's own parts — its rules and its virtual table's switches, its numbers, its stores, the round as the
/// host reads it, its bet writer, its driver, its crowd and virtual table — are registered under its gid and never without one
/// (BauCuaHosting; the lead's rule for Xóc Đĩa, 2026-10-16): a part of a version that forgot its key cannot be handed another
/// version's in silence, the host does not start. And on the running host, every part of every version holds only its own
/// game's: whatever the parts, the narrators, Lộc Thú's Dual game and ranking and the house games (the classic's, 2012's) hold — however deep —
/// is the one registered under their version's key.
/// </summary>
public sealed class BauCuaHostingTests
{
    private static readonly Type[] OwnParts =
    [
        typeof(BauCuaOptions), typeof(BauCuaBotOptions), typeof(BauCuaMetrics), typeof(IBauCuaRoundStore), typeof(BauCuaHistoryStore),
        typeof(BauCuaRoundView), typeof(BauCuaBetWriter), typeof(BauCuaDriver), typeof(BauCuaCrowd), typeof(BauCuaVirtualTable),
        typeof(BauCuaBotChatter),
    ];

    [Fact]
    public void No_part_of_a_version_is_registered_without_its_games_key()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddBauCuaLocThu(configuration).AddBauCuaClassic(configuration).AddBauCuaFourReels(configuration);

        foreach (var part in OwnParts)
        {
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == part && !descriptor.IsKeyedService);
            Assert.Equal(
                NoBauCua.Versions.Select(gameId => (object)gameId),
                services.Where(descriptor => descriptor.ServiceType == part).Select(descriptor => descriptor.ServiceKey));
        }
    }

    [Fact]
    public async Task Every_part_of_a_version_holds_its_own_games_parts_only()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;

        foreach (var gameId in NoBauCua.Versions)
        {
            Assert.Equal(gameId, services.GetRequiredKeyedService<BauCuaOptions>(gameId).GameId);
            Assert.Equal(gameId, services.GetRequiredKeyedService<BauCuaMetrics>(gameId).GameId);
            Assert.Equal(gameId, services.GetRequiredKeyedService<IBauCuaRoundStore>(gameId).GameId);
        }

        object[] consumers =
        [
            .. services.GetServices<IHostedService>().Where(OfBauCua),
            .. services.GetServices<IDualGame>().Where(OfBauCua),
            .. services.GetServices<IHouseRoomGame>().Where(OfBauCua),
            services.GetRequiredService<BauCuaLocThuTop>(),
            .. NoBauCua.Versions.SelectMany(gameId => OwnParts.Select(part => services.GetRequiredKeyedService(part, gameId))),
        ];
        Assert.Contains(consumers, consumer => consumer is BauCuaLocThuNarrator);
        Assert.Contains(consumers, consumer => consumer is BauCuaLocThuDualGame);
        Assert.Contains(consumers, consumer => consumer is BauCuaClassicNarrator);
        Assert.Contains(consumers, consumer => consumer is BauCuaClassicGame);
        Assert.Contains(consumers, consumer => consumer is BauCuaFourReelsNarrator);
        Assert.Contains(consumers, consumer => consumer is BauCuaFourReelsGame);
        Assert.Equal(NoBauCua.Versions.Count, services.GetServices<IHostedService>().Count(service => service is BauCuaDriver));

        foreach (var consumer in consumers)
        {
            var gameId = GameOf(services, consumer);
            foreach (var (part, type) in PartsOf(consumer))
            {
                Assert.True(
                    ReferenceEquals(services.GetRequiredKeyedService(type, gameId), part),
                    $"{consumer.GetType().Name} (game {gameId}) holds a {type.Name} that is not game {gameId}'s.");
            }
        }
    }

    /// <remarks>
    /// The family's room versions (16, 12, 2012) only: Bầu Cua Live (323, <c>Platform.GameHost.Games.BauCua.Live</c>) is a live game on the
    /// core's money and C5 socket, registered by LiveGameCatalog, with no part keyed by a room version.
    /// </remarks>
    private static bool OfBauCua(object service) =>
        service.GetType().Namespace is { } name
        && name.StartsWith("Platform.GameHost.Games.BauCua", StringComparison.Ordinal)
        && !name.StartsWith("Platform.GameHost.Games.BauCua.Live", StringComparison.Ordinal);

    /// <summary>
    /// The version a part of the host is of: a version's own types by the folder they live in, the family's parts by the key
    /// they are registered under.
    /// </summary>
    private static short GameOf(IServiceProvider services, object consumer)
    {
        if (consumer.GetType().Namespace == typeof(BauCuaLocThuNarrator).Namespace)
        {
            return BauCuaLocThuOptions.GameId;
        }

        if (consumer.GetType().Namespace == typeof(BauCuaClassicNarrator).Namespace)
        {
            return BauCuaClassicOptions.GameId;
        }

        if (consumer.GetType().Namespace == typeof(BauCuaFourReelsNarrator).Namespace)
        {
            return BauCuaFourReelsOptions.GameId;
        }

        return NoBauCua.Versions.Single(gameId => OwnParts.Any(part =>
            part.IsInstanceOfType(consumer) && ReferenceEquals(services.GetKeyedService(part, gameId), consumer)));
    }

    /// <summary>
    /// Every part <paramref name="root"/> holds, however deep, with the type it is registered as: its fields, and the fields of
    /// what it holds of the games' own types (Platform.GameHost.Games.*), of their lists and of their lambdas' captures — the Dual
    /// game's commands and their handlers, the bet writer's store. A part is not looked into: it is a consumer of its own.
    /// </summary>
    private static IEnumerable<(object Part, Type Type)> PartsOf(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
        var pending = new Stack<object>();
        pending.Push(root);
        while (pending.TryPop(out var value))
        {
            foreach (var child in ChildrenOf(value))
            {
                if (!seen.Add(child))
                {
                    continue;
                }

                if (OwnParts.FirstOrDefault(part => part.IsInstanceOfType(child)) is { } type)
                {
                    yield return (child, type);
                }
                else
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static IEnumerable<object> ChildrenOf(object value)
    {
        if (value is Delegate lambda)
        {
            if (lambda.Target is { } captured && Walked(captured))
            {
                yield return captured;
            }

            yield break;
        }

        if (value is IEnumerable items and not string)
        {
            foreach (var item in items)
            {
                if (item is not null && Walked(item))
                {
                    yield return item;
                }
            }

            yield break;
        }

        for (var type = value.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.GetValue(value) is { } child && Walked(child))
                {
                    yield return child;
                }
            }
        }
    }

    /// <summary>
    /// A part, one of the games' own types, a lambda, or a list of references (its items are looked at one by one) — never a
    /// list that is a value, an immutable array: a default one cannot be enumerated.
    /// </summary>
    private static bool Walked(object value) =>
        OwnParts.Any(part => part.IsInstanceOfType(value))
        || value is Delegate
        || value.GetType().Namespace?.StartsWith("Platform.GameHost.Games", StringComparison.Ordinal) == true
        || (value is IList && !value.GetType().IsValueType);
}
