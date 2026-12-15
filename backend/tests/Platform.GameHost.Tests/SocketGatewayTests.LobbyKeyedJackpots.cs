using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.Slots.KimCuong.Classic;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TrenDuoi;

namespace Platform.GameHost.Tests;

/// <summary>
/// 324's lobby jackpot clock on the real database (docs/cong/THIET-KE-C5-DOI-B.md §2.12): the generation-B lobby reads the C5 Baccarat
/// BigWin tile's jackpot only from a 10000 whose <c>Js</c> is empty, under <c>JsKt</c>, a string (WSMiniGamesHandle.ts:151;
/// LobbyViewController.updateSlotJackpot). Its number is the one Sunwin's Live icons read: the newest Dealer round's, while the switch is
/// open. 324 closed — every portal today — the lobby is told byte for byte what it was told before, and as many frames; Sunwin's wire never
/// tells a keyed jackpot.
/// </summary>
public sealed partial class SocketGatewayTests
{
    /// <summary>A quote inside a JSON string as the wire's encoder writes it (JavaScriptEncoder.Default).</summary>
    private const string Q = @"\u0022";

    private const short BaccaratBigWin = 324;

    [Fact]
    public async Task A_generation_b_lobby_is_told_324_s_jackpot_in_a_10000_of_its_own_only_while_its_switch_is_open_and_a_round_holds_one()
    {
        await using var host = await GenerationBHostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(TrenDuoiOptions.GameId, open: true, "the tests", "open for the tests", Ct));
        // 324 as every portal holds it today, closed — and a round of it holding the upstream's jackpot, an older one too.
        Assert.False(await host.Db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {BaccaratBigWin}"));
        await RecordLiveRoundAsync(host, BaccaratBigWin, session: 9, jackpot: 7_000_000);
        await RecordLiveRoundAsync(host, BaccaratBigWin, session: 10, jackpot: 7_654_321);
        var watcher = await host.SignUpAsync("genbkeyed01", "genbkeyedshow1");
        var newcomer = await host.SignUpAsync("genbkeyed02", "genbkeyedshow2");
        using var lobby = await GenerationBMiniAsync(host, watcher);
        var rows = $$"""[5,{"cmd":10000,"Js":[{{GenerationBTrenDuoiRows}}]}]""";

        // Closed: the 10001 is answered as before 324's clock — one 10000, its rows — and no other 10000 comes before the marker's answer.
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        Assert.Equal(rows, Assert.Single(await LobbyJackpotsBeforeTheMarkerAsync(lobby)));
        var board = host.Services.GetRequiredService<SlotBoard>();
        var closed = await board.ReadAsync(Ct);
        Assert.Empty(closed.Keyed);
        Assert.Equal(closed.Version, (await board.ReadAsync(Ct)).Version);

        // Opened: the pump's next reading tells the lobby both frames, the rows' first — beside rows in Js, JsKt would never be read.
        Assert.NotNull(await switches.SetAsync(BaccaratBigWin, open: true, "the tests", "open for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal(rows, await ReceiveLobbyJackpotsAsync(lobby));
        var keyed = await ReceiveLobbyJackpotsAsync(lobby);
        Assert.Equal($$$"""[5,{"cmd":10000,"Js":[],"JsKt":"{{{{Q}}}lctp_baccarat_77778{{{Q}}}:{{{{Q}}}BCR_BIGWIN_JP_GRAND{{{Q}}}:7654321}}"}]""", keyed);
        Assert.Equal(7_654_321, ClientReadsTheTileClock(keyed));

        // A newer round holds a larger one, the newest none: the newest that holds one is told (never a 0 made up).
        await RecordLiveRoundAsync(host, BaccaratBigWin, session: 11, jackpot: 7_700_000);
        await RecordLiveRoundAsync(host, BaccaratBigWin, session: 12, jackpot: null);
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal(rows, await ReceiveLobbyJackpotsAsync(lobby));
        Assert.Equal(7_700_000, ClientReadsTheTileClock(await ReceiveLobbyJackpotsAsync(lobby)));

        // A lobby arriving now: its 10001's answer is both frames, and nothing else of the jackpots before the marker's.
        using (var arriving = await GenerationBMiniAsync(host, newcomer))
        {
            await SendTextAsync(arriving, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
            var told = await LobbyJackpotsBeforeTheMarkerAsync(arriving);
            Assert.Equal(2, told.Count);
            Assert.Equal(rows, told[0]);
            Assert.Equal(7_700_000, ClientReadsTheTileClock(told[1]));
        }

        // Closed again: the reading changed, so the rows go out once more — alone; the tile keeps the last number it was told.
        Assert.NotNull(await switches.SetAsync(BaccaratBigWin, open: false, "the tests", "closed for the tests", Ct));
        host.Clock.Advance(SlotBoard.Every);
        Assert.Equal(rows, await ReceiveLobbyJackpotsAsync(lobby));
        Assert.Empty(await LobbyJackpotsBeforeTheMarkerAsync(lobby));
        Assert.Empty((await board.ReadAsync(Ct)).Keyed);
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_sunwin_lobby_is_told_no_keyed_jackpot_even_with_324_open_and_its_jackpot_recorded(bool json)
    {
        await using var host = await HostAsync();
        var switches = new GameSwitchStore(host.Db.App);
        Assert.NotNull(await switches.SetAsync(KimCuongClassicMachine.Gid, open: true, "the tests", null, Ct));
        Assert.NotNull(await switches.SetAsync(BaccaratBigWin, open: true, "the tests", null, Ct));
        await RecordLiveRoundAsync(host, BaccaratBigWin, session: 10, jackpot: 7_654_321);
        var player = await host.SignUpAsync("sunkeyed01", "sunkeyedshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        // Sunwin's lobby asks its icons' jackpots over REST: its 10001 is answered by the one frame it always was, the marker's next.
        await mini.SendAsync(Frame(6, "MiniGame", "lobbyPlugin", new JsonObject { ["cmd"] = 10001 }));
        await mini.SendAsync(BetHistory());
        Assert.Equal(
            """[5,{"cmd":10000,"Js":[{"J":500000,"aid":1,"b":100,"gid":202},{"J":5000000,"aid":1,"b":1000,"gid":202},{"J":50000000,"aid":1,"b":10000,"gid":202}]}]""",
            (await mini.ReceiveAsync()).ToJsonString());
        Assert.Equal("""[5,{"cmd":1009,"aid":1,"items":[]}]""", (await mini.ReceiveAsync()).ToJsonString());
        Assert.Empty((await host.Services.GetRequiredService<SlotBoard>().ReadAsync(Ct)).Keyed);
    }

    /// <summary>A Dealer round of a live game, with the jackpot the feed recorded on it (1955 / the C5 meter), or none.</summary>
    private static async Task RecordLiveRoundAsync(GameHostOverDatabase host, short gameId, long session, long? jackpot)
    {
        await using var command = host.Db.Admin.CreateCommand(
            "INSERT INTO game.live_round (game_id, session_id, phase, jackpot_amount) VALUES ($1, $2, 1, $3)");
        command.Parameters.AddWithValue(gameId);
        command.Parameters.AddWithValue(session);
        command.Parameters.AddWithValue(jackpot is { } amount ? amount : DBNull.Value);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>
    /// The tile's number as the client reads the frame: <c>JsKt</c> is a string, its first backslash dropped, then parsed
    /// (LobbyViewController.updateSlotJackpot), the tile's key read as a number (getJackpotSlotData).
    /// </summary>
    private static long ClientReadsTheTileClock(string frame)
    {
        var body = JsonNode.Parse(frame)![1]!.AsObject();
        Assert.Empty(body["Js"]!.AsArray());
        var text = body["JsKt"]!.GetValue<string>();
        var at = text.IndexOf('\\', StringComparison.Ordinal);
        var parsed = JsonNode.Parse(at < 0 ? text : text.Remove(at, 1))!;
        return parsed[SimmsJsonLobbyJackpotRows.BaccaratBigWin.PageId]![SimmsJsonLobbyJackpotRows.BaccaratBigWinKey]!.GetValue<long>();
    }

    /// <summary>The next 10000, past the frames of the lobby's icons (Tài Xỉu's, the Live games').</summary>
    private static async Task<string> ReceiveLobbyJackpotsAsync(WebSocket socket)
    {
        for (var skipped = 0; skipped < 200; skipped++)
        {
            var frame = await ReceiveTextAsync(socket);
            if (JsonNode.Parse(frame)![1]?["cmd"]?.GetValue<long>() == 10000)
            {
                return frame;
            }
        }

        throw new InvalidOperationException("No 10000 in 200 frames.");
    }

    /// <summary>
    /// Sends a marker through the zone's work loop — Tài Xỉu's history, 1007 — and returns every 10000 that came before its answer: what
    /// an earlier command or push of this zone told the lobby, in order, and nothing that comes after.
    /// </summary>
    private static async Task<List<string>> LobbyJackpotsBeforeTheMarkerAsync(WebSocket socket)
    {
        await SendTextAsync(socket, TaiXiuText("\"1007\"", """ "sid":"1","aid":"1" """));
        var told = new List<string>();
        for (var frames = 0; frames < 200; frames++)
        {
            var frame = await ReceiveTextAsync(socket);
            var cmd = JsonNode.Parse(frame)![1]?["cmd"]?.GetValue<long>();
            if (cmd == 1007)
            {
                return told;
            }

            if (cmd == 10000)
            {
                told.Add(frame);
            }
        }

        throw new InvalidOperationException("No answer to the marker in 200 frames.");
    }
}
