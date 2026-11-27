using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Games.CoUp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Identity;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.GameHost.Games.CoUp;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.GameHost.Tests.SicboGatewayTests;

namespace Platform.GameHost.Tests.CoUp;

/// <summary>
/// Cờ Úp through the real host and two real cc30 sockets (docs/THIET-KE-CO-UP.md §13.4): the lobby, a group pairing the two, the round
/// opened by the driver, moves, a refused move, a face-down piece taken, a resignation paid, a rematch refused, <c>glt</c> — and every
/// frame both sockets received scanned for what a player may not know (§9).
/// </summary>
public sealed class CoUpGatewayTests(PostgresFixture fixture)
{
    private const short GameId = 402;
    private const long Grant = 10_000_000;
    private const long Stake = 10_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_players_play_a_round_through_the_socket_and_no_frame_tells_a_face_down_piece()
    {
        await using var host = await HostAsync();
        var red = await host.SignUpAsync("coup01", "cothuDo");
        var black = await host.SignUpAsync("coup02", "cothuDen");
        await using var a = await host.ConnectAsync(red.Tokens.AccessToken);
        await using var b = await host.ConnectAsync(black.Tokens.AccessToken);
        var seen = new Dictionary<Cc30Client, List<Cc30Message>> { [a] = [], [b] = [] };
        var ida = red.PlayerId.ToString(CultureInfo.InvariantCulture);
        var idb = black.PlayerId.ToString(CultureInfo.InvariantCulture);

        // The lobby: twenty rows (ten stakes, two clocks), stakes in hundredths, the player as the table knows it.
        await a.RequestAsync("client-join-game-request", Request(red, "j-a", new JsonObject { ["env"] = 1 }));
        var lobby = await Next(a, m => m.Event == "client-join-game-result");
        var rows = lobby.Data["7993"]!["tl"]!.GetValue<string>().Split(',');
        Assert.Equal(20, rows.Length);
        Assert.Contains("G10000_5:100:1000:300:30:2:0:0|20", rows);
        Assert.Equal(ida, lobby.Data["userInfo"]!["mdu"]!["eui"]!.GetValue<string>());
        Assert.True(lobby.Data["7993"]!["sard"]!.GetValue<bool>());

        // A row picked by both: one table, answered by client-join-table-result naming the command (commandId, GS:193-200).
        await a.RequestAsync("client-join-table-by-group-info", Request(red, "g-a", new JsonObject { ["groupId"] = "G10000_5", ["matchTime"] = 300, ["betAmount"] = Stake }));
        var joinedA = await Next(a, m => m.Event == "client-join-table-result");
        Assert.Equal("g-a", joinedA.Data["commandId"]!.GetValue<string>());
        var tableId = joinedA.Data["groupId"]!.GetValue<string>();
        Assert.NotNull(joinedA.Data[ida]!["pi"]);
        await a.OpenChannelAsync("/p-" + tableId);

        await b.RequestAsync("client-join-game-request", Request(black, "j-b", new JsonObject { ["env"] = 1 }));
        await Next(b, m => m.Event == "client-join-game-result");
        await b.RequestAsync("client-join-table-by-group-info", Request(black, "g-b", new JsonObject { ["groupId"] = "G10000_5", ["matchTime"] = 300, ["betAmount"] = Stake }));
        Assert.Equal(tableId, (await Next(b, m => m.Event == "client-join-table-result")).Data["groupId"]!.GetValue<string>());
        await b.OpenChannelAsync("/p-" + tableId);

        // Both ready by default: the table confirms; each confirms; the driver opens the round (ten stakes each held).
        await a.RequestAsync("confirm-ready", Request(red, "c-a"));
        await b.RequestAsync("confirm-ready", Request(black, "c-b"));
        var setup = await Next(a, m => m.Event == "state-updated" && m.Channel == "presence" && Phase(m.Data[tableId]?["data"]) == 1);
        var board = setup.Data[tableId]!["data"]!["cmd"]!["data"]!;
        var pns = board["pns"]!.GetValue<string>().Split(',');
        Assert.Equal(1, board["bv"]!.GetValue<int>());
        Assert.Equal(Grant - (10 * Stake), await host.BalanceAsync(red.PlayerId));

        // The round's arrangement set to the standard one (as the owner): the moves below play as written.
        var roundId = await host.Db.ScalarAsync<long>("SELECT id FROM game.coup_round");
        await host.AsOwnerAsync($"UPDATE game.coup_round SET arrangement = '{Arrangement.Standard().Encode()}' WHERE id = {roundId}");
        var (first, firstToken, second, secondToken) = pns[0] == ida ? (a, red, b, black) : (b, black, a, red);

        // Red's face-down piece on h2 moves like a cannon to e2 and turns over: a cannon (idn "5:1:22"), told to both.
        await first.RequestAsync("client-down-chess-request", Request(firstToken, "m-1", new JsonObject { ["indexOld"] = 19, ["indexNew"] = 22, ["gn"] = "x", ["tableId"] = tableId }));
        var moved = await Answered(first, "m-1");
        Assert.Equal((2, "5:1:22", "0000"), (moved["cmd"]!.GetValue<int>(), moved["idn"]!.GetValue<string>(), moved["drs"]!.GetValue<string>()));
        Assert.Equal("5:1:22", Event(await Next(second, m => EventOf(m)?["cmd"]?.GetValue<int>() == 2))["idn"]!.GetValue<string>());

        // An illegal move is refused with drs: the client takes its piece back (BV:265-286).
        await second.RequestAsync("client-down-chess-request", Request(secondToken, "m-2", new JsonObject { ["indexOld"] = 84, ["indexNew"] = 74 }));
        var refused = Event(await Next(second, m => m.Event == "state-updated" && m.Data["7993"]?["data"]?["commandId"]?.GetValue<string>() == "m-2"));
        Assert.Equal("0053", refused["drs"]!.GetValue<string>());

        // Black's cannon to e7; Red's cannon takes the face-down pawn on e6 over its own pawn on e3, and checks.
        await Play(second, secondToken, "m-3", 64, 67);
        var taking = await Play(first, firstToken, "m-4", 22, 58);
        Assert.Equal(1, taking["bs"]!.GetValue<int>());
        Assert.Equal("1:1#", taking["ce"]!.GetValue<string>());
        var told = Event(await Next(second, m => EventOf(m)?["ikc"]?.GetValue<int>() == 1));
        Assert.Equal("8:1#", told["ce"]!.GetValue<string>());

        // Black gives up: the round ends, the driver pays it, both see the result (wp with their own team).
        await second.RequestAsync("client-xin-thua-request", Request(secondToken, "x-1", new JsonObject { ["gn"] = "x", ["tableId"] = tableId }));
        var result = Event(await Next(first, m => EventOf(m)?["wp"] is not null));
        Assert.Equal(("XT", 98_000L, "1"), (result["ld"]!.GetValue<string>(), result["sam"]!.GetValue<long>(), result["wp"]!.GetValue<string>().Split(':')[1]));
        var lost = Event(await Next(second, m => EventOf(m)?["wp"] is not null));
        Assert.Equal("2", lost["wp"]!.GetValue<string>().Split(':')[1]);
        Assert.Equal("1:1#", lost["edn"]!.GetValue<string>().Split('|')[1] + "#");
        Assert.Equal(Grant + (10 * Stake) - 2_000, await host.BalanceAsync(first == a ? red.PlayerId : black.PlayerId));
        Assert.Equal(Grant - (10 * Stake), await host.BalanceAsync(first == a ? black.PlayerId : red.PlayerId));

        // The loser says no to a rematch: its own command's leave result, back to the lobby; the other is at the table still (glt).
        await second.RequestAsync("client-start-game-request", Request(secondToken, "r-1", new JsonObject { ["quickStart"] = 0, ["cancel"] = 1 }));
        Assert.Equal("r-1", (await Next(second, m => m.Event == "client-leave-table-result")).Data["commandId"]!.GetValue<string>());
        await first.RequestAsync("glt", Request(firstToken, "l-1"));
        var latest = await Next(first, m => m.Event == "multi-state-pushed");
        Assert.Equal("l-1", latest.Data["commandId"]!.GetValue<string>());
        Assert.NotNull(latest.Data[tableId]);

        // The history popup and the replay (docs/HOP-DONG-CO-UP.md §9): the list (curPage a number, five a page), then the round's
        // detail — its moves in the replay's form, five fields each, what turned over named, what was taken named now it is over.
        using var http = host.CreateClient();
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", firstToken.Tokens.AccessToken);
        var list = JsonNode.Parse(await http.GetStringAsync("/cc30/history/getUserHistoryChess?gameId=ktc_7993&size=5&curPage=1", Ct))!["data"]!;
        Assert.Equal((1, 1), (list["curPage"]!.GetValue<int>(), list["totalPage"]!.GetValue<int>()));
        var line = Assert.Single(list["resultList"]!.AsArray())!;
        Assert.Equal(("w", 98_000L, "30s - 5'"), (line["boardStatus"]!.GetValue<string>(), line["winLoss"]!.GetValue<long>(), line["tableType"]!.GetValue<string>()));
        var detail = JsonNode.Parse(await http.GetStringAsync($"/cc30/history/getUserHistoryChessDetails?gameId=ktc_7993&pId={line["sessionId"]!.GetValue<string>()}", Ct))!["data"]!;
        Assert.Equal((1, "XT"), (detail["color"]!.GetValue<int>(), detail["reason"]!.GetValue<string>()));
        var turns = detail["history"]!.GetValue<string>().Split(';').Select(turn => turn.Split(',').Select(move => move.Split(':')).ToArray()).ToArray();
        Assert.Equal([2, 1], turns.Select(turn => turn.Length));
        Assert.All(turns.SelectMany(turn => turn), move => Assert.Equal(5, move.Length));
        Assert.Equal(("h2-e2=P", "h7-e7=P", "Pe2.e6"), (turns[0][0][0], turns[0][1][0], turns[1][0][0]));
        Assert.Equal(("1", "1"), (turns[1][0][3], turns[1][0][4]));

        // Every board told showed a piece that never moved as 8 (§9): the scan looked at frames, and at least the opening's.
        var boards = seen.Values.SelectMany(list => list).SelectMany(Boards).ToList();
        Assert.NotEmpty(boards);
        foreach (var (bi, movedFrom) in boards)
        {
            foreach (var (code, square) in bi.Split('|').SelectMany(team => team.Split(';')).Select(Parse))
            {
                if (Squares.OriginKind(square) is { } kind && kind != PieceKind.General && !movedFrom.Contains(square) && square != 22 && square != 67 && square != 58)
                {
                    Assert.Equal(Pieces.HiddenCode, code);
                }
            }
        }

        async Task<Cc30Message> Next(Cc30Client client, Func<Cc30Message, bool> match) =>
            await client.NextAsync(m =>
            {
                seen[client].Add(m);
                return match(m);
            }, Ct);

        async Task<JsonObject> Play(Cc30Client client, SignedIn player, string command, int from, int to)
        {
            await client.RequestAsync("client-down-chess-request", Request(player, command, new JsonObject { ["indexOld"] = from, ["indexNew"] = to }));
            var frame = await Answered(client, command);
            Assert.Equal("0000", frame["drs"]?.GetValue<string>());
            return frame;
        }

        // The answer naming a move: its frame carries the move — or the narrator told the move a moment before, in the frame before it.
        async Task<JsonObject> Answered(Cc30Client client, string command)
        {
            var answer = await Next(client, m => m.Event == "state-updated" && m.Data["7993"]?["data"]?["commandId"]?.GetValue<string>() == command);
            return EventOf(answer) ?? seen[client].Select(EventOf).Last(e => e?["cmd"]?.GetValue<int>() == 2)!;
        }
    }

    /// <summary>
    /// Part B2 after review (Q5): a player the admin bans from Cờ Úp in the middle of a game plays it on — no machine plays a Cờ Úp turn,
    /// so a socket ended there was a game lost on the clock: the socket stays, the banned player's moves are answered, and the round ends
    /// and pays as it would. A new sitting is refused, as the game's maintenance (0099).
    /// </summary>
    [Fact]
    public async Task A_player_banned_in_the_middle_of_a_game_plays_it_to_its_end_and_sits_down_no_more()
    {
        await using var host = await HostAsync();
        var red = await host.SignUpAsync("coup71", "bicamDo");
        var black = await host.SignUpAsync("coup72", "bicamDen");
        await using var a = await host.ConnectAsync(red.Tokens.AccessToken);
        await using var b = await host.ConnectAsync(black.Tokens.AccessToken);
        var ida = red.PlayerId.ToString(CultureInfo.InvariantCulture);
        string tableId = string.Empty;
        foreach (var (client, player, name) in new[] { (a, red, "a"), (b, black, "b") })
        {
            await client.RequestAsync("client-join-game-request", Request(player, "j-" + name, new JsonObject { ["env"] = 1 }));
            await client.NextAsync(m => m.Event == "client-join-game-result", Ct);
            await client.RequestAsync("client-join-table-by-group-info", Request(player, "g-" + name, new JsonObject { ["groupId"] = "G10000_5", ["matchTime"] = 300, ["betAmount"] = Stake }));
            tableId = (await client.NextAsync(m => m.Event == "client-join-table-result", Ct)).Data["groupId"]!.GetValue<string>();
            await client.OpenChannelAsync("/p-" + tableId);
        }

        await a.RequestAsync("confirm-ready", Request(red, "c-a"));
        await b.RequestAsync("confirm-ready", Request(black, "c-b"));
        var setup = await a.NextAsync(m => m.Event == "state-updated" && m.Channel == "presence" && Phase(m.Data[tableId]?["data"]) == 1, Ct);
        var pns = setup.Data[tableId]!["data"]!["cmd"]!["data"]!["pns"]!.GetValue<string>().Split(',');
        var roundId = await host.Db.ScalarAsync<long>("SELECT id FROM game.coup_round");
        await host.AsOwnerAsync($"UPDATE game.coup_round SET arrangement = '{Arrangement.Standard().Encode()}' WHERE id = {roundId}");
        var (first, firstPlayer, second, secondPlayer) = pns[0] == ida ? (a, red, b, black) : (b, black, a, red);

        // The player to move is banned, and the host reads it (its books told).
        await host.AsOwnerAsync($"INSERT INTO identity.player_restriction (player_id, what, game_id, until, reason, set_by) VALUES ({firstPlayer.PlayerId}, 2, {CoUpHosting.GameId}, NULL, 'kiểm tra', 1)");
        var restrictions = host.Services.GetRequiredService<PlayerRestrictions>();
        await restrictions.ReadAsync(Ct);
        Assert.NotNull(restrictions.Refusal(firstPlayer.PlayerId, CoUpHosting.GameId));

        // Its move is answered on the same socket; the other resigns; the round pays the banned winner as any.
        await first.RequestAsync("client-down-chess-request", Request(firstPlayer, "m-1", new JsonObject { ["indexOld"] = 19, ["indexNew"] = 22, ["gn"] = "x", ["tableId"] = tableId }));
        var moved = await first.NextAsync(m => m.Event == "state-updated" && (EventOf(m)?["cmd"]?.GetValue<int>() == 2 || m.Data["7993"]?["data"]?["commandId"]?.GetValue<string>() == "m-1"), Ct);
        Assert.Equal("5:1:22", Event(moved)["idn"]!.GetValue<string>());
        await second.RequestAsync("client-xin-thua-request", Request(secondPlayer, "x-1", new JsonObject { ["gn"] = "x", ["tableId"] = tableId }));
        Assert.NotNull(Event(await first.NextAsync(m => EventOf(m)?["wp"] is not null, Ct))["wp"]);
        Assert.Equal(Grant + (10 * Stake) - 2_000, await host.BalanceAsync(firstPlayer.PlayerId));

        // A new sitting: refused as the game's maintenance, no table joined.
        await first.RequestAsync(Platform.Protocol.CoUp.CoUpWire.QuickJoin, Request(firstPlayer, "q-1"));
        var refused = (await first.NextAsync(m => m.Event == Platform.Protocol.CoUp.CoUpWire.Error, Ct)).Payload.AsArray()[^1]!;
        Assert.Equal(("0099", "q-1"), (refused["code"]!.GetValue<string>(), refused["commandId"]!.GetValue<string>()));
    }

    /// <summary>
    /// The bots (§10, step C2): a person who sits down alone at a public table is joined by a bot of the reserve; the round opens, the bot
    /// plays its turns through the store at a person's pace — each told to the person's socket — and, its one round played, says no to the
    /// next and goes back to the lobby. It holds ten stakes and is paid from its own wallet like anybody. Siêu cao thủ (skill 4, D2) with the
    /// lab closed is handed what the face-down pieces really are — and nothing of it reaches the person's socket: every board told shows a
    /// piece no move ever touched face down (§9).
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task A_person_alone_at_a_table_is_joined_by_a_bot_that_plays_at_a_persons_pace_and_then_leaves(int skill, bool labClosed)
    {
        await using var host = await HostAsync(labClosed);
        await host.AsOwnerAsync(
            $"UPDATE game.coup_bot_settings SET enabled = true, skill = {skill}, join_min_ms = 0, join_max_ms = 0, rounds_min = 1, rounds_max = 1, rematch_percent = 0 WHERE game_id = 402");
        var person = await host.SignUpAsync("coup11", "nguoiThat");
        var machine = await host.SignUpAsync("coupbot11", "mayCoThu");
        await host.AsOwnerAsync($"UPDATE identity.player SET kind = 2 WHERE id = {machine.PlayerId}");
        await using var a = await host.ConnectAsync(person.Tokens.AccessToken);
        var heard = new List<Cc30Message>();

        await a.RequestAsync("client-join-game-request", Request(person, "j", new JsonObject { ["env"] = 1 }));
        await Next(m => m.Event == "client-join-game-result");
        await a.RequestAsync("client-join-table-by-group-info", Request(person, "g", new JsonObject { ["groupId"] = "G10000_5", ["matchTime"] = 300, ["betAmount"] = Stake }));
        var tableId = (await Next(m => m.Event == "client-join-table-result")).Data["groupId"]!.GetValue<string>();
        await a.OpenChannelAsync("/p-" + tableId);
        var table = long.Parse(tableId[4..], CultureInfo.InvariantCulture);

        // The bot sits down within the director's next turns; the person confirms, the bot too, and the driver opens the round.
        Assert.True(await Until($"SELECT count(*) = 1 FROM game.coup_seat WHERE table_id = {table} AND player_id = {machine.PlayerId} AND left_at IS NULL"));
        await a.RequestAsync("confirm-ready", Request(person, "c"));
        Assert.True(await Until($"SELECT count(*) = 1 FROM game.coup_round WHERE table_id = {table} AND status = 1"));
        Assert.Equal(Grant - (10 * Stake), await host.BalanceAsync(machine.PlayerId));

        // The person plays a legal move whenever it is its turn, until the bot has played twice.
        var store = new CoUpStore(host.Db.App, host.Db.Ledger, GameId, new CryptoRandomSource());
        var played = 0;
        for (var wait = 0; wait < 600 && await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.coup_move AS m JOIN game.coup_round AS r ON r.id = m.round_id WHERE r.table_id = {table} AND m.player_id = {machine.PlayerId}") < 2;)
        {
            var round = (await store.ReadTableAsync(table, Ct))!.Round!;
            var mine = round.SideOf(person.PlayerId)!.Value;
            if (round.ToMove != mine || (await store.ReadTableAsync(table, Ct))!.Table.Phase != CoUpPhase.Playing)
            {
                await Task.Delay(200, Ct);
                wait++;
                continue;
            }

            var move = Moves.Legal(round.Board(), mine)[0];
            var command = $"m-{++played}";
            await a.RequestAsync("client-down-chess-request", Request(person, command, new JsonObject { ["indexOld"] = move.From, ["indexNew"] = move.To }));
            await Next(m => m.Event == "state-updated" && m.Data["7993"]?["data"]?["commandId"]?.GetValue<string>() == command);
        }

        // Each of the bot's moves came after a person's pause, and was told to the person's socket.
        var spent = await host.Db.ScalarAsync<long>(
            $"SELECT min(m.spent_ms) FROM game.coup_move AS m JOIN game.coup_round AS r ON r.id = m.round_id WHERE r.table_id = {table} AND m.player_id = {machine.PlayerId}");
        Assert.InRange(spent, 800, 30_000);
        var botMove = await host.Db.ScalarAsync<int>(
            $"SELECT m.to_sq::int FROM game.coup_move AS m JOIN game.coup_round AS r ON r.id = m.round_id WHERE r.table_id = {table} AND m.player_id = {machine.PlayerId} ORDER BY m.ply LIMIT 1");
        Assert.Contains(heard, m => EventOf(m)?["cmd"]?.GetValue<int>() == 2 && EventOf(m)?["idn"]?.GetValue<string>().EndsWith($":{botMove}", StringComparison.Ordinal) == true);

        // The person gives up: the round is paid, the bot gains ten stakes less the rake, says no to the next and leaves the table.
        await a.RequestAsync("client-xin-thua-request", Request(person, "x", new JsonObject { ["gn"] = "x", ["tableId"] = tableId }));
        Assert.True(await Until($"SELECT count(*) = 1 FROM game.coup_round WHERE table_id = {table} AND status = 3"));
        Assert.Equal(Grant + (10 * Stake) - 2_000, await host.BalanceAsync(machine.PlayerId));
        Assert.Equal(Grant - (10 * Stake), await host.BalanceAsync(person.PlayerId));
        Assert.True(await Until($"SELECT count(*) = 0 FROM game.coup_seat WHERE player_id = {machine.PlayerId} AND left_at IS NULL"));

        // No board told to the person shows what a face-down piece is: a square no move of the round touched is 8 in every board — the scan
        // saw boards, and squares to look at.
        var touched = new HashSet<int>();
        await using (var moves = host.Db.Admin.CreateCommand(
            $"SELECT m.from_sq, m.to_sq FROM game.coup_move AS m JOIN game.coup_round AS r ON r.id = m.round_id WHERE r.table_id = {table}"))
        await using (var reader = await moves.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                touched.Add(reader.GetInt16(0));
                touched.Add(reader.GetInt16(1));
            }
        }

        var looked = 0;
        foreach (var bi in heard.SelectMany(Boards).Select(b => b.Bi))
        {
            foreach (var (code, square) in bi.Split('|').SelectMany(team => team.Split(';')).Select(Parse))
            {
                if (Squares.OriginKind(square) is { } kind && kind != PieceKind.General && !touched.Contains(square))
                {
                    Assert.Equal(Pieces.HiddenCode, code);
                    looked++;
                }
            }
        }

        Assert.True(looked > 20, $"{looked} face-down squares looked at");

        async Task<Cc30Message> Next(Func<Cc30Message, bool> match) =>
            await a.NextAsync(m =>
            {
                heard.Add(m);
                return match(m);
            }, Ct);

        async Task<bool> Until(string query)
        {
            for (var i = 0; i < 150; i++)
            {
                if (await host.Db.ScalarAsync<bool>(query))
                {
                    return true;
                }

                await Task.Delay(200, Ct);
            }

            return false;
        }
    }

    // The boards a message tells: each with the squares a piece has left by then (whatever stands there now moved).
    private static IEnumerable<(string Bi, HashSet<int> Moved)> Boards(Cc30Message message)
    {
        foreach (var node in message.Data.Select(p => p.Value).OfType<JsonObject>())
        {
            var data = node["data"] as JsonObject ?? node;
            if (data["cmd"]?["data"]?["bi"]?.GetValue<string>() is { } bi)
            {
                yield return (bi, [19, 64, 22]);
            }
        }
    }

    private static (int Code, int Square) Parse(string piece)
    {
        var parts = piece.Split(':');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    /// <summary>The event a private state carries (<c>cmd.data</c>), or null.</summary>
    private static JsonObject? EventOf(Cc30Message message) => message.Data["7993"]?["data"]?["cmd"]?["data"] as JsonObject;

    private static JsonObject Event(Cc30Message message) => EventOf(message) ?? throw new InvalidOperationException($"{message.Event} carries no event.");

    private static int Phase(JsonNode? table) =>
        table?["cs"]?.GetValue<string>() is { } cs ? int.Parse(cs.Split(':')[0], CultureInfo.InvariantCulture) : -1;

    private static JsonObject Request(SignedIn player, string commandId, JsonObject? data = null)
    {
        var request = data ?? new JsonObject();
        request["serviceId"] = "7993";
        request["token"] = player.Tokens.AccessToken;
        request["commandId"] = commandId;
        return request;
    }

    private async Task<CoUpHost> HostAsync(bool labClosed = false)
    {
        var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", Ct));
        return new CoUpHost(db, labClosed);
    }

    private sealed class CoUpHost : WebApplicationFactory<Program>
    {
        private readonly bool _labClosed;

        public CoUpHost(TestDatabase db, bool labClosed)
        {
            Db = db;
            _labClosed = labClosed;
            var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" })
                .Build());
            Identity = new PostgresIdentityService(
                db.App, db.Ledger, new PasswordHashing(), new SignInThrottle(TimeProvider.System), options,
                new Platform.Infrastructure.Cluster.PostgresClusterBus(db.App, TimeProvider.System, NullLogger<Platform.Infrastructure.Cluster.PostgresClusterBus>.Instance, TestMeterFactory.Shared),
                TimeProvider.System,
                NullLogger<PostgresIdentityService>.Instance);
        }

        public TestDatabase Db { get; }

        public PostgresIdentityService Identity { get; }

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Identity.SignUpAsync(new SignupRequest(username, "secret123", displayName, null, new ClientInfo("device-coup", 4, IPAddress.Loopback, "test-agent/1.0")), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        public Task<long> BalanceAsync(long playerId) => Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

        public async Task AsOwnerAsync(string statement)
        {
            await using var connection = await Db.Admin.OpenConnectionAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var command = new NpgsqlCommand(statement, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        public async Task<Cc30Client> ConnectAsync(string token)
        {
            var client = Server.CreateWebSocketClient();
            var query = $"?token={Uri.EscapeDataString(token)}&sv=v5&env=portal&games=all&ssid={Uri.EscapeDataString(token)}&EIO=3&transport=websocket&t=x";
            var socket = await client.ConnectAsync(new Uri(Server.BaseAddress, Cc30Hosting.SocketPath + query), Ct);
            var cc30 = new Cc30Client(socket);
            await cc30.OpenAsync();
            return cc30;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (_labClosed)
            {
                // The lab closed: the admin's levers play (Siêu cao thủ is handed the truth).
                builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
            }
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
