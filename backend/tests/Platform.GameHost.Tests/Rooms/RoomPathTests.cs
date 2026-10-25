using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The paths a socket of the card-game zone comes on (docs/THIET-KE-P6.md §4.4, §5.9): the four of the table servers,
/// which a host that holds tables serves — a seat is taken there and nowhere else — and the lobby's, where a LogIn still
/// reads the room its player goes back to and its notices, and where no seat is ever taken.
/// </summary>
public sealed class RoomPathTests
{
    private const string VoidedWords = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";

    public static TheoryData<bool> Codecs => [false, true];

    [Theory]
    [InlineData("cardgame-s1", 1, false)]
    [InlineData("cardgame-s1-json", 1, true)]
    [InlineData("cardgame-s2", 2, false)]
    [InlineData("cardgame-s2-json", 2, true)]
    public async Task Each_of_the_four_paths_of_the_table_servers_is_served_by_a_host_that_holds_tables_and_its_door_is_asked_for_the_slot_the_path_names(
        string endpoint, int slot, bool json)
    {
        await using var host = await RoomHost.StartAsync();
        using var client = await host.OpenAsync(endpoint, 1001, json);

        await RoomHost.LogInAsync(client);

        Assert.Equal([slot], host.Door.Slots);
        Assert.Equal(1, host.Realtime.Sum("realtime.sockets", endpoint));

        // The door said "serve": a seat is taken through that path, in the codec of the path.
        var tableId = await RoomHost.JoinAsync(client, TableBench.Pool(LowCardPays.Id));
        Assert.True(host.Bench.Rooms.IsSeatedAt(1001, tableId));
    }

    [Theory]
    [InlineData("cardgame-s1")]
    [InlineData("cardgame-s2-json")]
    public async Task A_host_that_holds_no_tables_serves_no_path_of_a_table_server_as_before_the_tables_came(string endpoint)
    {
        await using var host = await RoomHost.StartAsync(tables: false);

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => host.OpenAsync(endpoint, 1001));

        Assert.Contains("404", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, host.Realtime.Sum("realtime.admissions", "not-served"));
        Assert.Equal(0, host.Identity.Handles);
    }

    [Theory]
    [InlineData("cardgame-s3")]
    [InlineData("cardgame-s0")]
    [InlineData("cardgame-s")]
    [InlineData("cardgame-s1-xml")]
    [InlineData("cardgame-s11")]
    [InlineData("minigame-s1")]
    public async Task A_path_that_names_no_table_server_is_not_served_by_a_host_that_holds_tables_either(string endpoint)
    {
        await using var host = await RoomHost.StartAsync();

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => host.OpenAsync(endpoint, 1001));

        Assert.Contains("404", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, host.Door.Asked);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_the_lobbys_path_a_login_reads_the_room_to_go_back_to_and_the_notices_and_no_seat_is_ever_taken_or_touched_through_it(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (owner, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        var (seated, same) = await host.SitAsync(1002, LowCardPays.Id, json);
        Assert.Equal(tableId, same);
        host.PastQuiet();
        await host.SettleAsync(owner, seated);
        host.Bench.Book.Notify(1002, VoidedWords);
        var joins = host.Bench.Meter.Sum("tables.joins");

        // The player's other tab, at the lobby: sent back to its table, and its notice shown — as on any host.
        using var lobby = await host.ConnectAsync(1002, json, lobby: true);
        var info = await RoomHost.LogInAsync(lobby);
        Assert.Equal(tableId, (long)info["lr"]!["rid"]!);
        Assert.Equal(VoidedWords, (string)Assert.Single(await lobby.FlushAsync())[1]!["mgs"]!);

        // The page follows lr on the path of that table's server (GamePlayManager: it closes the lobby's socket first).
        // Whatever comes on the lobby's path instead: a pool is refused with words, as where no table is served...
        await lobby.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id)));
        Assert.Equal("""[3,false,0,0,"Hệ thống đang bận, vui lòng thử lại."]""", (await lobby.NextAsync()).ToJsonString(Unescaped));

        // ...a room command is dropped and counted — never passed, and never the close of a tab that lost its seat...
        await lobby.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        Assert.Empty(await lobby.FlushAsync());
        Assert.Equal(1, host.Realtime.Sum("realtime.room.commands", RoomCommandOutcome.Unserved));

        // ...a leave has nothing to leave there: the seat stays...
        await lobby.SendAsync(ClientFrames.Leave(tableId));
        Assert.Equal("""[4,true,0,0,0,""]""", (await lobby.NextAsync()).ToJsonString());
        Assert.True(host.Bench.Store.HasOpenSeat(1002));

        // ...and a table's own id is never refused, and never joined: the socket is closed.
        await lobby.SendAsync(ClientFrames.Join(tableId));
        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await lobby.ClosedAsync());

        // No table heard of any of it: the seat is still its own socket's, which says "ready" and is heard.
        Assert.Equal(joins, host.Bench.Meter.Sum("tables.joins"));
        await seated.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(owner, seated);
        Assert.Equal(seated.Uid, (string)Assert.Single(owner.Of(TableWire.Ready))["uid"]!);
        Assert.Empty(seated.OfType(4));

        // The door is a table server's: the lobby's path asked nobody.
        Assert.Equal([1, 1], host.Door.Slots);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
