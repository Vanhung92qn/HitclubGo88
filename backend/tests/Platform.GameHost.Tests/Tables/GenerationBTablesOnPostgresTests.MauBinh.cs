using System.Net.WebSockets;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.MauBinh;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Protocol.MauBinh;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.MauBinh.MauBinhKit;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Mậu Binh on the generation-B wire (docs/cong/go88/HOP-DONG-MAU-BINH.md): the client's gid 4 is 2004 — rows, scoops and fouls priced by
/// its help image — on the real Hitclub host over PostgreSQL. From the lobby (311, 307, 300) to the 602 on the ledger: each seat dealt
/// its own thirteen and a seat not dealt in none; the page's 606 taken in silence, its "new arranging" (608) and its plugins 10 and 11
/// answered by nothing on a socket that stays open; a declaration refused with its words and, while the seat still arranges, its own 603
/// of arranging again (L-M1) — once it is done, the words alone —; a 602 whose every row has its cards and three <c>gr</c> arrays and no
/// <c>hsc</c>; every coin where it was, every <c>m</c> what the database holds. And a seat whose socket closed while arranging comes back
/// under gid 4 to its own rows and no other's.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    private const int MauBinhGid = 4;

    // A deal, each hand in wire order, rows split by "|": a dragon — a Mậu Binh, 50 chi from every seat —; two pairs, a pair of kings, a
    // queen; a pair of queens, a pair of nines, a jack — the second hand takes every row of the third: "Sập Hầm".
    private const string MauBinhDragon = "As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh";
    private const string MauBinhRows = "Ad Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c";
    private const string MauBinhBeaten = "Qc Qh 8s 6c 4d | Ah Kc 9s 9d 3c | Jh Th 5c";

    /// <summary>The highest stake whose four-seat hold (432 stakes) the signup grant covers: quick play's.</summary>
    private const long MauBinhStake = 20_000;

    /// <summary>
    /// Four players at a table of 2004: three say ready and are dealt, the fourth sits and watches. The first lays its rows out (606),
    /// sends a 608 and the two plugins of the page's "new arranging": nothing is told to anybody, and its socket still answers a 303. It
    /// declares its dragon: its code to it, the fact to the rest. The second declares rows that are no Mậu Binh: to it alone, the words
    /// and its 603 of arranging again; nothing written. It is done (603), declares again: the words alone. It arranges again (604), is
    /// done again; the third is done: the 602, settled on the ledger at 2004's prices.
    /// </summary>
    [Fact]
    public async Task A_round_of_mau_binh_2004_on_the_generation_b_wire_refuses_a_declaration_with_its_words_drops_the_new_arranging_and_settles_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.MauBinhDealing.Plan([.. Cards(MauBinhDragon), .. Cards(MauBinhRows), .. Cards(MauBinhBeaten)]);
        await host.ServeAsync(MauBinhVariants.ScaledScoopsGameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genbmb01", "genbmbshow1"), await host.SignUpAsync("genbmb02", "genbmbshow2"),
            await host.SignUpAsync("genbmb03", "genbmbshow3"), await host.SignUpAsync("genbmb04", "genbmbshow4"),
        };
        var (ca, _) = await host.CardAsync(players[0]);
        var (cb, _) = await host.CardAsync(players[1]);
        var (cc, _) = await host.CardAsync(players[2]);
        var (watcher, _) = await host.CardAsync(players[3]);
        RoomClient[] everybody = [ca, cb, cc, watcher];

        // 311 under gid 4: every stake of 2004 whose four-seat hold the grant covers — in the game's order.
        var game = host.Services.GetServices<ITableGame>().Single(table => table.GameId == MauBinhVariants.ScaledScoopsGameId);
        await ca.SendAsync(Lobby(TableFrames.GenerationBCreateTable, MauBinhGid));
        var stakes = (await ca.NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. game.Rules.Stakes.Where(stake => Grant >= game.ToSit(stake, 4))], stakes);
        Assert.Equal(MauBinhStake, stakes[^1]);

        // 307 without b or Mu (RC:157-176): the highest stake covered, at the one size — ri names gid 4, never 2004. Everybody joins it.
        await ca.SendAsync(Lobby(TableWire.QuickPlay, MauBinhGid));
        var ticket = (JsonObject)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)MauBinhGid, MauBinhStake, 4L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var pool = (long)ticket["rid"]!;
        var tableId = await JoinAsync(ca, pool);
        foreach (var other in new[] { cb, cc, watcher })
        {
            Assert.Equal(tableId, await JoinAsync(other, pool));
        }

        Assert.Equal((short)MauBinhVariants.ScaledScoopsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));

        // 300 once the seat book has all four: a row of every stake (Mậu Binh lists them all, TableListing.EveryStake), each under gid 4;
        // the pool they sit in counts four.
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL") == 4,
            "The seats' rows were never written.");
        await ca.SendAsync(Lobby(300, MauBinhGid));
        var listed = (await ca.NextAsync(300))["rs"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(game.Rules.Stakes.Length, listed.Count);
        Assert.All(listed, row => Assert.Equal((long)MauBinhGid, (long)row["gid"]!));
        Assert.Equal(4L, (long)Assert.Single(listed, row => (long)row["rid"]! == pool)["uC"]!);

        // The waiting table's 202: gS 1, the generation-B rows (As, pi, each its own face).
        var joined = Assert.Single(watcher.Of(TableWire.Snapshot));
        Assert.Equal(1L, (long)joined["gS"]!);
        Assert.All(joined["ps"]!.AsArray(), seat => Assert.Equal($$"""{"As":{},"pi":false,"a":"{{Face((string)seat!["uid"]!)}}"}""", Picked(seat.AsObject(), "As", "pi", "a")));

        // Three say ready: the countdown, 7 s; the fourth is not dealt in and is told the deal with no card.
        await host.PastQuietAsync();
        foreach (var seat in new[] { ca, cb, cc })
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, everybody);
        }

        Assert.Equal("""{"cmd":607,"T":7000}""", watcher.Of(MauBinhWire.Countdown)[0].ToJsonString());
        await UntilToldAsync(host, tableId, everybody, watcher, MauBinhWire.Deal);
        var round = await db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal((short)MauBinhVariants.ScaledScoopsGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_round WHERE id = {round}"));
        var dealtIn = $"""["{ca.Uid}","{cb.Uid}","{cc.Uid}"]""";
        Assert.Equal($$"""{"cmd":600,"cs":{{Shown(Codes(MauBinhDragon))}},"lpi":{{dealtIn}}}""", Assert.Single(ca.Of(MauBinhWire.Deal)).ToJsonString());
        Assert.Equal($$"""{"cmd":600,"cs":{{Shown(Codes(MauBinhRows))}},"lpi":{{dealtIn}}}""", Assert.Single(cb.Of(MauBinhWire.Deal)).ToJsonString());
        Assert.Equal($$"""{"cmd":600,"cs":{{Shown(Codes(MauBinhBeaten))}},"lpi":{{dealtIn}}}""", Assert.Single(cc.Of(MauBinhWire.Deal)).ToJsonString());
        Assert.Equal($$"""{"cmd":600,"cs":[],"lpi":{{dealtIn}}}""", Assert.Single(watcher.Of(MauBinhWire.Deal)).ToJsonString());

        // 606, the page's beat of its rows; 608, its "new arranging" (aCs, aiCs: -1 an empty slot); its plugins 10 (save the setting)
        // and 11 (ask for it): nothing told to anybody, nothing answered. Its socket still answers a 303.
        var told = FramesTold(everybody);
        await ca.SendAsync(ClientFrames.Room(tableId, MauBinhWire.Update, RowsBody(MauBinhDragon)));
        var hand = Codes(MauBinhDragon);
        await ca.SendAsync(ClientFrames.Room(tableId, 608, new JsonObject
        {
            ["aCs"] = Numbers([.. hand[..5], .. Enumerable.Repeat(-1, 8)]),
            ["aiCs"] = Numbers([.. Enumerable.Repeat(-1, 5), .. hand[5..]]),
        }));
        await ca.SendAsync([6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 10, ["nArr"] = true, ["fINArr"] = false, ["fPNArr"] = true, ["gid"] = MauBinhGid }]);
        await ca.SendAsync([6, TableWire.Zone, "channelPlugin", new JsonObject { ["cmd"] = 11, ["gid"] = MauBinhGid }]);
        await host.SettleAsync(tableId, everybody);
        Assert.Equal(told, FramesTold(everybody));
        await ca.SendAsync(Lobby(303, MauBinhGid));
        Assert.Equal("""{"cmd":303,"us":[]}""", (await ca.NextAsync(303)).ToJsonString());
        Assert.Equal(WebSocketState.Open, ca.Socket.State);
        Assert.Empty(ca.Of(10));
        Assert.Empty(ca.Of(11));

        // The dragon declared: its code to the declarer, the fact to everybody else — the watcher too.
        await SayMauBinhAsync(host, tableId, everybody, ca, MauBinhWire.Declare, MauBinhDragon);
        Assert.Equal($$"""{"cmd":603,"uid":"{{ca.Uid}}","iar":true,"r":10}""", Assert.Single(ca.Of(MauBinhWire.Arranged)).ToJsonString());
        Assert.All(new[] { cb, cc, watcher }, other => Assert.Equal($$"""{"cmd":603,"uid":"{{ca.Uid}}","iar":true}""", Assert.Single(other.Of(MauBinhWire.Arranged)).ToJsonString()));

        // Rows that are no Mậu Binh, declared while the seat arranges: to it alone, the words, then its own 603 of arranging again.
        var written = await LedgerRowsAsync(db);
        told = FramesTold(everybody);
        await SayMauBinhAsync(host, tableId, everybody, cb, MauBinhWire.Declare, MauBinhRows);
        Assert.Equal([RefusedWords, $$"""[5,{"cmd":603,"uid":"{{cb.Uid}}","iar":false}]"""], Since(cb, told[1]));
        Assert.Equal([told[0], told[2], told[3]], FramesTold([ca, cc, watcher]));
        Assert.Equal(written, await LedgerRowsAsync(db));
        Assert.Equal((short)CardRoundStatus.Playing, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));

        // Done, then a declaration once done: the words alone — its page must not open rows the round holds as laid out.
        await SayMauBinhAsync(host, tableId, everybody, cb, MauBinhWire.Arranged, MauBinhRows);
        Assert.All(new[] { ca, cc, watcher }, other => Assert.Equal($$"""{"cmd":603,"uid":"{{cb.Uid}}","iar":true}""", other.Of(MauBinhWire.Arranged)[^1].ToJsonString()));
        told = FramesTold(everybody);
        await SayMauBinhAsync(host, tableId, everybody, cb, MauBinhWire.Declare, MauBinhRows);
        Assert.Equal([RefusedWords], Since(cb, told[1]));
        Assert.Equal([told[0], told[2], told[3]], FramesTold([ca, cc, watcher]));

        // Arranging again, done again; the third done: the round's end.
        await SayMauBinhAsync(host, tableId, everybody, cb, MauBinhWire.Rearrange);
        Assert.All(everybody, socket => Assert.Equal($$"""{"cmd":603,"uid":"{{cb.Uid}}","iar":false}""", socket.Of(MauBinhWire.Arranged)[^1].ToJsonString()));
        await SayMauBinhAsync(host, tableId, everybody, cb, MauBinhWire.Arranged, MauBinhRows);
        await SayMauBinhAsync(host, tableId, everybody, cc, MauBinhWire.Arranged, MauBinhBeaten);
        await UntilToldAsync(host, tableId, everybody, watcher, MauBinhWire.Finish);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));

        // Every seat — the watcher too — reads the same 602: a row of each seat dealt in, its cards and three gr arrays, the dragon's too
        // (rr 10); no row has hsc, dn or nbSCs. 2004's prices at 20,000 a chi: the dragon 50 from each, the second hand's three rows and as
        // much again for "Sập Hầm" from the third; 2 % off what a seat wins.
        var result = Assert.Single(ca.Of(MauBinhWire.Finish));
        Assert.All(everybody, socket => Assert.Equal(result.ToJsonString(), Assert.Single(socket.Of(MauBinhWire.Finish)).ToJsonString()));
        Assert.Equal((true, true, true, false), ((bool)result["hb"]!, (bool)result["hsc"]!, (bool)result["hsh"]!, (bool)result["hsl"]!));
        var rows = result["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal([ca.Uid, cb.Uid, cc.Uid], rows.Select(row => (string)row["uid"]!));
        Assert.Equal([Shown(Codes(MauBinhDragon)), Shown(Codes(MauBinhRows)), Shown(Codes(MauBinhBeaten))], rows.Select(row => row["cs"]!.ToJsonString()));
        Assert.All(rows, row =>
        {
            Assert.Equal(3, row["gr"]!.AsArray().Count);
            Assert.All(row["gr"]!.AsArray(), cells => Assert.Equal(2, cells!.AsArray().Count));
            Assert.False(row.ContainsKey("hsc") || row.ContainsKey("dn") || row.ContainsKey("nbSCs"), row.ToJsonString());
        });
        Assert.Equal(new long?[] { 10, null, null }, rows.Select(row => (long?)row["rr"]));
        Assert.Equal([100L, -44L, -56L], rows.Select(row => (long)row["tp"]!));
        Assert.Equal([1_960_000L, -880_000L, -1_120_000L], rows.Select(row => (long)row["mX"]!));
        for (var i = 0; i < rows.Count; i++)
        {
            Assert.Equal((await host.MoneyAsync(players[i])).Main, (long)rows[i]["m"]!);
        }

        Assert.Equal(Grant, (await host.MoneyAsync(players[3])).Main);
        Assert.Equal(coins, await CoinsAsync(db));

        // No socket read a card it had no right to before the 602: each dealt seat its own thirteen alone, the watcher none.
        SawOnlyItsOwnCards(ca, Codes(MauBinhDragon));
        SawOnlyItsOwnCards(cb, Codes(MauBinhRows));
        SawOnlyItsOwnCards(cc, Codes(MauBinhBeaten));
        SawOnlyItsOwnCards(watcher, []);
        Assert.Empty(host.Logs.Errors);
        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);
    }

    /// <summary>
    /// Two seats of 2004 dealt; the second lays its rows out (606) and its socket closes. It logs in again: cmd 100 sends it back under
    /// gid 4 (<c>lr</c>), its join is answered with the 202 of a resume — <c>gS</c> 4, <c>re: true</c>, its rows as last laid out on its own
    /// row and no card on the other's, nothing of the page's "new arranging" —, and it plays on to the 602 on the new socket.
    /// </summary>
    [Fact]
    public async Task A_seat_of_mau_binh_2004_whose_socket_closed_while_arranging_is_sent_back_under_gid_4_and_resumes_its_own_rows_and_no_other()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.MauBinhDealing.Plan([.. Cards(MauBinhDragon), .. Cards(MauBinhRows)]);
        await host.ServeAsync(MauBinhVariants.ScaledScoopsGameId);
        var coins = await CoinsAsync(db);
        var players = new[] { await host.SignUpAsync("genbmb11", "genbmbshow11"), await host.SignUpAsync("genbmb12", "genbmbshow12") };
        var (ca, _) = await host.CardAsync(players[0]);
        var (cb, _) = await host.CardAsync(players[1]);
        RoomClient[] seats = [ca, cb];
        await ca.SendAsync(Lobby(TableWire.QuickPlay, MauBinhGid));
        var pool = (long)(await ca.NextAsync(TableWire.QuickPlay))["ri"]!["rid"]!;
        var tableId = await JoinAsync(ca, pool);
        Assert.Equal(tableId, await JoinAsync(cb, pool));
        await host.PastQuietAsync();
        foreach (var seat in seats)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        await UntilToldAsync(host, tableId, seats, cb, MauBinhWire.Deal);

        // Its rows as the page last laid them out: the two aces of its back row swapped.
        var laid = Codes(MauBinhRows);
        (laid[0], laid[1]) = (laid[1], laid[0]);
        await cb.SendAsync(ClientFrames.Room(tableId, MauBinhWire.Update, new JsonObject { ["cs"] = Numbers(laid) }));
        await host.SettleAsync(tableId, seats);
        cb.Dispose();

        var (back, info) = await host.CardAsync(players[1]);
        Assert.Equal($$"""{"gid":{{MauBinhGid}},"rid":{{tableId}},"pwd":""}""", info["lr"]!.ToJsonString());
        await back.SendAsync([3, TableWire.Zone, tableId, "", true]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await back.NextAsync()).ToJsonString());
        var resume = await back.NextAsync(TableWire.Snapshot);
        Assert.Equal(("true", 4L), (resume["re"]!.ToJsonString(), (long)resume["gS"]!));
        var rows = resume["ps"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => (string)row["uid"]!);
        Assert.Equal($$"""{"As":{},"pi":true,"pS":2,"a":"{{Face(back.Uid)}}","cs":{{Shown(laid)}}}""", Picked(rows[back.Uid], "As", "pi", "pS", "a", "cs"));
        Assert.Equal($$"""{"As":{},"pi":true,"pS":2,"a":"{{Face(ca.Uid)}}","cs":null}""", Picked(rows[ca.Uid], "As", "pi", "pS", "a", "cs"));
        var keys = FrameAssert.Keys(resume);
        Assert.Contains("ps.uid", keys);
        Assert.DoesNotContain(keys, key => key is "nArr" or "fPNArr" or "ps.aCs" or "ps.aiCs");
        await back.FlushAsync();
        SawOnlyItsOwnCards(back, Codes(MauBinhRows));

        // And plays on, on the new socket, past the quiet that follows the 202 of a join: done; the dragon declared — the round's end.
        RoomClient[] now = [ca, back];
        await host.PastQuietAsync();
        await SayMauBinhAsync(host, tableId, now, back, MauBinhWire.Arranged, MauBinhRows);
        await SayMauBinhAsync(host, tableId, now, ca, MauBinhWire.Declare, MauBinhDragon);
        await UntilToldAsync(host, tableId, now, back, MauBinhWire.Finish);
        var result = Assert.Single(back.Of(MauBinhWire.Finish));
        Assert.Equal(result.ToJsonString(), Assert.Single(ca.Of(MauBinhWire.Finish)).ToJsonString());
        Assert.Equal([980_000L, -1_000_000L], result["ps"]!.AsArray().Select(row => (long)row!["mX"]!));
        Assert.Equal(
            [(await host.MoneyAsync(players[0])).Main, (await host.MoneyAsync(players[1])).Main],
            result["ps"]!.AsArray().Select(row => (long)row!["m"]!));
        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>The generation-B refusal of a declaration, as its page decodes the wire's bytes (the JSON codec writes its letters as escapes).</summary>
    private static readonly string RefusedWords = """[5,{"cmd":1,"c":600,"mgs":"Báo Binh không thành công!"}]""";

    private static readonly JsonSerializerOptions Unescaped = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A room command of the seat — with its rows, wire order, when given — then everything it set off.</summary>
    private static async Task SayMauBinhAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, long command, string? rows = null)
    {
        await seat.SendAsync(ClientFrames.Room(tableId, command, rows is null ? null : RowsBody(rows)));
        await host.SettleAsync(tableId, everybody);
    }

    private static JsonObject RowsBody(string rows) => new() { ["cs"] = Numbers(Codes(rows)) };

    private static JsonArray Numbers(IEnumerable<int> codes) => [.. codes.Select(code => (JsonNode)(long)code)];

    /// <summary>How many frames each socket has read, the pongs of its beats left out (<c>[6, …]</c>: answered on the socket's own loop).</summary>
    private static List<int> FramesTold(RoomClient[] sockets) =>
        [.. sockets.Select(socket => socket.Seen.Count(frame => !(FrameValues.TryInteger(frame[0], out var type) && type == 6)))];

    /// <summary>The frames <paramref name="socket"/> has read after its first <paramref name="told"/> (pongs left out), as its page decodes them.</summary>
    private static List<string> Since(RoomClient socket, int told) =>
        [.. socket.Seen.Where(frame => !(FrameValues.TryInteger(frame[0], out var type) && type == 6)).Skip(told)
            .Select(frame => JsonNode.Parse(frame.ToJsonString())!.ToJsonString(Unescaped))];

    /// <summary>
    /// Every frame <paramref name="socket"/> read before the 602 carries no card but its own (<paramref name="own"/>): in a 600, in its row of
    /// a 202. A socket with no hand of its own reads only empty <c>cs</c>. It saw data: a frame with a <c>cs</c> at least.
    /// </summary>
    private static void SawOnlyItsOwnCards(RoomClient socket, int[] own)
    {
        var mine = own.ToHashSet();
        var holders = 0;
        foreach (var frame in socket.Seen.TakeWhile(frame => RoomClient.CommandOf(frame) != MauBinhWire.Finish))
        {
            foreach (var holder in Holders(frame))
            {
                holders++;
                Assert.All(holder["cs"]!.AsArray(), code => Assert.Contains((int)(long)code!, mine));
            }
        }

        Assert.True(holders > 0, $"{socket.Uid} read no frame with a cs: {socket.Trail}");
    }
}
