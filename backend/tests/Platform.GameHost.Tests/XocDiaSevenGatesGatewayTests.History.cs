using System.Text.Json.Nodes;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Tests.Rooms;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// A joiner of a 2009 table is told the table's last lines (docs/THIET-KE-QUAN-LY-BOT.md §7.2): the client keeps no chat and asks for
/// none — a line is a bubble over its writer's seat — so the lines come right after the table's snapshot as the chat lines (102) they
/// were, as many as the bot settings give, each once.
/// </summary>
public sealed partial class XocDiaSevenGatesGatewayTests
{
    [Fact]
    public async Task A_joiner_is_told_the_tables_last_lines_after_its_snapshot_each_once()
    {
        var knobs = new TestKnobs(BotKnobsChatTests.Settings(Short.GameId) with { HistoryLines = 2 });
        await using var host = await HostAsync(open: true, knobs: knobs);
        var writer = await host.SignUpAsync("xdseven21", "xdsevenshw21");
        var joiner = await host.SignUpAsync("xdseven22", "xdsevenshw22");
        await using var a = await host.CardAsync(writer);
        var room = Room(1);
        await a.JoinAsync(room);
        await a.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        foreach (var line in new[] { "một", "hai", "ba" })
        {
            // Within the chat's budget: two lines at once, then one every 3 s (XocDiaSevenGatesGame.Chat).
            if (line == "ba")
            {
                await Task.Delay(XocDiaSevenGatesGame.Chat.Interval + TimeSpan.FromMilliseconds(200), Ct);
            }

            await a.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = line }));
            Assert.Equal(line, (string)(await a.NextAsync(TableWire.Chat))["mgs"]!);
        }

        await using var b = await host.CardAsync(joiner);
        await b.JoinAsync(room);
        foreach (var line in new[] { "hai", "ba" })
        {
            var told = await b.NextAsync(TableWire.Chat);
            Assert.Equal((Uid(writer), line), ((string)told["uid"]!, (string)told["mgs"]!));
        }

        // Each once: the next line the joiner is told is the next one written — its own, within its own chat budget.
        await b.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = "bốn" }));
        var next = await b.NextAsync(TableWire.Chat);
        Assert.Equal((Uid(joiner), "bốn"), ((string)next["uid"]!, (string)next["mgs"]!));
        Assert.Equal(["hai", "ba", "bốn"], b.Of(TableWire.Chat).Select(told => (string)told["mgs"]!));
    }
}
