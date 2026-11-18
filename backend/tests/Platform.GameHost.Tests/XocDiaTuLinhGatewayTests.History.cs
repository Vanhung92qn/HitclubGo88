using System.Globalization;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>
/// A joiner of a Tứ Linh room is told the room's last lines (docs/THIET-KE-QUAN-LY-BOT.md §7.2): the client keeps no chat and asks for
/// none — a line is a bubble over its writer's seat (XocDiaTuLinhGameView.ts:553-560, 1526-1544) — so the lines come right after the room's
/// snapshot as the chat lines (102) they were, as many as the bot settings give, each once, in the joiner's codec.
/// </summary>
public sealed partial class XocDiaTuLinhGatewayTests
{
    public static TheoryData<bool> Codecs => new() { true, false };

    [Theory]
    [MemberData(nameof(Codecs))]
    public async Task A_joiner_is_told_the_rooms_last_lines_after_its_snapshot_each_once(bool json)
    {
        var knobs = new TestKnobs(BotKnobsChatTests.Settings(XocDiaTuLinhOptions.GameId) with { HistoryLines = 2 });
        await using var host = await HostAsync(knobs: knobs);
        var writer = await host.SignUpAsync("xocdia031", "xocdiashow31");
        var joiner = await host.SignUpAsync("xocdia032", "xocdiashow32");
        await using var a = await host.ConnectAsync(writer);
        const string Room = "SD_HaiHuyenVuPlugin";
        await a.SendAsync(Request(Room, 1950));
        await a.NextAsync(cmd: 202);
        await a.NextAsync(cmd: 904, within: TimeSpan.FromSeconds(20));
        foreach (var line in new[] { "một", "hai", "ba" })
        {
            // Within the chat's budget: two lines at once, then one every 3 s (XocDiaTuLinhDualGame.Chat).
            if (line == "ba")
            {
                await Task.Delay(XocDiaTuLinhDualGame.Chat.Interval + TimeSpan.FromMilliseconds(200), Ct);
            }

            await a.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = line }));
            Assert.Equal(line, (await a.NextAsync(cmd: 102))["mgs"]!.GetValue<string>());
        }

        await using var b = await host.ConnectAsync(joiner, json);
        await b.SendAsync(Request(Room, 1950));
        await b.NextAsync(cmd: 202);
        var uid = writer.PlayerId.ToString(CultureInfo.InvariantCulture);
        foreach (var line in new[] { "hai", "ba" })
        {
            var said = await b.NextAsync(cmd: 102);
            Assert.Equal((uid, line), (said["uid"]!.GetValue<string>(), said["mgs"]!.GetValue<string>()));
        }

        // Each once: the next line the joiner is told is the next one written — its own, within its own chat budget.
        await b.SendAsync(Request(Room, 102, new JsonObject { ["mgs"] = "bốn" }));
        var next = await b.NextAsync(cmd: 102);
        Assert.Equal((joiner.PlayerId.ToString(CultureInfo.InvariantCulture), "bốn"), (next["uid"]!.GetValue<string>(), next["mgs"]!.GetValue<string>()));
    }
}
