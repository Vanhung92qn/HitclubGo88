using System.Text.Json.Nodes;
using Games.Lieng;
using Platform.GameHost.Games.Lieng;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// Both versions of Liêng on one host — Sunwin's 5 and Hitclub's and Go88's 2005, both open — as every host registers them: a Sunwin
/// client, which knows gid 5 alone, is never told 2005 in any frame of its lobby or its table, in either codec; only a client that asks
/// for 2005 hears of it.
/// </summary>
public sealed class LiengVersionsWireTests
{
    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_sunwin_client_is_never_told_the_hitclub_version_even_with_both_open(bool json)
    {
        await using var host = await RoomHost.StartAsync(
            tiles: true,
            games: [new LiengGame(LiengVariants.OneBettingRoundGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin), new LiengGame(LiengVariants.ThreeBettingRoundsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin)]);
        host.Bench.Store.StackGames.Add(LiengVariants.OneBettingRoundGameId);
        host.Bench.Store.StackGames.Add(LiengVariants.ThreeBettingRoundsGameId);
        host.Serving.Games = [new GameSwitch(LiengVariants.OneBettingRoundGameId, Open: true), new GameSwitch(LiengVariants.ThreeBettingRoundsGameId, Open: true)];

        // Everything the Sunwin client does: its table list, a stake's tile, quick play, a new table — then its table.
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        await lobby.SendAsync(Lobby(300, LiengVariants.OneBettingRoundGameId));
        await lobby.NextAsync(300);
        await lobby.SendAsync(Lobby(313, LiengVariants.OneBettingRoundGameId, stake: 100, seats: 5));
        var pool = (long)(await lobby.NextAsync(313))["ri"]!["rid"]!;
        await lobby.SendAsync(Lobby(307, LiengVariants.OneBettingRoundGameId, seats: 5));
        await lobby.NextAsync(307);
        await lobby.SendAsync(Lobby(308, LiengVariants.OneBettingRoundGameId, stake: 100, seats: 5));
        await lobby.NextAsync(308);
        using var table = await host.LogInAsync(1001, json);
        Assert.True(await RoomHost.JoinAsync(table, pool) > 0);
        await table.FlushAsync();
        await lobby.FlushAsync();

        var frames = lobby.Seen.Concat(table.Seen).ToList();
        Assert.True(frames.Count >= 8, $"Only {frames.Count} frames were read.");
        Assert.Contains(frames, frame => Names(frame, LiengVariants.OneBettingRoundGameId));
        Assert.DoesNotContain(frames, frame => Names(frame, LiengVariants.ThreeBettingRoundsGameId));

        // The scan sees 2005 where it is told: to a client that asks for it.
        using var genB = await host.LogInAsync(1002, json, lobby: true);
        await genB.SendAsync(Lobby(313, LiengVariants.ThreeBettingRoundsGameId, stake: 100, seats: 5));
        Assert.True(Names(await genB.NextAsync(313), LiengVariants.ThreeBettingRoundsGameId));
    }

    // A frame of the lobby as the client writes it (GamePlayManager.ts:161-203): gid and aid 1, and the stake and size it names.
    private static JsonArray Lobby(int command, int gameId, long? stake = null, int? seats = null)
    {
        var body = new JsonObject { ["cmd"] = command, ["gid"] = gameId, ["aid"] = 1 };
        if (stake is { } b)
        {
            body["b"] = b;
        }

        if (seats is { } mu)
        {
            body["Mu"] = mu;
        }

        if (command == 308)
        {
            body["pwd"] = "";
            body["iJ"] = false;
        }

        return [6, TableWire.Zone, "channelPlugin", body];
    }

    // Whether the frame carries the game id anywhere, as a number or as text, at any depth.
    private static bool Names(JsonNode? node, int gameId) => node switch
    {
        JsonArray array => array.Any(item => Names(item, gameId)),
        JsonObject body => body.Any(pair => Names(pair.Value, gameId)),
        JsonValue value when value.TryGetValue(out long number) => number == gameId,
        JsonValue value when value.TryGetValue(out string? text) => text == gameId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => false,
    };
}
