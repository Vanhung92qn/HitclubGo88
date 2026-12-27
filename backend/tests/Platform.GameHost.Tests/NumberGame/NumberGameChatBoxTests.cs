using System.Text.Json.Nodes;
using Platform.GameHost.Games.NumberGame;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Tests.NumberGame;

/// <summary>
/// The room's box, the answer to 1305 (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §6): the newest
/// <see cref="NumberGameChat.HistoryLines"/> of the lines and tickets together, chosen by time, and handed over TICKETS FIRST
/// (<c>iB</c> 1), LINES LAST (<c>iB</c> 0) — the client reads only the last few of <c>bH</c> into its chat box (defect N7, ticket 04
/// of round 4), so a board busy with tickets would otherwise leave the box empty. Each kind keeps its own order, oldest first.
/// </summary>
public sealed class NumberGameChatBoxTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_box_holds_the_newest_of_both_with_every_line_after_every_ticket()
    {
        // Twelve tickets, one every ten seconds, and four lines said among them: sixteen in all, two more than the box holds.
        var tickets = Enumerable.Range(0, 12)
            .Select(i => new NumberGameTicket(i + 1, $"player{i}", 1, "Tài", 10_000, Start.AddSeconds(i * 10)))
            .ToList();
        var lines = Enumerable.Range(0, 4)
            .Select(i => new LivestreamChatLine(
                i + 1, 609, LivestreamChatKind.Line, $"said{i}", $"line {i}", null, null, Start.AddSeconds(55 + (i * 10))))
            .ToList();

        // The frame is the plugin's envelope [5, {...}]; the box is its body's bH.
        var box = (JsonArray)NumberGameChatFrames.Box(lines, tickets)[1]!["bH"]!;
        Assert.Equal(NumberGameChat.HistoryLines, box.Count);

        // The two oldest tickets fell out by time; what is left is every ticket, then every line.
        var kinds = box.Select(node => (int)node!["iB"]!).ToList();
        Assert.Equal(kinds.OrderByDescending(kind => kind), kinds);
        Assert.Equal(4, kinds.Count(kind => kind == 0));
        Assert.Equal(
            Enumerable.Range(2, 10).Select(i => $"player{i}"),
            box.Where(node => (int)node!["iB"]! == 1).Select(node => (string)node!["fu"]!));
        Assert.Equal(
            ["line 0", "line 1", "line 2", "line 3"],
            box.Where(node => (int)node!["iB"]! == 0).Select(node => (string)node!["mgs"]!));
    }

    [Fact]
    public void A_box_of_lines_alone_keeps_them_oldest_first()
    {
        var lines = Enumerable.Range(0, 3)
            .Select(i => new LivestreamChatLine(
                i + 1, 609, LivestreamChatKind.Line, $"said{i}", $"line {i}", null, null, Start.AddSeconds(i)))
            .ToList();
        var box = (JsonArray)NumberGameChatFrames.Box(lines, [])[1]!["bH"]!;
        Assert.Equal(["line 0", "line 1", "line 2"], box.Select(node => (string)node!["mgs"]!));
    }
}
