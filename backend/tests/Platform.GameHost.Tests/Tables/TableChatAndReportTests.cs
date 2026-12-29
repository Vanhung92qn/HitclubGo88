using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Chat (102) and "Báo quây" (106) at a table (docs/THIET-KE-P6.md §5.13; docs/HOP-DONG-TIEN-LEN.md §11). Neither is a
/// game's: the frame serves them at every table, in every phase, and a round never waits for either — a chat line is
/// told and forgotten, a report is answered at once and its row handed to the registry writer.
/// </summary>
public sealed class TableChatAndReportTests
{
    private static JsonObject Line(string text) => new() { ["mgs"] = text };

    private static (string Uid, string Text)[] ChatOf(TestSeat seat) =>
        [.. seat.Watch.Of(TableWire.Chat).Select(body => ((string)body["uid"]!, (string)body["mgs"]!))];

    /// <summary>A round of the turn game at a table of four: the owner and the guest play, the third seat only watches.</summary>
    private static async Task<(TableWorld World, TestSeat Owner, TestSeat Guest, TestSeat Viewer)> InARoundAsync()
    {
        var world = await TableWorld.CreateAsync(new TakeTurns(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var viewer = await world.SitAsync(1003);
        await world.PastQuietAsync();
        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        Assert.True(world.Table.Glance.InPlay);
        return (world, owner, guest, viewer);
    }

    // ---- Chat.

    [Fact]
    public async Task A_chat_line_is_told_to_everybody_at_the_table_its_writer_and_a_seat_that_only_watches_included()
    {
        var (world, owner, guest, viewer) = await InARoundAsync();
        await using var _ = world;

        await world.SayAsync(guest, TableWire.Chat, Line("xin chào cả bàn"));

        // The client shows nothing of its own until the line comes back (TLFS:560-564): the writer reads it too.
        (string, string)[] told = [(guest.Uid, "xin chào cả bàn")];
        Assert.Equal(told, ChatOf(guest));
        Assert.Equal(told, ChatOf(owner));
        Assert.Equal(told, ChatOf(viewer));

        // A seat that only watches the round may write as well; and an emoticon is a line like any other.
        await world.SayAsync(viewer, TableWire.Chat, Line("emo_7"));
        Assert.Equal((viewer.Uid, "emo_7"), ChatOf(owner)[^1]);
        Assert.Equal((viewer.Uid, "emo_7"), ChatOf(viewer)[^1]);

        // The round did not notice: nobody's turn moved, nothing was refused.
        Assert.Empty(guest.Errors);
        Assert.Empty(viewer.Errors);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
    }

    /// <summary>
    /// Part B3, gate C3: a seat whose chat the admin closed in the table's game — dealt in the round, or one that only watches it — is told
    /// so (a toast), and its line (an emoticon too) reaches nobody, its own box included; a ban of another game closes nothing here.
    /// </summary>
    [Fact]
    public async Task A_seat_whose_chat_is_closed_dealt_or_only_watching_is_told_so_and_the_table_hears_nothing()
    {
        var (world, owner, guest, viewer) = await InARoundAsync();
        await using var _ = world;
        world.Muted.Add((guest.Session.PlayerId, world.Game.GameId));
        world.Muted.Add((viewer.Session.PlayerId, world.Game.GameId));
        world.Muted.Add((owner.Session.PlayerId, world.Game.GameId + 1));

        await world.SayAsync(guest, TableWire.Chat, Line("xin chào cả bàn"));
        await world.SayAsync(viewer, TableWire.Chat, Line("emo_7"));

        Assert.Empty(ChatOf(owner));
        Assert.Empty(ChatOf(guest));
        Assert.Empty(ChatOf(viewer));
        Assert.Equal([Platform.Core.Identity.IdentityMessages.ChatBanned], guest.Errors);
        Assert.Equal([Platform.Core.Identity.IdentityMessages.ChatBanned], viewer.Errors);

        // Banned in another game only: the owner's line is told to the whole table; the round did not notice.
        await world.SayAsync(owner, TableWire.Chat, Line("chơi tiếp"));
        Assert.Equal([(owner.Uid, "chơi tiếp")], ChatOf(viewer));
        Assert.Empty(owner.Errors);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(world.Store.Rounds.Single()));
    }

    [Fact]
    public async Task A_chat_line_is_told_at_a_waiting_table_and_in_a_result_phase_too()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        await world.SayAsync(owner, TableWire.Chat, Line("chờ chút"));
        Assert.Equal([(owner.Uid, "chờ chút")], ChatOf(guest));

        await world.ReadyAsync(guest);
        await world.ReadyAsync(owner);
        await world.AdvanceAsync(LowCardPays.TableClock);
        Assert.Single(owner.Watch.Of(LowCardPays.Result));
        await world.SayAsync(guest, TableWire.Chat, Line("ván hay"));
        Assert.Equal((guest.Uid, "ván hay"), ChatOf(owner)[^1]);
    }

    /// <summary>
    /// A generation-B page takes its whole history of a table's talk from every 202 (<c>cH</c>, T606/GameController.ts:354-361): the last
    /// lines said at the table, oldest first, each with its writer's name — for whoever sits down, watches a round or comes back on another
    /// socket. A table where nothing was said has none, and Sunwin's client, which reads no such cell, is sent none.
    /// </summary>
    [Fact]
    public async Task A_page_drawn_anew_is_shown_the_tables_last_lines_on_the_generation_b_wire()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4, wire: TableWireKind.GenerationB);
        var owner = await world.SitAsync(1001);
        Assert.False(LastPage(owner).ContainsKey("cH"));
        var first = world.Time.GetUtcNow();
        for (var line = 1; line <= TablePolicy.Default.ChatKept + 5; line++)
        {
            await world.SayAsync(owner, TableWire.Chat, Line($"câu {line}"));
            world.Time.Advance(TimeSpan.FromSeconds(1));
        }

        // Refused, or not one line of text: said to nobody, and kept for nobody.
        await world.SayAsync(owner, TableWire.Chat, Line("hai\ndòng"));

        var guest = await world.SitAsync(1002);
        var kept = LastPage(guest)["cH"]!.AsArray();
        Assert.Equal(TablePolicy.Default.ChatKept, kept.Count);
        Assert.Equal(Enumerable.Range(6, TablePolicy.Default.ChatKept).Select(line => $"câu {line}"), kept.Select(line => (string)line!["mgs"]!));
        Assert.All(kept, line => Assert.Equal((owner.Uid, owner.Session.DisplayName), ((string)line!["uid"]!, (string)line["fu"]!)));
        Assert.Equal(first.AddSeconds(5).ToUnixTimeMilliseconds(), (long)kept[0]!["tst"]!);

        // The seat that comes back reads them too; the lines of a seat that has gone stay under the name they were said by.
        Assert.True((await world.LeaveAsync(owner)).Answer!.Left);
        var back = await world.RejoinAsync(guest);
        Assert.Equal(kept.Select(line => line!.ToJsonString()), LastPage(back)["cH"]!.AsArray().Select(line => line!.ToJsonString()));

        await using var sunwin = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var other = await sunwin.SitAsync(1001);
        await sunwin.SayAsync(other, TableWire.Chat, Line("chào"));
        Assert.False(LastPage(await sunwin.SitAsync(1002)).ContainsKey("cH"));

        static JsonObject LastPage(TestSeat seat) => seat.Watch.Of(TableWire.Snapshot)[^1];
    }

    public static TheoryData<string, string?> Lines => new()
    {
        // As written.
        { "Chặt heo nhé!", "Chặt heo nhé!" },
        { "  thừa khoảng trắng  ", "  thừa khoảng trắng  " },

        // A tab a paste left in the box is a space; nothing else of the line changes.
        { "một\thai", "một hai" },

        // Longer than the client's box takes: cut at 150 characters — never through the middle of one.
        { new string('a', 151), new string('a', 150) },
        { new string('a', 149) + "😀" + "b", new string('a', 149) + "😀" },

        // Nothing to show, or not ONE line of text: dropped without a word.
        { "", null },
        { "   ", null },
        { "hai\ndòng", null },
        { "dòng\r", null },
        { "a\u0000b", null },
        { "a\u2028b", null },
        { "\u202Eđảo chiều", null },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public async Task A_chat_line_is_told_as_one_line_the_clients_box_can_show_or_not_at_all(string written, string? told)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await world.SayAsync(guest, TableWire.Chat, Line(written));

        Assert.Equal(told is null ? [] : new[] { (guest.Uid, told) }, ChatOf(owner));
        Assert.Equal(told is null ? [] : new[] { (guest.Uid, told) }, ChatOf(guest));
        Assert.Empty(guest.Errors);
        Assert.Equal(told is null ? 1 : 0, world.Meter.Sum("tables.chat", "dropped"));
        Assert.Equal(told is null ? 0 : 1, world.Meter.Sum("tables.chat", "told"));
    }

    [Theory]
    [InlineData("""{"mgs":17}""")]
    [InlineData("""{"mgs":["a"]}""")]
    [InlineData("""{"text":"không có mgs"}""")]
    public async Task A_chat_frame_whose_line_is_not_text_is_dropped(string body)
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);

        await world.SayAsync(guest, TableWire.Chat, (JsonObject)JsonNode.Parse(body)!);

        Assert.Empty(ChatOf(owner));
        Assert.Empty(guest.Errors);
        Assert.False(world.Table.Glance.Closed);
    }

    [Fact]
    public async Task A_chat_line_from_a_socket_that_is_no_longer_the_seats_is_told_to_nobody()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 2);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var back = await world.RejoinAsync(guest);

        // The tab that was replaced still writes: its binding is not the seat's any more.
        await world.SayAsync(guest, TableWire.Chat, Line("từ tab cũ"));

        Assert.Empty(ChatOf(owner));
        Assert.Empty(ChatOf(back));
    }

    // ---- "Báo quây".

    [Fact]
    public async Task A_report_is_answered_at_once_to_its_sender_alone_and_its_row_is_handed_to_the_registry_writer()
    {
        var (world, owner, guest, viewer) = await InARoundAsync();
        await using var _ = world;
        var round = world.Store.Rounds.Single();
        var calls = world.Store.Calls.Count;

        await world.SayAsync(guest, TableWire.Report);

        // The neutral words (the client shows them in a popup: TLFS:793-798) — and nobody else learns of it.
        Assert.Equal([TableWords.Reported], guest.Watch.Of(TableWire.Report).Select(body => (string)body["mgs"]!));
        Assert.Empty(owner.Watch.Of(TableWire.Report));
        Assert.Empty(viewer.Watch.Of(TableWire.Report));

        // The row: the table, the round that is running, who reported, and who sat where. The table itself wrote
        // nothing and waited for nothing: the round goes on.
        var report = Assert.Single(world.Writes.Reports);
        Assert.Equal((world.Table.TableId, (long?)round, 1002L), (report.TableId, report.RoundId, report.ReporterId));
        Assert.Equal(
            [new SeatKey(world.Table.TableId, 0, 1001), new SeatKey(world.Table.TableId, 1, 1002), new SeatKey(world.Table.TableId, 2, 1003)],
            report.Seated);
        Assert.Equal(calls, world.Store.Calls.Count);
        Assert.Equal(CardRoundStatus.Playing, world.Store.StatusOf(round));
    }

    [Fact]
    public async Task A_player_is_answered_every_time_and_recorded_once_a_minute()
    {
        var (world, owner, guest, _) = await InARoundAsync();
        await using var __ = world;

        await world.SayAsync(guest, TableWire.Report);
        world.Time.Advance(TablePolicy.Default.ReportEvery - TimeSpan.FromMilliseconds(1));
        await world.SayAsync(guest, TableWire.Report);

        // The second one, inside the minute: the same words, no second row.
        Assert.Equal(2, guest.Watch.Of(TableWire.Report).Count);
        Assert.Single(world.Writes.Reports);
        Assert.Equal((1, 1), (world.Meter.Sum("tables.reports", "recorded"), world.Meter.Sum("tables.reports", "answered only")));

        // Somebody else's minute is their own.
        await world.SayAsync(owner, TableWire.Report);
        Assert.Equal([1002L, 1001L], world.Writes.Reports.Select(report => report.ReporterId));

        // The minute over, the first player is recorded again.
        world.Time.Advance(TimeSpan.FromMilliseconds(1));
        await world.SayAsync(guest, TableWire.Report);
        Assert.Equal([1002L, 1001L, 1002L], world.Writes.Reports.Select(report => report.ReporterId));
    }

    [Fact]
    public async Task A_report_at_a_table_that_waits_names_no_round()
    {
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        await world.SitAsync(1002);

        await world.SayAsync(owner, TableWire.Report);

        Assert.Null(Assert.Single(world.Writes.Reports).RoundId);
        Assert.Single(owner.Watch.Of(TableWire.Report));
    }

    // ---- How the socket's loops must treat them.

    [Fact]
    public void Chat_and_report_are_the_frames_own_commands_they_may_be_dropped_and_each_has_a_budget_of_its_own()
    {
        var commands = TableCommands.For(new LowCardPays()).Commands;

        // Ready and a game's moves are never dropped for a busy queue; a chat line and a report may be.
        Assert.Equal(QueueClass.Ordered, commands[TableWire.Ready].Queue);
        Assert.Equal(QueueClass.Ordered, commands[LowCardPays.Show].Queue);
        Assert.Equal((QueueClass.Droppable, TableCommands.ChatBudget), (commands[TableWire.Chat].Queue, commands[TableWire.Chat].Budget));
        Assert.Equal((QueueClass.Droppable, TableCommands.ReportBudget), (commands[TableWire.Report].Queue, commands[TableWire.Report].Budget));

        // Three lines at once, then one every two seconds, a PLAYER (docs/THIET-KE-P6.md §5.13).
        Assert.Equal((3, TimeSpan.FromSeconds(2), true), (TableCommands.ChatBudget.Burst, TableCommands.ChatBudget.Interval, TableCommands.ChatBudget.PerPlayer));
        Assert.True(TableCommands.ReportBudget.PerPlayer);
        Assert.NotEqual(TableCommands.ChatBudget.Name, TableCommands.ReportBudget.Name);
    }
}
