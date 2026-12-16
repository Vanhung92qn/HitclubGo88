using System.Text.Json.Nodes;
using Games.MauBinh;
using Platform.GameHost.Games.MauBinh;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// Both versions of Mậu Binh on one host — Sunwin's 4 and Hitclub's and Go88's 2004, both open — as every host registers them: a
/// Sunwin client, which knows gid 4 alone, is never told 2004 in any frame of its lobby or its table, in either codec. And what the
/// Go88 client sends that Sunwin's never does — its "new arranging" 608, the counts its 603 carries — leaves a round of either
/// version as it was (docs/cong/SO-LUAT-NHOM-A.md §13.1).
/// </summary>
public sealed class MauBinhVersionsWireTests
{
    public static TheoryData<bool> Codecs => [false, true];

    public static TheoryData<int, bool> VersionsAndCodecs => new()
    {
        { MauBinhVariants.FlatScoopsGameId, false },
        { MauBinhVariants.FlatScoopsGameId, true },
        { MauBinhVariants.ScaledScoopsGameId, false },
        { MauBinhVariants.ScaledScoopsGameId, true },
    };

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_sunwin_client_is_never_told_the_go88_version_even_with_both_open(bool json)
    {
        await using var host = await BothOpenAsync();

        // Everything the Sunwin client does: its table list, a stake's tile, quick play, a new table — then its table.
        using var lobby = await host.LogInAsync(1001, json, lobby: true);
        await lobby.SendAsync(Lobby(300, MauBinhVariants.FlatScoopsGameId));
        await lobby.NextAsync(300);
        await lobby.SendAsync(Lobby(313, MauBinhVariants.FlatScoopsGameId, stake: 100, seats: 4));
        var pool = (long)(await lobby.NextAsync(313))["ri"]!["rid"]!;
        await lobby.SendAsync(Lobby(307, MauBinhVariants.FlatScoopsGameId, seats: 4));
        await lobby.NextAsync(307);
        await lobby.SendAsync(Lobby(308, MauBinhVariants.FlatScoopsGameId, stake: 100, seats: 4));
        await lobby.NextAsync(308);
        using var table = await host.LogInAsync(1001, json);
        Assert.True(await RoomHost.JoinAsync(table, pool) > 0);
        await table.FlushAsync();
        await lobby.FlushAsync();

        var frames = lobby.Seen.Concat(table.Seen).ToList();
        Assert.True(frames.Count >= 8, $"Only {frames.Count} frames were read.");
        Assert.Contains(frames, frame => Names(frame, MauBinhVariants.FlatScoopsGameId));
        Assert.DoesNotContain(frames, frame => Names(frame, MauBinhVariants.ScaledScoopsGameId));

        // The scan sees 2004 where it is told: to a client that asks for it.
        using var genB = await host.LogInAsync(1002, json, lobby: true);
        await genB.SendAsync(Lobby(313, MauBinhVariants.ScaledScoopsGameId, stake: 100, seats: 4));
        Assert.True(Names(await genB.NextAsync(313), MauBinhVariants.ScaledScoopsGameId));
    }

    /// <summary>
    /// The Go88 page in "new arranging" mode (PopupSetting.ts:262; MauBinhController.ts:671-694) sends 608 with the cards it has
    /// put in the slots (<c>aCs</c>, -1 for an empty one) and the cards still in hand (<c>aiCs</c>). No version lists 608: the
    /// socket drops it before any table — no answer, no close, nothing told — on Sunwin's tables as on Go88's. Its 603 then
    /// carries the counts of the page's sorting buttons (<c>nIM</c>, <c>nRM</c>, <c>nSM</c>; MauBinhRequest.ts:35-48, sent from
    /// MauBinhController.ts:658), read past: the round goes on to its result.
    /// </summary>
    [Theory]
    [MemberData(nameof(VersionsAndCodecs))]
    public async Task The_new_arranging_608_is_dropped_at_the_socket_and_the_round_goes_on_to_its_result(int gameId, bool json)
    {
        await using var host = await BothOpenAsync();
        var (owner, tableId) = await host.SitAsync(1001, gameId, json, seats: 4);
        var (guest, same) = await host.SitAsync(1002, gameId, json, seats: 4);
        Assert.Equal(tableId, same);
        host.PastQuiet();
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, guest);
        Assert.Single(owner.Of(MauBinhWire.Countdown));
        host.Clock.Advance(MauBinhClock.Countdown + TimeSpan.FromMilliseconds(2));
        var ownerCards = CodesOf((await DealtAsync(owner))["cs"]);
        var guestCards = CodesOf((await DealtAsync(guest))["cs"]);
        await host.SettleAsync(owner, guest);
        Assert.Equal(13, ownerCards.Length);

        var moves = host.Bench.Meter.Sum("tables.moves");
        var seen = (owner.Seen.Count, guest.Seen.Count);
        await owner.SendAsync(ClientFrames.Room(tableId, 608, new JsonObject
        {
            ["aCs"] = Numbers([.. ownerCards[..5], .. Enumerable.Repeat(-1, 8)]),
            ["aiCs"] = Numbers([.. Enumerable.Repeat(-1, 5), .. ownerCards[5..]]),
        }));
        await host.SettleAsync(owner, guest);

        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unlisted));
        Assert.Equal(moves, host.Bench.Meter.Sum("tables.moves"));
        Assert.Equal(seen, (owner.Seen.Count, guest.Seen.Count));

        // The same socket, still open, is done — with the counts the Go88 page adds — and the guest after it: the result.
        await owner.SendAsync(ClientFrames.Room(tableId, MauBinhWire.Arranged, new JsonObject
        {
            ["cs"] = Numbers(ownerCards),
            ["nIM"] = 0,
            ["nRM"] = 2,
            ["nSM"] = 1,
        }));
        await host.SettleAsync(owner, guest);
        Assert.Equal("""{"cmd":603,"uid":"1001","iar":true}""", Assert.Single(guest.Of(MauBinhWire.Arranged)).ToJsonString());
        await guest.SendAsync(ClientFrames.Room(tableId, MauBinhWire.Arranged, new JsonObject { ["cs"] = Numbers(guestCards) }));
        await host.SettleAsync(owner, guest);

        var result = Assert.Single(owner.Of(MauBinhWire.Finish)).ToJsonString();
        Assert.Equal(result, Assert.Single(guest.Of(MauBinhWire.Finish)).ToJsonString());
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unlisted));
        Assert.Empty(owner.Of(TableWire.Error));
    }

    private static async Task<RoomHost> BothOpenAsync()
    {
        var host = await RoomHost.StartAsync(
            tiles: true,
            games: [new MauBinhGame(MauBinhVariants.FlatScoopsGameId, TableWireKind.Sunwin), new MauBinhGame(MauBinhVariants.ScaledScoopsGameId, TableWireKind.Sunwin)]);
        host.Serving.Games = [new GameSwitch(MauBinhVariants.FlatScoopsGameId, Open: true), new GameSwitch(MauBinhVariants.ScaledScoopsGameId, Open: true)];
        return host;
    }

    // The countdown ran out on the host's clock: the deal reaches the socket in real time, behind what the table told before it.
    private static async Task<JsonObject> DealtAsync(RoomClient client)
    {
        for (var read = 0; read < 32; read++)
        {
            var frame = await client.NextAsync();
            if (RoomClient.CommandOf(frame) == MauBinhWire.Deal)
            {
                return (JsonObject)frame[1]!;
            }
        }

        throw new Xunit.Sdk.XunitException($"No deal among 32 frames: {client.Trail}");
    }

    private static JsonArray Numbers(IEnumerable<int> codes) => [.. codes.Select(code => (JsonNode)code)];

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
