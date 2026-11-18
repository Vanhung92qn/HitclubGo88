using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.BauCua.Classic;
using Platform.GameHost.Games.BauCua.LocThu;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// A joiner of a Bầu Cua table is told the table's last lines (docs/THIET-KE-QUAN-LY-BOT.md §7.2): neither client keeps chat or asks for
/// it — a line is a bubble over its writer's seat (BauCuaFullScreenGameView.ts:314-320, 373-376; BauCuaController.ts:782-787,
/// 1066-1070) — so the lines come right after the joiner's room as the chat lines (102) they were, as many as the bot settings give, each
/// once, in the joiner's codec.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_classic_bau_cua_joiner_is_told_the_rooms_last_lines_after_its_room_each_once(bool json)
    {
        await using var host = await HostAsync(services: services =>
        {
            services.AddKeyedSingleton(BauCuaClassicOptions.GameId, QuickClassicRounds);
            services.AddSingleton<IBotKnobs>(new TestKnobs(BotKnobsChatTests.Settings(BauCuaClassicOptions.GameId) with { HistoryLines = 2 }));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaClassicOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        var writer = await host.SignUpAsync("bchist01", "bchistshow01");
        var joiner = await host.SignUpAsync("bchist02", "bchistshow02");
        await using var writing = await ClassicRoomAsync(host, writer);
        foreach (var line in new[] { "một", "hai", "ba" })
        {
            await writing.SendAsync(ClassicChat(line));
            Assert.Equal(line, (await ReceiveUntilAsync(writing, 102))["mgs"]!.GetValue<string>());
        }

        var joining = await host.ConnectAsync(BauCuaClassicServiceCollectionExtensions.Endpoint, joiner.Tokens.WsToken, json);
        await using (joining)
        {
            await joining.LogInAndDrainAsync(joiner.Tokens.Signature);
            await joining.SendAsync(Frame(6, "Simms", "channelPlugin", new JsonObject { ["cmd"] = 307, ["gid"] = 12, ["aid"] = 1 }));
            await ReceiveUntilAsync(joining, 307);
            await joining.SendAsync(Frame(3, "Simms", BauCuaClassicWire.RoomId, ""));
            await ReceiveUntilAsync(joining, 202);
            await TellsTheLastLinesOnceAsync(writer, joiner, joining, ClassicChat);
        }
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_loc_thu_joiner_is_told_the_tables_last_lines_after_its_table_each_once(bool json)
    {
        await using var host = await HostAsync(services: services =>
        {
            services.AddKeyedSingleton(BauCuaLocThuOptions.GameId, QuickRounds);
            services.AddSingleton<IBotKnobs>(new TestKnobs(BotKnobsChatTests.Settings(BauCuaLocThuOptions.GameId) with { HistoryLines = 2 }));
        });
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(BauCuaLocThuOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        var writer = await host.SignUpAsync("bchist03", "bchistshow03");
        var joiner = await host.SignUpAsync("bchist04", "bchistshow04");
        await using var writing = await DualAsync(host, writer, json: true);
        await JoinAsync(writing);
        foreach (var line in new[] { "một", "hai", "ba" })
        {
            await writing.SendAsync(BauCuaChat(line));
            Assert.Equal(line, (await ReceiveUntilAsync(writing, 102))["mgs"]!.GetValue<string>());
        }

        await using var joining = await DualAsync(host, joiner, json);
        await JoinAsync(joining);
        await TellsTheLastLinesOnceAsync(writer, joiner, joining, BauCuaChat);
    }

    /// <summary>
    /// The joiner, its room just read, is told the writer's last two lines, in order, then only what is written after them: its own line,
    /// written next (within its own chat budget), is the next it is told.
    /// </summary>
    private static async Task TellsTheLastLinesOnceAsync(SignedIn writer, SignedIn joiner, TestSocket joining, Func<string, JsonArray> chat)
    {
        var uid = writer.PlayerId.ToString(CultureInfo.InvariantCulture);
        foreach (var line in new[] { "hai", "ba" })
        {
            var told = await ReceiveUntilAsync(joining, 102);
            Assert.Equal((uid, line), (told["uid"]!.GetValue<string>(), told["mgs"]!.GetValue<string>()));
        }

        await joining.SendAsync(chat("bốn"));
        var next = await ReceiveUntilAsync(joining, 102);
        Assert.Equal((joiner.PlayerId.ToString(CultureInfo.InvariantCulture), "bốn"), (next["uid"]!.GetValue<string>(), next["mgs"]!.GetValue<string>()));
    }

    private static JsonArray ClassicChat(string line) =>
        Frame(5, "Simms", BauCuaClassicWire.RoomId, new JsonObject { ["cmd"] = 102, ["mgs"] = line });
}
