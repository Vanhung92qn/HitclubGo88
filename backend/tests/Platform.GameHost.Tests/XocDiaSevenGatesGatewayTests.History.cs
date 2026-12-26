using System.Text.Json.Nodes;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Tests.Rooms;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// A 2009 table's 202 lists the table's last lines (<c>cH</c>): the client empties its chat box at every 202 and fills it with them
/// (GameController.ts:352-359), so a player who leaves the room and comes back — or whose socket is new — finds the chat it left.
/// </summary>
public sealed partial class XocDiaSevenGatesGatewayTests
{
    [Fact]
    public async Task Every_202_lists_the_tables_last_lines_in_order_and_a_line_since_comes_once()
    {
        await using var host = await HostAsync(open: true);
        var writer = await host.SignUpAsync("xdseven21", "xdsevenshw21");
        var room = Room(1);
        var before = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds();
        await using (var a = await host.CardAsync(writer))
        {
            Assert.Null((await a.JoinAsync(room))["cH"]);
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
        }

        // The writer again, on a new socket, and somebody new: the same three lines, oldest first, none of them told as a line.
        foreach (var player in new[] { writer, await host.SignUpAsync("xdseven22", "xdsevenshw22") })
        {
            await using var b = await host.CardAsync(player);
            var kept = (await b.JoinAsync(room))["cH"]!.AsArray();
            Assert.Equal(["một", "hai", "ba"], kept.Select(line => (string)line!["mgs"]!));
            Assert.All(kept, line => Assert.Equal((Uid(writer), "xdsevenshw21"), ((string)line!["uid"]!, (string)line["fu"]!)));
            Assert.Equal(kept.Select(line => (long)line!["tst"]!).Order(), kept.Select(line => (long)line!["tst"]!));
            Assert.All(kept, line => Assert.True((long)line!["tst"]! > before));
            if (player != writer)
            {
                await b.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = "bốn" }));
                var next = await b.NextAsync(TableWire.Chat);
                Assert.Equal((Uid(player), "bốn"), ((string)next["uid"]!, (string)next["mgs"]!));
                Assert.Equal(["bốn"], b.Of(TableWire.Chat).Select(told => (string)told["mgs"]!));
            }
        }
    }
}
