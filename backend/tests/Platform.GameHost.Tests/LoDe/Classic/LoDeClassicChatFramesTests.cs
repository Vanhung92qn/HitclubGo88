using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Tests.LoDe.Classic;

/// <summary>
/// The frames of Lô Đề's (302) chat on the generation-B minigame socket (docs/cong/go88/HOP-DONG-LO-DE.md §9), pure: the history the page
/// keeps (its last 30, CLC:110-113) by time, oldest first; a ticket's body as the page writes its own line of it (LC:1270-1305).
/// </summary>
public sealed class LoDeClassicChatFramesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions Letters = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void The_history_is_the_newest_thirty_lines_and_tickets_by_time_oldest_first()
    {
        var lines = Enumerable.Range(0, 20)
            .Select(i => new LivestreamChatLine(i + 1, LoDeClassicChat.Game, LivestreamChatKind.Line, "lodeanh302", $"line {i}", null, null, Start.AddSeconds(2 * i)))
            .ToList();
        var tickets = Enumerable.Range(0, 20)
            .Select(i => Ticket("lodebinh302", 1_000L * (i + 1), Start.AddSeconds((2 * i) + 1)))
            .ToList();

        // A tip, and a line without words, are not lines the page shows: never in the history, even the newest.
        lines.Add(new LivestreamChatLine(50, LoDeClassicChat.Game, LivestreamChatKind.Tip, "lodeanh302", null, 5_000, null, Start.AddMinutes(5)));
        lines.Add(new LivestreamChatLine(51, LoDeClassicChat.Game, LivestreamChatKind.Line, "lodeanh302", "", null, null, Start.AddMinutes(6)));
        var box = JsonNode.Parse(LoDeClassicChatFrames.Box(lines, tickets).ToJsonString())!.AsArray();

        Assert.Equal(5, box[0]!.GetValue<long>());
        Assert.Equal(LoDeClassicChat.Subscribe, box[1]!["cmd"]!.GetValue<long>());
        var told = box[1]!["cH"]!.AsArray();
        Assert.Equal(LoDeClassicChat.HistoryLines, told.Count);

        // The newest thirty of forty, oldest first: line 5 (10 s), ticket 5 (11 s, 6,000), …, ticket 19 (39 s, 20,000).
        Assert.Equal(
            [.. Enumerable.Range(5, 15).SelectMany(i => new[] { $"line {i}", $"ticket {i + 1},000" })],
            told.Select(line => line!["iB"]!.GetValue<long>() == 0
                ? line["mgs"]!.GetValue<string>()
                : "ticket " + JsonNode.Parse(line["mgs"]!.GetValue<string>())!["money"]!.GetValue<string>()));
        Assert.All(told, line => Assert.Equal(line!["iB"]!.GetValue<long>() == 0 ? "lodeanh302" : "lodebinh302", line["fu"]!.GetValue<string>()));
    }

    [Fact]
    public void A_tickets_body_is_the_pages_own_money_with_commas_the_station_the_sub_mode_and_the_numbers()
    {
        // 18,000 coins: the page cuts the last three characters and writes "18K" (LC:1283-1289).
        Assert.Equal(
            """{"money":"18,000","dai":"Hồ Chí Minh","type":"Lô 2 Số","number":["79","07"]}""",
            LoDeClassicChatFrames.TicketBody(Ticket("lodeanh302", 18_000, Start)).ToJsonString(Letters));
        Assert.Equal(
            "900,000,000",
            LoDeClassicChatFrames.TicketBody(Ticket("lodeanh302", 900_000_000, Start))["money"]!.GetValue<string>());

        // The told frame: mgs an object (LC:1266), fu after it.
        Assert.Equal(
            """[5,{"cmd":1112,"mgs":{"money":"27,000","dai":"Hồ Chí Minh","type":"Lô 2 Số","number":["79","07"]},"fu":"lodebinh302"}]""",
            LoDeClassicChatFrames.Ticket(Ticket("lodebinh302", 27_000, Start)).ToJsonString(Letters));
    }

    [Fact]
    public void A_line_told_carries_its_writer_its_words_and_the_stamp_the_page_reads()
    {
        var line = new LivestreamChatLine(7, LoDeClassicChat.Game, LivestreamChatKind.Line, "lodeanh302", "lô 79 về chưa", null, null, Start);
        Assert.Equal(
            """[5,{"cmd":1111,"fu":"lodeanh302","mgs":"lô 79 về chưa","c":0,"tst":1798340400000}]""",
            LoDeClassicChatFrames.Told(line, Start.ToUnixTimeMilliseconds()).ToJsonString(Letters));

        // A refusal: the host's own error frame, the command refused in c.
        Assert.Equal(
            $$"""[5,{"cmd":1,"c":1111,"mgs":"{{LoDeClassicChat.NotEnoughMoneyWords}}"}]""",
            LoDeClassicChatFrames.Refused(LoDeClassicChat.Chat, LoDeClassicChat.NotEnoughMoneyWords).ToJsonString(Letters));
    }

    private static LoDeChatTicket Ticket(string player, long cost, DateTimeOffset at) =>
        new(player, "Hồ Chí Minh", "Lô 2 Số", cost, ["79", "07"], at);
}
