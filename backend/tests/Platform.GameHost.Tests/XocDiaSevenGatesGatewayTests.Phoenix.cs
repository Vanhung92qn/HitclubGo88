using System.Globalization;
using System.Text.Json.Nodes;
using Games.XocDia;
using Npgsql;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// "Hũ Phụng" end to end (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; the lead 2026-12-18), its switch on as compose turns it on: the
/// Phoenix room's 202 shows the meter (<c>iJPG</c>, <c>jpa</c>) and its slot's cells only with the bowl open; every 907 there shows the
/// four cells — <c>jPRId</c> −1 when nothing popped —, the meter moves by a 917 after it, never before; an operator's ask on gate 7 pops on
/// the gate of the bowl as it ends, the player standing there paid the whole pot in its 907 and its wallet; 916 lists the pop; the lobby's
/// row shows the meter; the room's next round opens 9.5 s later. Long, its neighbour, shows none of it.
/// </summary>
public sealed partial class XocDiaSevenGatesGatewayTests
{
    private const long PhoenixSeed = 50_000_000;

    // How far the two clocks may drift apart between one reading of them and the round's opening (the pause's check below).
    private const double DriftSlack = 0.25;

    private static readonly string[] SlotKeys = ["\"jSRs\"", "\"jPRId\"", "\"iJP\""];

    [Fact]
    public async Task Phung_shows_its_meter_its_cells_once_the_bowl_is_open_and_an_ask_pops_on_the_bowl_s_gate_told_in_907_then_917_and_916()
    {
        await using var host = await HostAsync(open: true, jackpot: true);
        var phoenix = Room(XocDiaSevenGatesJackpotRoom.Room);
        var dragon = Room(XocDiaSevenGatesWire.RoomOf(XocDiaSevenGatesHouse.Dragon));
        var player = await host.SignUpAsync("xdphoenixa", "xdphoenixshow");
        await using var a = await host.CardAsync(player);
        await using var b = await host.CardAsync(await host.SignUpAsync("xdphoenixb", "xdphoenixshb"));
        await using var c = await host.CardAsync(await host.SignUpAsync("xdphoenixc", "xdphoenixshc"));
        await using var d = await host.CardAsync(await host.SignUpAsync("xdphoenixd", "xdphoenixshd"));
        await using var e = await host.CardAsync(await host.SignUpAsync("xdphoenixe", "xdphoenixshe"));
        var coins = await CoinsAsync(host.Db);

        // The meter at Phụng, the seed — and nothing of a jackpot at Long.
        var joined = await a.JoinAsync(phoenix);
        Assert.Equal((true, PhoenixSeed), ((bool)joined["iJPG"]!, (long)joined["jpa"]!));
        var longJoined = await b.JoinAsync(dragon);
        Assert.False(longJoined.ContainsKey("iJPG") || longJoined.ContainsKey("jpa") || longJoined.ContainsKey("jSRs"), longJoined.ToJsonString());

        // A round nobody bets on: its 907 shows four cells that cannot pop — nobody stands on its gate — and jPRId −1; 917 after it.
        var mark = a.Count;
        var plain = await a.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(20));
        AssertToldNothingBefore907(a.Frames(mark));
        var plainCells = plain["jSRs"]!.AsArray().Select(cell => (int)cell!).ToList();
        Assert.Equal(4, plainCells.Count);
        Assert.True(plainCells.Count(cell => cell == (int)(long)plain["rt"]!) < 3, plain.ToJsonString());
        Assert.Equal(-1L, (long)plain["jPRId"]!);
        Assert.False(plain.ContainsKey("iJP"));
        Assert.Equal(PhoenixSeed, (long)(await a.NextAsync(XocDiaSevenGatesWire.JackpotUpdated))["jpa"]!);

        // The next round: a's chip on 4 Trắng, an operator's ask on the bowl's gate, then the admin's set-cầu of four white.
        await a.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        mark = a.Count;
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await a.SendAsync(ClientFrames.Room(phoenix, XocDiaSevenGatesWire.SelfBet, new JsonObject { ["eid"] = 4, ["v"] = 1_000 }));
        Assert.Equal(1_000L, (long)(await a.NextAsync(XocDiaSevenGatesWire.SelfBet))["b"]!);
        var asked = await AskPhoenixAsync(host.Db);
        Assert.False(asked.ContainsKey("refused"), asked.ToJsonString());
        await SetCoinsAsync(host.Db, XocDiaSevenGatesJackpotRoom.Room, 1, 1, 1, 1);

        // A join while bets are taken: the meter, never the cells.
        var whileBetting = await d.JoinAsync(phoenix);
        Assert.Equal((long)XocDiaSevenGatesPhase.Betting, (long)whileBetting["gS"]!);
        Assert.Equal((true, PhoenixSeed), ((bool)whileBetting["iJPG"]!, (long)whileBetting["jpa"]!));
        Assert.Null(whileBetting["jSRs"]);

        // 907: four white, the cells show four white three or four times, the pop lit on 4 Trắng; a's share — the whole pot, the seed and
        // 50 ten-thousandths of its 1,000 — in its row, added to its gold. Nothing of it before the 907; the meter back to the seed after.
        var popped = await a.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(15));
        var aheadAtPop = await HostAheadAsync(host.Db);
        AssertToldNothingBefore907(a.Frames(mark));
        const long Pot = PhoenixSeed + 5;
        Assert.Equal(4L, (long)popped["rt"]!);
        var cells = popped["jSRs"]!.AsArray().Select(cell => (int)cell!).ToList();
        Assert.True(cells.Count(cell => cell == 4) >= 3, popped.ToJsonString());
        Assert.Equal((4L, true), ((long)popped["jPRId"]!, (bool)popped["iJP"]!));
        var row = popped["ps"]!.AsArray().Single(payee => (string)payee!["uid"]! == Uid(player))!;
        Assert.Equal((Grant - 1_000 + 15_840 + Pot, 15_840L, Pot), ((long)row["m"]!, (long)row["wm"]!, (long)row["jpa"]!));
        Assert.Equal(PhoenixSeed, (long)(await a.NextAsync(XocDiaSevenGatesWire.JackpotUpdated))["jpa"]!);

        // A join while the bowl is open: the round's cells, the meter as told.
        var opened = await e.JoinAsync(phoenix);
        Assert.Equal((4L, PhoenixSeed), ((long)opened["rsB"]!, (long)opened["jpa"]!));
        Assert.Equal(cells, opened["jSRs"]!.AsArray().Select(cell => (int)cell!));

        // 916: the pop — its round, its gate, its amount, its time, a's share by its name.
        await a.SendAsync(ClientFrames.Room(phoenix, XocDiaSevenGatesWire.JackpotHistory, new JsonObject()));
        var pops = (await a.NextAsync(XocDiaSevenGatesWire.JackpotHistory))["jpl"]!.AsArray();
        var pop = Assert.Single(pops)!;
        var gn = long.Parse(((string)pop["jpName"]!)[1..], CultureInfo.InvariantCulture);
        Assert.Equal((4L, Pot), ((long)pop["eid"]!, (long)pop["jpa"]!));
        Assert.True(DateTime.TryParseExact((string)pop["tfeg"]!, XocDiaSevenGatesWire.PopTimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
        Assert.Equal("""[{"dn":"xdphoenixshow","jpa":50000005}]""", pop["ps"]!.ToJsonString());

        // The lobby's Phụng row shows the meter as told; no other row a jackpot.
        await c.SendAsync(Lobby(TableWire.TableList, new JsonObject()));
        var rows = (await c.NextAsync(TableWire.TableList))["rs"]!.AsArray().Select(listed => listed!.AsObject()).ToList();
        Assert.Equal(PhoenixSeed, (long)rows.Single(listed => (long)listed["rid"]! == phoenix)["jpa"]!);
        Assert.All(rows.Where(listed => (long)listed["rid"]! != phoenix), listed => Assert.False(listed.ContainsKey("jpa")));

        // The database: the ask popped on 4 Trắng, a's wallet paid to the coin, no coin made or lost, the ledger reconciled.
        Assert.Equal(
            $"2:1:4:{Pot}",
            await host.Db.ScalarAsync<string>($"SELECT format('%s:%s:%s:%s', status, origin, gate, amount) FROM game.jackpot_pop WHERE id = {(long)asked["id"]!}"));
        Assert.Equal(gn, await host.Db.ScalarAsync<long>($"SELECT gn FROM game.jackpot_pop WHERE id = {(long)asked["id"]!}"));
        Assert.Equal(Grant - 1_000 + 15_840 + Pot, await host.BalanceAsync(player.PlayerId));
        Assert.Equal(coins, await CoinsAsync(host.Db));
        await LedgerProbe.AssertReconciledAsync(host.Db, (await LedgerProbe.SnapshotAsync(host.Db, Ct)).Transactions, Ct);

        // The next round opens 9.5 s after the popped one ends — the client plays the pop —; the plain one's next, at once. The host waits
        // by its own clock, the database stamps the opening by its own: one kernel's clock on the server, but on Docker Desktop under a
        // full run the container's clock was read up to 1.2 s behind the host's. So the pause is read on the host's clock: the database's
        // gap plus how far the host's clock stood ahead, read once after the pop's 907 and once after the opening, the larger.
        await a.NextAsync(XocDiaSevenGatesWire.StartGame, within: TimeSpan.FromSeconds(20));
        var ahead = Math.Max(0, Math.Max(aheadAtPop, await HostAheadAsync(host.Db)));
        var (popGap, plainGap) = (await GapAfterAsync(host.Db, gn), await GapAfterAsync(host.Db, gn - 1));
        Assert.True(
            popGap + ahead + DriftSlack >= XocDiaSevenGatesJackpot.PopPause.TotalSeconds,
            $"The round after a pop opened {popGap:0.000} s after it ended on the database's clock, the host's {ahead:0.000} s ahead, before its "
            + $"pause; rounds: {await RoundTimesAsync(host.Db, gn)}");
        Assert.True(plainGap < 2, $"The round after a plain round waited {plainGap:0.000} s.");

        // Long: none of it.
        await b.NextAsync(XocDiaSevenGatesWire.FinishGame, within: TimeSpan.FromSeconds(15));
        Assert.All(b.Frames(), frame =>
        {
            Assert.DoesNotContain("\"jpa\"", frame, StringComparison.Ordinal);
            Assert.DoesNotContain("\"iJPG\"", frame, StringComparison.Ordinal);
            Assert.DoesNotContain("\"jSRs\"", frame, StringComparison.Ordinal);
            Assert.DoesNotContain("\"cmd\":917", frame, StringComparison.Ordinal);
        });
    }

    // Every frame read up to a round's 907 — the last of them —: none shows a cell, a pop or a meter's move before it.
    private static void AssertToldNothingBefore907(IReadOnlyList<string> frames)
    {
        Assert.Contains("\"cmd\":907", frames[^1], StringComparison.Ordinal);
        Assert.All(frames.Take(frames.Count - 1), frame =>
        {
            Assert.DoesNotContain("\"cmd\":917", frame, StringComparison.Ordinal);
            foreach (var key in SlotKeys)
            {
                Assert.DoesNotContain(key, frame, StringComparison.Ordinal);
            }
        });
    }

    // The operator's ask of the Phoenix room's round taking bets, on gate 7, as the backoffice asks it (V803).
    private static async Task<JsonObject> AskPhoenixAsync(TestDatabase db)
    {
        await using var office = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var ask = office.CreateCommand(
            $"SELECT game.admin_ask_xocdia_seven_gates_jackpot({XocDiaSevenGatesJackpotRoom.GameId}::smallint, {XocDiaSevenGatesJackpotRoom.Room}::smallint, "
            + $"{XocDiaSevenGatesJackpotRoom.BowlGate}::smallint, 'admin:tests', NULL)::text");
        return JsonNode.Parse((string)(await ask.ExecuteScalarAsync(Ct))!)!.AsObject();
    }

    // Seconds from the end of the Phoenix room's round gn to the opening of the next.
    private static Task<double> GapAfterAsync(TestDatabase db, long gn) =>
        db.ScalarAsync<double>(
            $"SELECT extract(epoch FROM n.opens_at - p.ends_at)::float8 FROM game.xocdia_round AS p JOIN game.xocdia_round AS n "
            + $"ON n.game_id = p.game_id AND n.room = p.room AND n.gn = p.gn + 1 "
            + $"WHERE p.game_id = {XocDiaVariants.SevenGatesGameId} AND p.room = {XocDiaSevenGatesJackpotRoom.Room} AND p.gn = {gn}");

    // At most how many seconds the host's clock — the test's — stands ahead of the database's: the host's read after the database's, so
    // the query's own time counts in.
    private static async Task<double> HostAheadAsync(TestDatabase db)
    {
        var database = await db.ScalarAsync<double>("SELECT extract(epoch FROM clock_timestamp())::float8");
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - database;
    }

    // The Phoenix room's rounds from gn − 1 on: each one's number, status, opening, closing, settling and end, for a failure's message.
    private static Task<string> RoundTimesAsync(TestDatabase db, long gn) =>
        db.ScalarAsync<string>(
            $"SELECT string_agg(format('#%s s%s opens %s closed %s settled %s ends %s slot %s', gn, status, opens_at, closed_at, settled_at, ends_at, "
            + $"concat_ws(',', slot1, slot2, slot3, slot4)), '; ' ORDER BY gn) FROM game.xocdia_round "
            + $"WHERE game_id = {XocDiaVariants.SevenGatesGameId} AND room = {XocDiaSevenGatesJackpotRoom.Room} AND gn >= {gn - 1}");
}
