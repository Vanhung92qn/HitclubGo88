using System.Net.WebSockets;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// What a LogIn of the card-game zone reads and says on a host that holds tables (docs/THIET-KE-P6.md §5.8, §5.9, §5.11;
/// docs/HOP-DONG-TIEN-LEN.md §2.5, §7): <c>lr</c> in cmd 100 and the notices behind cmd 104, read in ONE pass through the
/// database door; and how a socket on a table server's path is met before any of it is read.
/// </summary>
public sealed class RoomLogInTests
{
    private const string VoidedWords = "Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.";
    private const string ClosedWords = "Bàn đã đóng do sự cố máy chủ. Mời bạn chọn bàn khác.";

    public static TheoryData<bool> Codecs => [false, true];

    // ---- The lobby's path: lr and the notices, in one pass through the database door.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_login_reads_where_its_player_stands_in_place_of_its_balances_and_passes_the_database_door_no_more_often_than_before(bool json)
    {
        await using var plain = await RoomHost.StartAsync(tables: false);
        using var before = await plain.ConnectAsync(1001, json, lobby: true);
        var plainPasses = Passes(plain);
        await RoomHost.LogInAsync(before);

        await using var host = await RoomHost.StartAsync();
        using var client = await host.ConnectAsync(1001, json, lobby: true);
        var passes = Passes(host);
        var info = await RoomHost.LogInAsync(client);

        // Its signature, then ONE read of the standing: two passes, as the signature and the balances were.
        Assert.Equal(2, Passes(plain) - plainPasses);
        Assert.Equal(2, Passes(host) - passes);
        Assert.Equal([1001L], host.Bench.Book.Standings);
        Assert.Equal(0, host.Ledger.Reads);
        Assert.Equal(1, plain.Ledger.Reads);

        // No seat: no lr — and never lg. Byte for byte the cmd 100 of a host without tables.
        Assert.False(info.ContainsKey("lr") || info.ContainsKey("lg"));
        Assert.Equal(before.SeenBytes, client.SeenBytes);
        Assert.Empty(await client.FlushAsync());

        // The lobby's path is not a table server's: nobody is asked at a door.
        Assert.Equal(0, host.Door.Asked);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_verified_number_rides_cmd_100_masked_as_the_profile_shows_it_and_is_read_at_every_login(bool json)
    {
        // docs/THIET-KE-XAC-MINH-SDT.md §8: LobbyViewController.ts:2218 and TableViewController.ts:474 set the profile's number from ph.
        await using var host = await RoomHost.StartAsync(tables: false);
        using var client = await host.ConnectAsync(1001, json, lobby: true);
        Assert.Equal("", (string)(await RoomHost.LogInAsync(client))["ph"]!);

        host.Identity.Phones[1001] = "84912345678"; // linked since: the next login reads it
        var info = await RoomHost.LogInAsync(client);

        Assert.Equal("*****45678", (string)info["ph"]!);
        var golden = ServerFrames.UserInfo(1001, "player1001", RoomHost.Funds, 0, Avatars.UrlFor(1001), phone: "84912345678");
        var expected = json ? WireCodec.EncodeJson(golden) : WireCodec.EncodeMessagePack(golden);
        Assert.Contains(client.SeenBytes, bytes => bytes.AsSpan().SequenceEqual(expected)); // byte for byte, in both codecs
        Assert.DoesNotContain(client.Seen, frame => frame.ToJsonString().Contains("0912345678", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task The_email_rides_cmd_100_masked_as_the_profile_shows_it_and_is_read_at_every_login(bool json)
    {
        // docs/THIET-KE-XAC-MINH-SDT.md §2.9: client patch #64 sets GameConfigManager.email from em (LobbyViewController USER_INFO).
        await using var host = await RoomHost.StartAsync(tables: false);
        using var client = await host.ConnectAsync(1001, json, lobby: true);
        Assert.Equal("", (string)(await RoomHost.LogInAsync(client))["em"]!);

        host.Identity.Emails[1001] = "nguyenvana@gmail.com"; // registered since: the next login reads it
        var info = await RoomHost.LogInAsync(client);

        Assert.Equal("n***a@gmail.com", (string)info["em"]!);
        var golden = ServerFrames.UserInfo(1001, "player1001", RoomHost.Funds, 0, Avatars.UrlFor(1001), email: "nguyenvana@gmail.com");
        var expected = json ? WireCodec.EncodeJson(golden) : WireCodec.EncodeMessagePack(golden);
        Assert.Contains(client.SeenBytes, bytes => bytes.AsSpan().SequenceEqual(expected)); // byte for byte, in both codecs
        Assert.DoesNotContain(client.Seen, frame => frame.ToJsonString().Contains("nguyenvana", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_player_with_a_seat_is_sent_back_to_it_by_every_login_lr_names_the_table_its_slot_and_its_game(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        var (seated, tableId) = await host.SitAsync(1001, LowCardPays.Id, json);
        await host.GoneAsync(seated);
        using var client = await host.ConnectAsync(1001, json);
        var passes = Passes(host);

        var info = await RoomHost.LogInAsync(client);

        Assert.Equal($$"""{"rid":{{tableId}},"sid":1,"gid":98}""", info["lr"]!.ToJsonString());
        var golden = ServerFrames.UserInfo(1001, "player1001", RoomHost.Funds, 0, Avatars.UrlFor(1001), new TableLastRoom(tableId, 1, LowCardPays.Id));
        Assert.Equal(json ? WireCodec.EncodeJson(golden) : WireCodec.EncodeMessagePack(golden), client.SeenBytes[1]);
        Assert.EndsWith($$$""","lr":{"rid":{{{tableId}}},"sid":1,"gid":98}}]""", client.Seen[1].ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(2, Passes(host) - passes);

        // After EVERY login while the seat is there: a page at a table that reads a cmd 100 without it gives the table up.
        Assert.True((await RoomHost.LogInAsync(client)).ContainsKey("lr"));

        // And the join back it leads to is accepted, with the snapshot behind it.
        Assert.Equal(tableId, await RoomHost.JoinAsync(client, (long)info["lr"]!["rid"]!));
        Assert.Empty(host.Logs.Errors);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_seat_row_no_memory_holds_is_ended_in_that_same_pass_and_the_login_is_answered_as_for_a_player_without_a_seat(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        host.Fund(1001);
        var dead = host.Bench.Store.OpenTable(TableWorld.Host, LowCardPays.Id, 100, 2);
        host.Bench.Store.LeaveRow(new SeatKey(dead, 0, 1001));
        var inside = new List<(string What, int DoorInUse)>();
        using var client = await host.ConnectAsync(1001, json);
        var passes = Passes(host);
        host.Bench.Book.Inside = what => inside.Add((what, host.Gate.InUse));

        var info = await RoomHost.LogInAsync(client);

        Assert.False(info.ContainsKey("lr"));
        Assert.False(host.Bench.Store.HasOpenSeat(1001));

        // The read and the row's end under ONE permit of the door: no second pass for a login, whatever it finds.
        Assert.Equal([("standing", 1), ("end seat", 1)], inside);
        Assert.Equal(2, Passes(host) - passes);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task Notices_follow_cmd_100_and_104_on_the_lobbys_path_each_a_toast_and_are_marked_shown_once_they_are_queued(bool json)
    {
        await using var host = await RoomHost.StartAsync();
        host.Fund(1001);
        var first = host.Bench.Book.Notify(1001, VoidedWords);
        var second = host.Bench.Book.Notify(1001, ClosedWords);
        host.Bench.Book.Notify(1002, "Of another player.");
        using var client = await host.ConnectAsync(1001, json, lobby: true);
        var passes = Passes(host);

        await RoomHost.LogInAsync(client);
        var behind = await client.FlushAsync();

        Assert.Equal(
            [$$"""[5,{"cmd":1,"mgs":"{{VoidedWords}}"}]""", $$"""[5,{"cmd":1,"mgs":"{{ClosedWords}}"}]"""],
            behind.Select(frame => frame.ToJsonString(Unescaped)));
        Assert.Equal([first, second], Assert.Single(host.Bench.Book.Marked));

        // The read was one pass with the standing; marking them shown is the one more a login with notices makes.
        Assert.Equal(3, Passes(host) - passes);

        // Shown once: the next login carries none, and marks none.
        await RoomHost.LogInAsync(client);
        Assert.Empty(await client.FlushAsync());
        Assert.Single(host.Bench.Book.Marked);
    }

    [Fact]
    public async Task One_login_shows_sixteen_notices_at_the_most_the_oldest_first_and_the_next_login_the_rest()
    {
        await using var host = await RoomHost.StartAsync();
        host.Fund(1001);
        var ids = Enumerable.Range(1, 18).Select(number => host.Bench.Book.Notify(1001, $"Notice {number}.")).ToList();
        using var client = await host.ConnectAsync(1001, lobby: true);

        await RoomHost.LogInAsync(client);
        var shown = await client.FlushAsync();
        await RoomHost.LogInAsync(client);
        var rest = await client.FlushAsync();

        Assert.Equal(Enumerable.Range(1, 16).Select(number => $"Notice {number}."), shown.Select(frame => (string)frame[1]!["mgs"]!));
        Assert.Equal(["Notice 17.", "Notice 18."], rest.Select(frame => (string)frame[1]!["mgs"]!));
        Assert.Equal([ids[..16], ids[16..]], host.Bench.Book.Marked.Select(marked => marked.ToList()));
    }

    [Fact]
    public async Task A_standing_that_could_not_be_read_makes_the_login_wait_and_ask_again_it_is_never_answered_busy()
    {
        // On a table server's path: there a cmd 100 without lr makes the page give its table up, so the login waits —
        // the lobby's path does not (RoomStandingTests).
        await using var bench = await SlotBench.StartAsync();
        var client = bench.Open(slot: 1, 1001, json: false).Client;
        bench.Tables.Book.FailStandings(2);

        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));

        // After each read that read nothing the login sleeps on the clock — half a second, then a second, each spread
        // between half and one and a half of itself — beside its socket's own deadline. The clock moves only once it
        // sleeps, and by the longest that pause can be.
        foreach (var pause in new[] { TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1) })
        {
            await bench.Clock.AsleepAsync(2);
            bench.Clock.Advance(pause * 1.5);
        }

        // Two reads that read nothing, then the answer: logged in, with what the third read said.
        Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(TableWire.UserInfo, RoomClient.CommandOf(await client.NextAsync()));
        Assert.Equal([1001L, 1001L, 1001L], bench.Tables.Book.Standings);
        Assert.Equal(1, bench.Logs.Count(line => line.StartsWith("A LogIn's database work failed (TimeoutException: The seat registry gave no answer.)", StringComparison.Ordinal)));

        // Never the lobby's way out: its balances were not read without its standing.
        Assert.Equal(0, bench.Ledger.Reads);
        Assert.Equal(0, bench.Logs.Count(line => line.StartsWith("A lobby LogIn could not read", StringComparison.Ordinal)));
    }

    // ---- A table server's path: how a socket is met, before any read.

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_its_own_slots_path_with_the_door_open_a_login_is_served_with_lr_its_join_back_accepted_and_no_notice_shown_there(bool json)
    {
        await using var bench = await SlotBench.StartAsync();
        var seat = await bench.SeatAsync(1001);
        bench.Tables.Book.Notify(1001, VoidedWords);
        var client = bench.Open(slot: 1, 1001, json).Client;

        var info = await RoomHost.LogInAsync(client);

        Assert.Equal(seat.Binding.TableId, (long)info["lr"]!["rid"]!);
        Assert.Equal([1], bench.Door.Slots);

        // At a table the toast would die with the change of scene that follows: it waits for the lobby's next login.
        Assert.Empty(await client.FlushAsync());
        Assert.Empty(bench.Tables.Book.Marked);
        Assert.Equal(seat.Binding.TableId, await RoomHost.JoinAsync(client, seat.Binding.TableId));

        var lobby = bench.Open(slot: null, 1001, json).Client;
        await RoomHost.LogInAsync(lobby);
        Assert.Equal(VoidedWords, (string)Assert.Single(await lobby.FlushAsync())[1]!["mgs"]!);
        Assert.Single(bench.Tables.Book.Marked);
        Assert.Equal([1], bench.Door.Slots);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_the_path_of_a_slot_another_process_holds_the_socket_is_closed_before_anything_is_read_for_it(bool json)
    {
        await using var bench = await SlotBench.StartAsync();
        bench.Door.Answer = SlotPathAnswer.CloseForNow;
        var client = bench.Open(slot: 2, 1001, json).Client;

        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));

        Assert.Equal(((WebSocketCloseStatus)1012, "slot elsewhere"), await client.ClosedAsync());
        Assert.Empty(client.Seen);
        Assert.Equal(0, bench.Identity.Authentications);
        Assert.Empty(bench.Tables.Book.Standings);
        Assert.Equal(0, bench.Ledger.Reads);
        Assert.Equal([2], bench.Door.Slots);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task While_the_slot_is_not_swept_the_login_is_held_its_pings_answered_and_nothing_read_until_the_door_opens(bool json)
    {
        await using var bench = await SlotBench.StartAsync();
        bench.Door.Answer = SlotPathAnswer.HoldLogIn;
        var client = bench.Open(slot: 1, 1001, json).Client;

        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));

        // Two loops sleep on the clock while the login is held: the socket's own deadline, and the held login until its
        // next look at the door. Each step of the clock is taken once the login is asleep again — never before it has
        // begun to wait: a clock moved under a login that has not reached the door yet proves nothing. (No table exists
        // yet: a table sleeps on this clock too, and the count would no longer be this socket's.)
        await bench.Clock.AsleepAsync(2);

        // Eight seconds of recovery: the page keeps its ONE socket because its pings are answered, and no read of the
        // database is made for it — nobody is told "no seat" before their money is back.
        for (var second = 1; second <= 8; second++)
        {
            bench.Clock.Advance(TimeSpan.FromSeconds(1));
            await bench.Clock.AsleepAsync(2);
            await client.SendAsync(ClientFrames.Ping(second));
            Assert.Equal($"[6,{second}]", (await client.NextAsync()).ToJsonString());
        }

        Assert.Equal(0, bench.Identity.Authentications);
        Assert.Empty(bench.Tables.Book.Standings);
        Assert.Equal(0, bench.Ledger.Reads);

        // The seat its player kept through the recovery (taken here, while the held login sleeps: from now on the tables
        // sleep on the clock too). The door opens: the held login is answered at its next look at it, as any login — its
        // player sent back to its seat.
        var seat = await bench.SeatAsync(1001);
        bench.Door.Answer = SlotPathAnswer.Serve;
        bench.Clock.Advance(SocketSession.SlotHoldPoll);
        Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
        Assert.Equal(seat.Binding.TableId, (long)(await client.NextAsync(TableWire.UserInfo))["lr"]!["rid"]!);
        Assert.Equal(1, bench.Identity.Authentications);

        // It looked at the door when it arrived, once at each of the clock's eight steps, and once more to find it open.
        Assert.Equal(10, bench.Door.Asked);
        Assert.All(bench.Door.Slots, slot => Assert.Equal(1, slot));
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_login_held_for_twenty_seconds_closes_its_socket_and_has_still_read_nothing(bool json)
    {
        await using var bench = await SlotBench.StartAsync();
        bench.Door.Answer = SlotPathAnswer.HoldLogIn;
        var client = bench.Open(slot: 1, 1001, json).Client;
        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));

        // Two loops sleep on the clock while the login is held: the socket's own deadline, and the held login until its
        // next look at the door. Each step of the clock is taken once the login is asleep again.
        await bench.Clock.AsleepAsync(2);
        for (var step = 1; step <= 79; step++)
        {
            bench.Clock.Advance(SocketSession.SlotHoldPoll);
            await bench.Clock.AsleepAsync(2);
        }

        // Still held a quarter of a second before the twenty are over: asked at every look, and its ping answered...
        Assert.Equal(80, bench.Door.Asked);
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());

        // ...and closed once they are: the page tries the same path again some ten seconds later.
        bench.Clock.Advance(SocketSession.SlotHoldPoll);
        Assert.Equal(((WebSocketCloseStatus)1012, "slot not ready"), await client.ClosedAsync());
        Assert.Single(client.Seen);
        Assert.Equal(0, bench.Identity.Authentications);
        Assert.Empty(bench.Tables.Book.Standings);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task On_the_path_of_a_slot_nobody_holds_any_more_a_login_is_answered_without_lr_and_no_seat_is_ever_taken_through_it(bool json)
    {
        // A page that still keeps the path of a table server that is gone: it must find its way back to the table list.
        await using var bench = await SlotBench.StartAsync();
        bench.Door.Answer = SlotPathAnswer.HoldLogIn;
        var client = bench.Open(slot: 2, 1001, json).Client;
        await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, RoomIdentity.Signature(1001)));
        await bench.Clock.AsleepAsync(2);
        bench.Clock.Advance(TimeSpan.FromSeconds(1));
        await bench.Clock.AsleepAsync(2);
        await client.SendAsync(ClientFrames.Ping(1));
        Assert.Equal("[6,1]", (await client.NextAsync()).ToJsonString());

        // What the player has on THIS host: a seat, and a notice (taken here, while the held login sleeps — the tables
        // sleep on the clock from now on, and this test counts no loop asleep after it).
        var seat = await bench.SeatAsync(1001);
        var read = bench.Tables.Book.Standings.Count;
        bench.Tables.Book.Notify(1001, VoidedWords);

        // The slot is swept, and nobody holds it: this host answers for it — without tables — at the login's next look.
        bench.Door.Answer = SlotPathAnswer.ServeWithoutTables;
        bench.Clock.Advance(SocketSession.SlotHoldPoll);

        Assert.Equal("[1,true]", (await client.NextAsync()).ToJsonString());
        Assert.False((await client.NextAsync(TableWire.UserInfo)).ContainsKey("lr"));
        await client.NextAsync(104);
        Assert.Equal(read, bench.Tables.Book.Standings.Count);
        Assert.Equal(1, bench.Ledger.Reads);

        // No notice on a table server's path; a leave has nothing to leave; a pool is refused with words.
        await client.SendAsync(ClientFrames.Leave(seat.Binding.TableId));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.NextAsync()).ToJsonString());
        await client.SendAsync(ClientFrames.Join(TableBench.Pool(LowCardPays.Id)));
        Assert.Equal("""[3,false,0,0,"Hệ thống đang bận, vui lòng thử lại."]""", (await client.NextAsync()).ToJsonString(Unescaped));
        await client.SendAsync(ClientFrames.Room(seat.Binding.TableId, TableWire.Ready));
        Assert.Empty(await client.FlushAsync());
        Assert.Empty(bench.Tables.Book.Marked);

        // And a table's own id is never refused, and never joined through this path: the socket is closed.
        await client.SendAsync(ClientFrames.Join(seat.Binding.TableId));
        Assert.Equal(((WebSocketCloseStatus)1012, "join unserved"), await client.ClosedAsync());
        Assert.Equal(1, bench.Tables.Meter.Sum("tables.joins"));
        Assert.True(bench.Tables.Store.HasOpenSeat(1001));
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Passes through the host's database door so far: each waits for a permit, and is measured once.</summary>
    private static int Passes(RoomHost host) => host.Realtime.Values("realtime.db.gate.wait").Count;
}
