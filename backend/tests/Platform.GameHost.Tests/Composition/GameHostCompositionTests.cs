using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Tests.Composition;

namespace Platform.GameHost.Tests.Composition;

/// <summary>
/// The game host as its Program.cs composes it — under Sunwin's wire and under generation B's (hitclub), with card tables (a table-server
/// slot) and without — held line for line to the golden files recorded from the host before its blocks (step B1 of
/// docs/KE-HOACH-TAI-CAU-TRUC.md): its services, its hosted services, its endpoints, its zone requests, its house paths and the registries
/// it resolves. A block left out, or two blocks whose order matters swapped, is a line missing or moved.
/// </summary>
/// <remarks>
/// <para>No database: the connection string only has to exist (the pools are made lazily), and no hosted service runs
/// (<see cref="ComposedHost{TEntryPoint}"/>). Only <c>Platform:Portal</c> and <c>Tables:Slot</c> are set beyond what the host needs to
/// build: every other key of deploy/compose.yml sets an option's value, never what is registered.</para>
/// <para>A change on purpose: record with <c>HOST_COMPOSITION_RECORD=&lt;directory&gt;</c>, copy the files here, in a commit of its own that says
/// why each line changed.</para>
/// </remarks>
public sealed class GameHostCompositionTests
{
    public static TheoryData<string> Configurations => new() { "sunwin-slot1", "sunwin", "hitclub-slot1", "hitclub" };

    [Theory]
    [MemberData(nameof(Configurations))]
    public async Task The_game_host_is_composed_as_its_golden_file_says(string configuration)
    {
        await using var host = new ComposedHost<Program>(Settings(configuration));
        var services = host.Services;
        var lines = HostComposition.Sections(host.Registered, services);
        lines.AddRange(ZoneRequests(services));
        lines.AddRange(HousePaths(services));
        lines.AddRange(Registries(services));

        // The order the blocks map their endpoints in cannot change what a request reaches: no two endpoints alike.
        Assert.Empty(HostComposition.EndpointsAlike(services));

        // The lines were read off the host, not off nothing: what every configuration has.
        Assert.Contains(lines, line => line.StartsWith("* /ws/{endpoint} ", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith('#') && line.Contains("RoundDriver", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("zone ", StringComparison.Ordinal) && line.Contains("/310 ", StringComparison.Ordinal));
        var drains = lines.Where(line => line.StartsWith(nameof(IDrainParticipant) + " #", StringComparison.Ordinal)).ToList();
        var liveMoney = drains.FindIndex(line => line.Contains(": " + HostComposition.Name(typeof(LiveRoundDrivers)), StringComparison.Ordinal));
        var c5Live = drains.FindIndex(line => line.Contains("." + nameof(C5LiveSockets), StringComparison.Ordinal));
        Assert.True(liveMoney >= 0 && c5Live > liveMoney, $"The live money's drain is before the C5 live pages' sockets' ({liveMoney}, {c5Live}).");
        if (configuration.StartsWith("sunwin", StringComparison.Ordinal))
        {
            Assert.Contains(lines, line => line.Contains(" /socket.io/", StringComparison.Ordinal));
        }

        HostComposition.AssertGolden($"gamehost.{configuration}.txt", lines);
    }

    private static Dictionary<string, string> Settings(string configuration)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=unused;Username=unused",
            ["Identity:SignupGrant"] = "10000000",
        };
        if (configuration.StartsWith("hitclub", StringComparison.Ordinal))
        {
            settings["Platform:Portal"] = "hitclub";
        }

        if (configuration.EndsWith("-slot1", StringComparison.Ordinal))
        {
            settings["Tables:Slot"] = "1";
        }

        return settings;
    }

    /// <summary>The zone requests the host serves, in the order of its table: the order <see cref="ZoneCommands.Find"/> matches them in.</summary>
    private static IEnumerable<string> ZoneRequests(IServiceProvider services)
    {
        yield return "## zone requests: the host's table, in its order";
        var zones = services.GetRequiredService<ZoneCommands>();
        for (var at = 0; at < zones.Count; at++)
        {
            yield return Zone(zones[at]);
        }
    }

    /// <summary>The paths of house rooms only, and each one's own table.</summary>
    private static IEnumerable<string> HousePaths(IServiceProvider services)
    {
        yield return "## house paths: the house rooms' paths, each with its table";
        var paths = services.GetRequiredService<HouseSocketPaths>();
        foreach (var path in services.GetRequiredService<HouseRooms>().Paths)
        {
            var served = paths.Of(path.Endpoint);
            yield return string.Create(
                CultureInfo.InvariantCulture,
                $"path /ws/{path.Endpoint} games {string.Join(",", path.Games.Order())} server {path.ServerId} {(served is null ? "not served" : "served")}");
            if (served is not null)
            {
                for (var at = 0; at < served.Commands.Count; at++)
                {
                    yield return "  " + Zone(served.Commands[at]);
                }
            }
        }
    }

    /// <summary>What the host resolves its games and its drain from, in the order it gets them.</summary>
    private static IEnumerable<string> Registries(IServiceProvider services)
    {
        yield return "## registries: what the host resolves, in order";
        foreach (var line in Registry<ITableGame>(services, game => $"game {game.GameId}"))
        {
            yield return line;
        }

        foreach (var line in Registry<ICardBotGame>(services, game => $"game {game.GameId}"))
        {
            yield return line;
        }

        foreach (var line in Registry<ICc30Game>(services, game => $"game {game.GameId} service {game.ServiceId}"))
        {
            yield return line;
        }

        foreach (var line in Registry<IDualGame>(services, game => $"game {game.GameId} plugins {string.Join(",", game.Plugins)} commands {game.Commands.Count}"))
        {
            yield return line;
        }

        foreach (var line in Registry<IHouseRoomGame>(services, game => $"game {game.GameId}"))
        {
            yield return line;
        }

        foreach (var line in Registry<ILiveRoutes>(services, _ => null, named: true))
        {
            yield return line;
        }

        foreach (var line in Registry<IDrainParticipant>(services, _ => null, named: true))
        {
            yield return line;
        }
    }

    /// <param name="named">Its game, when the implementation says it (a driver of one game among several of one type).</param>
    private static IEnumerable<string> Registry<T>(IServiceProvider services, Func<T, string?> identity, bool named = false)
        where T : class =>
        services.GetServices<T>().Select((item, at) => string.Create(
            CultureInfo.InvariantCulture,
            $"{typeof(T).Name} #{at}: {HostComposition.Name(item.GetType())}{(named ? HostComposition.GameOf(item) : string.Empty)}{(identity(item) is { } said ? " " + said : string.Empty)}"));

    private static string Zone(ZoneCommand command)
    {
        var budget = command.Budget is { } spent
            ? string.Create(CultureInfo.InvariantCulture, $"{spent.Name}:{spent.Burst}/{spent.Interval.ToString("c", CultureInfo.InvariantCulture)}{(spent.PerPlayer ? "/player" : string.Empty)}")
            : "-";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"zone {command.Zone}/{command.Plugin}/{command.Command} queue {command.Queue} budget {budget} login {command.RequiresLogin} handler {HostComposition.Name(command.Handler.GetType())} stake {(command.Stake is null ? "-" : "yes")} chat {(command.Chat is null ? "-" : "yes")}");
    }
}
