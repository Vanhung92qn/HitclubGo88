using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.BanCa;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Slots;
using Platform.Tests.Composition;

namespace Platform.GameHost.Tests;

/// <summary>
/// The admin's "Cấm game" reaches every game (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, §4.6): each game of game.game_switch takes
/// its new money behind a gate the games share, or through a door of its own that asks for the ban itself — and is named here. A game added
/// later that does neither is red here, before anybody is banned from it: Keno 2415, Number Game 609, Lô Đề Siêu Tốc 2303 and Kho Báu Aztec
/// 635 were such games until 2026-12-29, and nothing said so.
/// </summary>
public sealed class GameBanDoorTests(PostgresFixture fixture)
{
    /// <summary>The games no shared gate asks for, each with the test that walks a banned person through its door.</summary>
    private static readonly Dictionary<short, string> OwnDoors = new()
    {
        [302] = nameof(SocketGatewayTests.A_person_banned_from_a_game_with_a_door_of_its_own_stakes_nothing_there),
        [400] = nameof(BanCaGatewayTests.A_person_banned_from_the_game_enters_no_room_and_one_at_sea_is_kicked_as_in_maintenance),
        [609] = nameof(SocketGatewayTests.A_person_banned_from_a_game_with_a_door_of_its_own_stakes_nothing_there),
        [635] = nameof(SocketGatewayTests.A_person_banned_from_the_aztec_slot_ends_the_session_that_is_open_and_opens_no_other),
        [2303] = nameof(SocketGatewayTests.A_person_banned_from_a_game_with_a_door_of_its_own_stakes_nothing_there),
        // The one lobby and sea of both versions of Bắn Cá.
        [2400] = nameof(BanCaGatewayTests.A_person_banned_from_the_game_enters_no_room_and_one_at_sea_is_kicked_as_in_maintenance),
        [2415] = nameof(SocketGatewayTests.A_person_banned_from_a_game_with_a_door_of_its_own_stakes_nothing_there),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_game_takes_its_stakes_behind_a_shared_gate_or_is_named_here_with_a_door_of_its_own()
    {
        var games = await GamesAsync();
        await using var host = new ComposedHost<Program>(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:Platform"] = "Host=unused.invalid;Database=unused;Username=unused",
            ["Identity:SignupGrant"] = "10000000",
            ["Platform:Portal"] = "hitclub",
            ["Tables:Slot"] = "1",
        });

        var behindAGate = SharedGates(host.Services);

        Assert.Equal(OwnDoors.Keys.Order(), games.Where(game => !behindAGate.Contains(game)).Order());
    }

    /// <summary>The games whose new money a gate of the host asks the ban for, read off the host as Program.cs composes it.</summary>
    private static HashSet<int> SharedGates(IServiceProvider services)
    {
        // G2: the card tables; G4: the cc30 door, for every game behind it; G3: a house room's bets; G5: the live games' one bet desk.
        HashSet<int> games =
        [
            .. services.GetServices<ITableGame>().Select(game => (int)game.GameId),
            .. services.GetServices<ICc30Game>().Select(game => (int)game.GameId),
            .. services.GetServices<IHouseRoomGame>().Where(game => game.Commands.Any(command => command.Stakes)).Select(game => (int)game.GameId),
        ];
        var live = services.GetRequiredService<ILiveRulesCatalog>();
        games.UnionWith(Enumerable.Range(1, short.MaxValue).Where(game => live.RulesOf((short)game) is not null));

        // G1: the zone table. A stake that knows its game without reading the body; a tile's (307, 308) reads whatever gid it is given, and
        // says nothing here.
        var zone = services.GetRequiredService<ZoneCommands>();
        var stakes = Enumerable.Range(0, zone.Count).Select(at => zone[at]).Where(command => command.Stake is not null).ToArray();
        games.UnionWith(stakes.Select(command => command.Stake!.GameOf(new JsonObject())).OfType<int>());

        // The slots share one spin, its game the one the body names: each version this wire serves.
        var spin = stakes.Single(command => (command.Plugin, command.Command) == (SlotWire.Plugin, SlotWire.Spin)).Stake!;
        foreach (var wire in services.GetRequiredService<SlotWireTable>().All)
        {
            Assert.Equal(wire.Machine.GameId, spin.GameOf(new JsonObject { ["gid"] = (long)wire.ClientGameId }));
            games.Add(wire.Machine.GameId);
        }

        return games;
    }

    private async Task<List<short>> GamesAsync()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var command = db.App.CreateCommand("SELECT game_id FROM game.game_switch");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var games = new List<short>();
        while (await reader.ReadAsync(Ct))
        {
            games.Add(reader.GetInt16(0));
        }

        return games;
    }
}
