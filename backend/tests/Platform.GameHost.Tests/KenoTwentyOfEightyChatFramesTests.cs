using System.Text;
using System.Text.Json.Nodes;
using Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Tests;

/// <summary>
/// The frames of Keno 2415's chat (docs/cong/go88/HOP-DONG-KENO.md §6), pure: the history the page keeps (its last 14, CKC:84-86) by time,
/// oldest first; a ticket's body as the page writes its own (KC:455-459); each gate named as <c>getTypeName</c> names it (KC:823-886).
/// </summary>
public sealed class KenoTwentyOfEightyChatFramesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);

    /// <summary><c>getTypeName</c> as KC:823-886 spells it, its second argument left out (KC:458).</summary>
    private static readonly Dictionary<string, string> ClientNames = new(StringComparer.Ordinal)
    {
        ["big"] = "Tài", ["small"] = "Xỉu", ["even"] = "Chẵn", ["odd"] = "Lẻ", ["dragon"] = "Rồng", ["dt_tie"] = "Hoà", ["tiger"] = "Hổ",
        ["up"] = "Trên", ["tie"] = "Giữa", ["down"] = "Dưới", ["big_odd"] = "Tài Lẻ", ["big_even"] = "Tài Chẵn", ["small_odd"] = "Xỉu Lẻ",
        ["small_even"] = "Xỉu Chẵn", ["gold"] = "Kim", ["wood"] = "Mộc", ["water"] = "Thuỷ", ["fire"] = "Hoả", ["earth"] = "Thổ",
    };

    [Fact]
    public void The_history_is_the_newest_fourteen_lines_and_tickets_by_time_oldest_first()
    {
        var lines = Enumerable.Range(0, 10)
            .Select(i => new LivestreamChatLine(i + 1, KenoTwentyOfEightyChat.Game, LivestreamChatKind.Line, "kenoanh80", $"line {i}", null, null, Start.AddSeconds(2 * i)))
            .ToList();
        var tickets = Enumerable.Range(0, 10)
            .Select(i => new KenoTwentyOfEightyTicket(100 + i, "kenobinh80", TwentyOfEightyBetType.Big, 1_000L * (i + 1), Start.AddSeconds((2 * i) + 1)))
            .ToList();

        // A tip, and a line without words, are not lines the page shows: never in the history, even the newest.
        lines.Add(new LivestreamChatLine(50, KenoTwentyOfEightyChat.Game, LivestreamChatKind.Tip, "kenoanh80", null, 5_000, null, Start.AddMinutes(1)));
        // As the page reads it: the frame's text, parsed.
        var box = JsonNode.Parse(KenoTwentyOfEightyChatFrames.Box(lines, tickets).ToJsonString())!.AsArray();

        Assert.Equal(5, box[0]!.GetValue<long>());
        Assert.Equal(KenoTwentyOfEightyChat.Subscribe, box[1]!["cmd"]!.GetValue<long>());
        var told = box[1]!["bH"]!.AsArray();
        Assert.Equal(KenoTwentyOfEightyChat.HistoryLines, told.Count);

        // The newest fourteen of twenty, oldest first: line 3 (6 s), ticket 3 (7 s, 4,000), …, ticket 9 (19 s, 10,000).
        Assert.Equal(
            [.. Enumerable.Range(3, 7).SelectMany(i => new[] { $"line {i}", $"ticket {i + 1},000" })],
            told.Select(line => line!["iB"]!.GetValue<long>() == 0
                ? line["mgs"]!.GetValue<string>()
                : "ticket " + JsonNode.Parse(line["mgs"]!.GetValue<string>())!["money"]!.GetValue<string>()));
        Assert.All(told, line => Assert.Equal(line!["iB"]!.GetValue<long>() == 0 ? "kenoanh80" : "kenobinh80", line["fu"]!.GetValue<string>()));
    }

    [Fact]
    public void A_tickets_body_is_the_pages_own_money_with_commas_the_tables_name_in_brackets_and_the_gates_client_name()
    {
        Assert.Equal(
            """{"money":"1,000","dai":"(Quick Keno 1)","type":"Kim"}""",
            KenoTwentyOfEightyChatFrames.TicketBody(new KenoTwentyOfEightyTicket(1, "kenoanh80", TwentyOfEightyBetType.Gold, 1_000, Start)).ToJsonString());
        Assert.Equal(
            "50,000,000",
            KenoTwentyOfEightyChatFrames.TicketBody(new KenoTwentyOfEightyTicket(1, "kenoanh80", TwentyOfEightyBetType.Big, 50_000_000, Start))["money"]!.GetValue<string>());

        // The told frame: mgs an object (KC:703), fu after it.
        var frame = KenoTwentyOfEightyChatFrames.Ticket(new KenoTwentyOfEightyTicket(7, "kenobinh80", TwentyOfEightyBetType.Fire, 123_000, Start));
        Assert.Equal(
            """[5,{"cmd":1212,"mgs":{"money":"123,000","dai":"(Quick Keno 1)","type":"Hoả"},"fu":"kenobinh80"}]""",
            frame.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void Every_gate_is_named_as_the_clients_getTypeName_names_it()
    {
        Assert.Equal(19, TwentyOfEightyBetTypes.All.Count);
        foreach (var gate in TwentyOfEightyBetTypes.All)
        {
            var name = KenoTwentyOfEightyChatFrames.GateName(gate);
            Assert.Equal(ClientNames[TwentyOfEightyBetTypes.WireName(gate)], name);
            Assert.True(name.IsNormalized(NormalizationForm.FormC), name);
        }
    }
}
