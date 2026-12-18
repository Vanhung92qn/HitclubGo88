using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// 2009's ten rooms (owner, 2026-12-18; docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1, §4.1) end to end: the four house rooms come first in
/// the client's own order — Long, Hổ, Sư, Phụng, the order it paints them in — then the six tables of nine seats; a table takes nine
/// players and asks ten times its stake, a house room asks nothing; Hổ, Sư and Phụng show each round's MD5 and, once the bowl is open,
/// what hashes to it, and Long none.
/// </summary>
public sealed partial class XocDiaSevenGatesGatewayTests
{
    /// <summary>The client's own banVipMinBet (GameConfigManager.ts:272, Hitclub :254): a "bàn chung" row above it shows the VIP mark.</summary>
    private const long ClientVipLeastStake = 4_000;

    [Fact]
    public async Task The_client_lists_long_ho_su_phung_first_then_the_six_tables_and_no_row_shows_a_jackpot()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("xdseven12", "xdsevenshw12");
        await using var client = await host.CardAsync(player);

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject()));
        var rows = (await client.NextAsync(TableWire.TableList))["rs"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(XocDiaSevenGatesWire.Rooms, rows.Count);
        foreach (var house in Enum.GetValues<XocDiaSevenGatesHouse>())
        {
            var row = rows[XocDiaSevenGatesWire.RoomOf(house)];
            Assert.Equal(
                ((long)ClientGid, Room(XocDiaSevenGatesWire.RoomOf(house)), XocDiaSevenGatesWire.HouseStake, 1_001L + (int)house, 0L, false),
                ((long)row["gid"]!, (long)row["rid"]!, (long)row["b"]!, (long)row["Mu"]!, (long)row["mM"]!, (bool)row["hpwd"]!));
        }

        // No jackpot yet: a row with jpa would show its money in "Tối thiểu" (TCX:49-52).
        Assert.All(rows, row => Assert.False(row.ContainsKey("jpa")));

        // No "bàn chung" row wakes the VIP mark: b above banVipMinBet turns on iconVip (TCX:94-100), a spine with no default animation
        // (IconBanCHoiXocdia.prefab: ANIMVIP only as its _animationName) that draws all its 53 slots, Long's floor among them, over the
        // row; the real site shows no VIP on its four. The portals' profile does not send banVipMinBet (its keys: GenerationBRestTests),
        // so the client's own 4,000 holds (GameConfigManager.ts:272; Hitclub :254).
        Assert.All(rows.Where(row => (long)row["Mu"]! >= 1_000), row => Assert.True((long)row["b"]! <= ClientVipLeastStake, $"{row}"));

        // As the client orders them (TableListRoomChongQuayNew.ts:177-193, V8's sort): the house rooms first, Long, Hổ, Sư, Phụng —
        // the client paints the first four "bàn chung" rows by their place (TCX:62-93) —, then the tables by stake. No empty row is
        // added while every table has a seat (TableListRoomChongQuayNew.ts:299-341).
        long[] expected = [Room(6), Room(7), Room(8), Room(9), Room(0), Room(1), Room(2), Room(3), Room(4), Room(5)];
        Assert.Equal(expected, ClientOrder(rows).Select(row => (long)row["rid"]!));
    }

    [Fact]
    public async Task A_table_seats_nine_and_asks_ten_times_its_stake_a_house_room_asks_nothing()
    {
        // 5,000 each: the table of 100 (least money 1,000) is covered, the table of 1,000 (10,000) is not.
        await using var host = await HostAsync(open: true, grant: 5_000);
        var seated = new List<IAsyncDisposable>();
        try
        {
            for (var i = 1; i <= 9; i++)
            {
                var player = await host.SignUpAsync($"xdnine{i:00}", $"xdnineshow{i}");
                var client = await host.CardAsync(player);
                seated.Add(client);
                var shown = await client.JoinAsync(Room(0));
                Assert.Equal(XocDiaSevenGatesWire.TableSeats, (long)shown["Mu"]!);
            }

            var tenth = await host.SignUpAsync("xdnine10", "xdnineshow10");
            await using var late = await host.CardAsync(tenth);

            // The tenth: the table is full.
            await late.SendAsync(ClientFrames.Join(Room(0)));
            var refused = await late.AnswerAsync(TableWire.JoinRoomResponse);
            Assert.Equal((false, TableWords.TableFull), ((bool)refused[1]!, (string)refused[4]!));

            // The table of 1,000 asks ten times its stake.
            await late.SendAsync(ClientFrames.Join(Room(1)));
            refused = await late.AnswerAsync(TableWire.JoinRoomResponse);
            Assert.Equal((false, TableWords.NeedsAtLeast(10_000, 1_000)), ((bool)refused[1]!, (string)refused[4]!));

            // A house room asks nothing: Long takes the player, the client's "bàn chung" with its thirteen chips.
            var longRoom = await late.JoinAsync(Room(XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Dragon)));
            Assert.Equal((1_001L, XocDiaSevenGatesWire.HouseStake), ((long)longRoom["Mu"]!, (long)longRoom["b"]!));
            Assert.Equal(XocDiaSevenGatesWire.HouseChips, longRoom["coins"]!.AsArray().Select(chip => (long)chip!));
        }
        finally
        {
            foreach (var client in seated)
            {
                await client.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task Ho_shows_each_rounds_md5_and_once_the_bowl_is_open_what_hashes_to_it_and_long_shows_none()
    {
        await using var host = await HostAsync(open: true);
        var tiger = Room(XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Tiger));
        var dragon = Room(XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Dragon));
        await using var a = await host.CardAsync(await host.SignUpAsync("xdmd5a", "xdmd5showa"));
        await using var b = await host.CardAsync(await host.SignUpAsync("xdmd5b", "xdmd5showb"));
        await using var c = await host.CardAsync(await host.SignUpAsync("xdmd5c", "xdmd5showc"));
        await using var d = await host.CardAsync(await host.SignUpAsync("xdmd5d", "xdmd5showd"));
        await using var e = await host.CardAsync(await host.SignUpAsync("xdmd5e", "xdmd5showe"));
        Assert.NotNull((await a.JoinAsync(tiger))["md5"]);
        Assert.Null((await b.JoinAsync(dragon))["md5"]);

        // 904 at Hổ: the round's MD5, the database's own; at Long, none.
        var started = await a.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        var md5 = (string)started["md5"]!;
        var roundId = await host.Db.ScalarAsync<long>(
            $"SELECT id FROM game.xocdia_round WHERE game_id = {XocDiaVariants.SevenGatesGameId} AND room = {XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Tiger)} AND md5 = '{md5}'");
        Assert.False((await b.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20))).ContainsKey("md5"));

        // A join while bets are taken: the MD5, never what hashes to it.
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        var whileBetting = await c.JoinAsync(tiger);
        Assert.Equal((long)XocDiaSevenGatesPhase.Betting, (long)whileBetting["gS"]!);
        Assert.Equal(md5, (string)whileBetting["md5"]!);
        Assert.Null(whileBetting["rs"]);

        // 907 at Hổ: what hashes to the MD5 shown — the coins and the key, the round's in the database —, its coins the result.
        var finish = await a.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(15));
        var reveal = (string)finish["rsmd5"]!;
        Assert.Equal(
            await host.Db.ScalarAsync<string>($"SELECT coin1 || '-' || coin2 || '-' || coin3 || '-' || coin4 || '|' || result_key FROM game.xocdia_round WHERE id = {roundId}"),
            reveal);
        Assert.Equal(md5, await host.Db.ScalarAsync<string>($"SELECT md5('{reveal}')"));
        Assert.Equal((long)finish["rt"]!, reveal[..7].Split('-').Sum(int.Parse));
        Assert.False((await b.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(15))).ContainsKey("rsmd5"));

        // A join while the bowl is open: the MD5 and what hashes to it at Hổ; neither at Long.
        var opened = await d.JoinAsync(tiger);
        Assert.Equal((md5, reveal, (long)finish["rt"]!), ((string)opened["md5"]!, (string)opened["rs"]!, (long)opened["rsB"]!));
        var openedLong = await e.JoinAsync(dragon);
        Assert.NotNull(openedLong["rsB"]);
        Assert.Null(openedLong["md5"]);
        Assert.Null(openedLong["rs"]);
    }

    /// <summary>
    /// The rows in the order the client lists them: TableListRoomChongQuayNew.ts:177-193, each sort as V8 runs it on a short array (a
    /// first run, reversed when it descends, then binary insertion: ArrayTimSort's CountAndMakeRun and BinaryInsertionSort) — the
    /// client's comparators are not all consistent, so the engine's way is the order.
    /// </summary>
    private static List<JsonObject> ClientOrder(IReadOnlyList<JsonObject> rows)
    {
        static long Of(JsonObject row, string name) => (long)row[name]!;
        static bool Password(JsonObject row) => (bool)row["hpwd"]!;
        var list = rows.ToList();
        V8Sort(list, (t, e) => Math.Sign(Of(t, "Mu") - Of(e, "Mu")));
        V8Sort(list, (t, e) => Math.Sign(Of(t, "b") - Of(e, "b")));
        V8Sort(list, (t, _) => !Password(t) ? -1 : 1);
        V8Sort(list, (t, _) => !Password(t) ? -1 : 1);
        // GAME.XOCDIA's own.
        V8Sort(list, (t, e) => Of(t, "Mu") >= 1_000 && Of(e, "Mu") >= 1_000
            ? Of(t, "b") == Of(e, "b") ? Math.Sign(Of(t, "Mu") - Of(e, "Mu")) : Math.Sign(Of(t, "b") - Of(e, "b"))
            : Of(t, "Mu") >= 1_000 ? -1 : 1);
        return list;
    }

    /// <summary>V8's Array.prototype.sort for fewer than 64 items (third_party/v8/builtins/array-sort.tq): one run, then binary insertion.</summary>
    private static void V8Sort(List<JsonObject> a, Comparison<JsonObject> compare)
    {
        var n = a.Count;
        if (n < 2)
        {
            return;
        }

        // CountAndMakeRun(0, n).
        var run = 2;
        var descending = compare(a[1], a[0]) < 0;
        var previous = a[1];
        for (var index = 2; index < n; index++)
        {
            var order = compare(a[index], previous);
            if (descending ? order >= 0 : order < 0)
            {
                break;
            }

            previous = a[index];
            run++;
        }

        if (descending)
        {
            a.Reverse(0, run);
        }

        // BinaryInsertionSort(0, run, n).
        for (var start = run; start < n; start++)
        {
            var pivot = a[start];
            int left = 0, right = start;
            while (left < right)
            {
                var middle = left + ((right - left) >> 1);
                if (compare(pivot, a[middle]) < 0)
                {
                    right = middle;
                }
                else
                {
                    left = middle + 1;
                }
            }

            a.RemoveAt(start);
            a.Insert(left, pivot);
        }
    }
}
