using System.Collections;
using System.Reflection;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.XiDach;
using Platform.GameHost.Games.XiDach.AutoDrawTo21;
using Platform.GameHost.Games.XiDach.HoangGia;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Each Xì Dách version's own parts — its store, its guests' switches, its guests, their chat, its virtual top, its driver and its narrator —
/// are registered under its gid and never without one (XiDachHosting, step X1c of docs/cong/THIET-KE-XI-DACH-DOI-B.md; Bầu Cua's rule,
/// BauCuaHostingTests): a part of a version that forgot its key cannot be handed another version's in silence, the host does not start.
/// And on the running host, every part of every version holds only its own game's: whatever the driver, the narrator, the cc30 game, its
/// services and its history hold — however deep — is the one registered under their version's key.
/// </summary>
public sealed class XiDachHostingTests
{
    /// <summary>The parts every version has of the family's, each registered under the version's gid.</summary>
    private static readonly Type[] FamilyParts =
    [
        typeof(XiDachRoundStore), typeof(XiDachBotOptions), typeof(XiDachGuests), typeof(XiDachBotChatter), typeof(XiDachVirtualTop),
        typeof(XiDachDriver), typeof(IXiDachNarrator),
    ];

    /// <summary>Each version's narrator, its own type, registered under its gid too.</summary>
    private static readonly Dictionary<short, Type> Narrators = new()
    {
        [XiDachVariants.HoangGiaGameId] = typeof(XiDachHoangGiaNarrator),
        [XiDachVariants.AutoDrawTo21GameId] = typeof(XiDachAutoDrawTo21Narrator),
    };

    private static readonly Type[] OwnParts = [.. FamilyParts, .. Narrators.Values];

    private static Type[] PartsOf(XiDachVariant variant) => [.. FamilyParts, Narrators[variant.GameId]];

    [Fact]
    public void No_part_of_a_version_is_registered_without_its_games_key()
    {
        var empty = new ConfigurationBuilder().Build();
        foreach (var (variant, services) in new[]
        {
            (XiDachVariants.HoangGia, new ServiceCollection().AddXiDachHoangGia()),
            (XiDachVariants.AutoDrawTo21, new ServiceCollection().AddXiDachAutoDrawTo21(empty)),
        })
        {
            foreach (var part in PartsOf(variant))
            {
                Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == part && !descriptor.IsKeyedService);
                // A version's composition registers its own gid's parts alone.
                Assert.Equal(
                    [(object)variant.GameId],
                    services.Where(descriptor => descriptor.ServiceType == part).Select(descriptor => descriptor.ServiceKey));
            }
        }
    }

    [Fact]
    public async Task Every_part_of_a_version_holds_its_own_games_parts_only()
    {
        await using var host = await RoomHost.StartAsync();
        var services = host.Services;

        // The versions Sunwin's host serves: Hoàng Gia. AutoDrawTo21 (2422) is no version of Sunwin's client: none of its parts is there.
        var consumers = EachPartHoldsItsOwn(services, [XiDachVariants.HoangGia]);
        Assert.Contains(consumers, consumer => consumer is XiDachHoangGiaNarrator);
        Assert.Contains(consumers, consumer => consumer is XiDachHoangGiaGame);
        Assert.Contains(consumers, consumer => consumer is XiDachHoangGiaHistory);
        Assert.Null(services.GetKeyedService<XiDachRoundStore>(XiDachVariants.AutoDrawTo21GameId));
        Assert.DoesNotContain(services.GetServices<ICc30Game>(), game => game.GameId == XiDachVariants.AutoDrawTo21GameId);
    }

    /// <summary>
    /// On a running host serving <paramref name="hosted"/>: whatever each version's driver, narrator, cc30 game, services and history hold —
    /// however deep — is the one registered under that version's key. The consumers looked at.
    /// </summary>
    internal static IReadOnlyList<object> EachPartHoldsItsOwn(IServiceProvider services, XiDachVariant[] hosted)
    {
        object[] consumers =
        [
            .. services.GetServices<IHostedService>().Where(OfXiDach),
            .. services.GetServices<ICc30Game>().Where(OfXiDach),
            .. services.GetServices<ICc30History>().Where(OfXiDach),
            .. new object?[] { services.GetService<XiDachHoangGiaServices>(), services.GetService<XiDachAutoDrawTo21Services>() }.OfType<object>(),
            .. hosted.SelectMany(variant => PartsOf(variant).Select(part => services.GetRequiredKeyedService(part, variant.GameId))),
        ];
        Assert.Equal(hosted.Length, services.GetServices<IHostedService>().Count(service => service is XiDachDriver));

        var looked = 0;
        foreach (var consumer in consumers)
        {
            var gameId = GameOf(services, consumer);
            Assert.Contains(hosted, variant => variant.GameId == gameId);
            foreach (var (part, type) in HeldBy(consumer))
            {
                looked++;
                Assert.True(
                    ReferenceEquals(services.GetRequiredKeyedService(type, gameId), part),
                    $"{consumer.GetType().Name} (game {gameId}) holds a {type.Name} that is not game {gameId}'s.");
            }
        }

        // It saw the parts: the narrator's store and chatter, the driver's store, guests and narrator, the services' store and narrator…
        Assert.True(looked >= 10 * hosted.Length, $"Only {looked} parts were looked at.");
        return consumers;
    }

    private static bool OfXiDach(object service) =>
        service.GetType().Namespace?.StartsWith("Platform.GameHost.Games.XiDach", StringComparison.Ordinal) == true;

    /// <summary>
    /// The version a part of the host is of: a version's own types by the folder they live in, the family's parts by the key they are
    /// registered under.
    /// </summary>
    private static short GameOf(IServiceProvider services, object consumer)
    {
        foreach (var (gameId, narrator) in Narrators)
        {
            if (consumer.GetType().Namespace == narrator.Namespace)
            {
                return gameId;
            }
        }

        return XiDachVariants.All.Single(variant => OwnParts.Any(part =>
            part.IsInstanceOfType(consumer) && ReferenceEquals(services.GetKeyedService(part, variant.GameId), consumer))).GameId;
    }

    /// <summary>
    /// Every part <paramref name="root"/> holds, however deep, with the type it is registered as: its fields, and the fields of what it holds
    /// of the games' own types (Platform.GameHost.Games.*), of their lists and of their lambdas' captures. A part is not looked into: it is a
    /// consumer of its own.
    /// </summary>
    private static IEnumerable<(object Part, Type Type)> HeldBy(object root)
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
    /// A part, one of the games' own types, a lambda, or a list of references (its items are looked at one by one) — never a list that is a
    /// value, an immutable array: a default one cannot be enumerated.
    /// </summary>
    private static bool Walked(object value) =>
        OwnParts.Any(part => part.IsInstanceOfType(value))
        || value is Delegate
        || value.GetType().Namespace?.StartsWith("Platform.GameHost.Games", StringComparison.Ordinal) == true
        || (value is IList && !value.GetType().IsValueType);
}
