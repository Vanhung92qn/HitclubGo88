using System.Collections;
using System.Reflection;
using Games.XocDia;
using Games.XocDia.Live;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.Core.Time;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.GameHost.Games.XocDia.Live;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// Each Xóc Đĩa version's own parts — its round store, its chat store, its bet writer — are registered under its gid and never
/// without one (XocDiaHosting; the lead, 2026-10-16): a part of a version that forgot its key cannot be handed another
/// version's store in silence, the host does not start. And on the running host, every part of every version reaches only its
/// own game's: whatever store, chat or writer the driver, the narrator, the Dual game, the virtual top and the writers hold —
/// however deep — is its version's. Xóc Đĩa Live (306) is a live game on the core's money and chat (CLAUDE.md, the owner
/// 2026-11-12): its parts hold none of the family's, and what they reach instead is the core's desk and chat room.
/// </summary>
public sealed class XocDiaHostingTests
{
    private static readonly Type[] OwnParts = [typeof(IXocDiaRoundStore), typeof(IXocDiaChat), typeof(XocDiaBetWriter)];

    [Fact]
    public void No_part_of_a_version_is_registered_without_its_games_key()
    {
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(TimeProvider.System)
            .AddSingleton(BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId))
            .AddXocDiaTuLinh()
            .AddXocDiaClassic(XocDiaClassicHosting.Version)
            .AddXocDiaSevenGates();

        // The classic version's game and the seven-gate one, each under its gid, and the house game the socket reads.
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(XocDiaClassicGame) && Equals(descriptor.ServiceKey, XocDiaClassicHosting.Version.GameId));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(XocDiaSevenGatesGame) && Equals(descriptor.ServiceKey, (short)XocDiaVariants.SevenGatesGameId));
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IHouseRoomGame));
        foreach (var part in OwnParts)
        {
            Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == part && !descriptor.IsKeyedService);
            Assert.Equal(
                NoXocDia.Versions.Select(version => (object)version.GameId),
                services.Where(descriptor => descriptor.ServiceType == part).Select(descriptor => descriptor.ServiceKey));
        }
    }

    [Fact]
    public async Task Every_part_of_a_version_reaches_its_own_games_store_chat_and_writer_only()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;

        foreach (var (gameId, _) in NoXocDia.Versions)
        {
            Assert.Equal(gameId, services.GetRequiredKeyedService<IXocDiaRoundStore>(gameId).GameId);
            Assert.Equal(gameId, services.GetRequiredKeyedService<IXocDiaChat>(gameId).GameId);
            Assert.Equal(gameId, services.GetRequiredKeyedService<XocDiaBetWriter>(gameId).GameId);
        }

        object[] consumers =
        [
            .. services.GetServices<IHostedService>().Where(OfXocDia),
            .. services.GetServices<IDualGame>().Where(OfXocDia),
            // The test host takes the production house games out (a test's scripted ones take their gids): the classic game is
            // made as the host makes it, under its gid, from the host's own services.
            services.GetRequiredKeyedService<XocDiaClassicGame>(XocDiaClassicHosting.Version.GameId),
            services.GetRequiredKeyedService<XocDiaSevenGatesGame>((short)XocDiaVariants.SevenGatesGameId),
            services.GetRequiredService<XocDiaTuLinhVirtualTop>(),
        ];

        // Sunwin's classic version (9) runs the six tables' driver, in 2009's folder: a driver's version is the key it is registered under, not its folder.
        var drivers = NoXocDia.Versions
            .Where(version => version.GameId != XocDiaTuLinhOptions.GameId)
            .ToDictionary(version => (object)services.GetRequiredKeyedService<XocDiaSevenGatesDriver>(version.GameId), version => version.GameId, ReferenceEqualityComparer.Instance);
        Assert.Contains(consumers, consumer => consumer is XocDiaTuLinhDriver);
        Assert.Contains(consumers, consumer => consumer is XocDiaTuLinhNarrator);
        Assert.Contains(consumers, consumer => consumer is XocDiaTuLinhDualGame);
        Assert.Equal(2, consumers.Count(consumer => consumer is XocDiaSevenGatesDriver));
        Assert.Contains(consumers, consumer => consumer is XocDiaClassicNarrator);
        Assert.Contains(consumers, consumer => consumer is XocDiaClassicGame);
        Assert.Contains(consumers, consumer => consumer is XocDiaSevenGatesNarrator);
        Assert.Contains(consumers, consumer => consumer is XocDiaSevenGatesGame);
        Assert.Contains(consumers, consumer => consumer is XocDiaLiveNarrator);
        Assert.Contains(consumers, consumer => consumer is XocDiaLiveCrowdRoster);
        Assert.Contains(consumers, consumer => consumer is XocDiaLiveGame);
        Assert.Contains(consumers, consumer => consumer is XocDiaC5CrowdRoster<XocDiaC5Live>);
        Assert.Contains(consumers, consumer => consumer is XocDiaC5BotChatter<XocDiaC5Live>);
        Assert.Equal(NoXocDia.Versions.Count, consumers.Count(consumer => consumer is XocDiaBetWriter));

        foreach (var consumer in consumers)
        {
            var expected = GameOf(consumer, drivers);
            var reached = Reached(consumer).ToList();
            var parts = reached.Where(IsPart).ToList();
            if (expected == XocDiaLiveRules.LiveGameId || IsC5(consumer))
            {
                // The live versions — Xóc Đĩa Live (306) and the C5 page (321, 329) — play on the core's money and chat, never a room's parts.
                Assert.True(reached.Count > 0, $"{consumer.GetType().Name} (game {expected}, live): the walk reached nothing in it.");
                Assert.All(parts, part => Assert.Fail(
                    $"{consumer.GetType().Name} (game {expected}, on the core's money and chat) holds {part.GetType().Name} of game {GameIdOf(part)}."));
                continue;
            }

            Assert.True(consumer is XocDiaBetWriter || parts.Count > 0, $"{consumer.GetType().Name} holds no store, chat or writer: the walk did not reach them.");
            Assert.All(parts, part => Assert.True(
                GameIdOf(part) == expected,
                $"{consumer.GetType().Name} (game {expected}) holds {part.GetType().Name} of game {GameIdOf(part)}."));
        }

        // What Xóc Đĩa Live reaches in place of the family's parts: the core's desk (its bets, tips and table) and its chat room.
        var live = consumers.Where(consumer => GameOf(consumer, drivers) == XocDiaLiveRules.LiveGameId).SelectMany(Reached).ToList();
        Assert.Contains(live, value => value is ILiveBetDesk);
        Assert.Contains(live, value => value is ILivestreamChat);
    }

    private static bool OfXocDia(object service) => service.GetType().Namespace?.StartsWith("Platform.GameHost.Games.XocDia", StringComparison.Ordinal) == true;

    private static bool IsPart(object value) => OwnParts.Any(part => part.IsInstanceOfType(value));

    /// <summary>A part of the C5 page (321, 329): generic over its version, which names the version's gid.</summary>
    private static bool IsC5(object consumer) => consumer.GetType().Namespace == typeof(XocDiaC5Hosting).Namespace;

    private static XocDiaC5Table C5VersionOf(object consumer) =>
        (XocDiaC5Table)consumer.GetType().GetGenericArguments()[0].GetProperty(nameof(IXocDiaC5Version.Table))!.GetValue(null)!;

    /// <summary>
    /// The version a part of the host is of: by the folder its type lives in, the family's writer by its own game, a six tables' driver by
    /// the key it is registered under (<paramref name="drivers"/>).
    /// </summary>
    private static short GameOf(object consumer, Dictionary<object, short> drivers) => consumer switch
    {
        XocDiaBetWriter writer => writer.GameId,
        XocDiaSevenGatesDriver driver => drivers[driver],
        _ when consumer.GetType().Namespace == typeof(XocDiaSevenGatesNarrator).Namespace => XocDiaVariants.SevenGatesGameId,
        _ when consumer.GetType().Namespace == typeof(XocDiaTuLinhDriver).Namespace => XocDiaTuLinhOptions.GameId,
        _ when consumer.GetType().Namespace == typeof(XocDiaClassicNarrator).Namespace => XocDiaClassicHosting.Version.GameId,
        _ when consumer.GetType().Namespace == typeof(XocDiaLiveNarrator).Namespace => XocDiaLiveRules.LiveGameId,
        _ when IsC5(consumer) => C5VersionOf(consumer).GameId,
        _ => throw new InvalidOperationException($"{consumer.GetType().FullName} is of no Xóc Đĩa version this test knows."),
    };

    private static short GameIdOf(object part) => part switch
    {
        IXocDiaRoundStore store => store.GameId,
        IXocDiaChat chat => chat.GameId,
        XocDiaBetWriter writer => writer.GameId,
        _ => throw new InvalidOperationException($"{part.GetType().Name} is no part of a version."),
    };

    /// <summary>
    /// Everything the walk reaches from <paramref name="root"/>, however deep: its fields, and the fields of what it holds of the
    /// games' own types (Platform.GameHost.Games.*) and of their lists — the Dual game's commands and their handlers. A store,
    /// chat or writer is reached but not looked into.
    /// </summary>
    private static IEnumerable<object> Reached(object root)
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

                yield return child;
                if (!IsPart(child))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static IEnumerable<object> ChildrenOf(object value)
    {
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

    /// <summary>A part, one of the games' own types, or a list (of anything: its items are looked at one by one).</summary>
    private static bool Walked(object value) =>
        OwnParts.Any(part => part.IsInstanceOfType(value))
        || value.GetType().Namespace?.StartsWith("Platform.GameHost.Games", StringComparison.Ordinal) == true
        || value is IList;
}
