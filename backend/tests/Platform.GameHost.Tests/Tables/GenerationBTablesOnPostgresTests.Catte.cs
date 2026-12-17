using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Identity;
using Platform.GameHost.Games.Catte;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Catte;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Catte.CatteCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Catte on the generation-B wire (docs/cong/go88/HOP-DONG-CATTE.md §16 C6): the client's gid 18 is 603, on the real Hitclub host over
/// PostgreSQL, a hold per round of twelve stakes. Three rounds at one table of two, each priced as §4.7 prices it and settled on the
/// ledger: a round played to round 6, a round won when the other seat is shut out with two aces in hand, an instant win. Every coin
/// where it was, every 1801 row what the database holds, and the card tables' reconciliation clean after each — the check set this
/// game's rounds are read by (contract §17 Q10: no set of its own).
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    /// <summary>A table of two at this stake: twelve stakes a seat held, three rounds within the grant whoever loses.</summary>
    private const long CatteStake = 100_000;

    // Round 1. The owner leads K♠, the guest takes it with A♠; the guest leads 10♥, the owner takes it with J♥; the owner's clock runs
    // out as it leads round 3 — the machine leads its lowest card face up, 9♣ — and the guest takes it with Q♣; the guest leads 8♠, the
    // owner takes it with Q♠. Two tricks each. Round 5: the owner leads 10♦, the guest shows 9♥ — no diamond: the owner wins it, and
    // shows its last card first, A♣; the guest's last, 2♣, is lower. The guest pays 6 − 2 tricks: 4 stakes.
    private static readonly string[] CatteShowdownHands = ["Ks Jh 9c Qs 10d Ac", "As 10h Qc 8s 9h 2c"];

    // Round 2, led by the last winner, the owner: spades from K♠ down, the guest lays a club face down under each — no trick after round
    // 4, shut out with A♦ A♥ in hand: 8 stakes and 2 for each ace, 12.
    private static readonly string[] CatteShutOutHands = ["Ks Qs Js 10s 9h 8h", "2c 3c 4c 5c Ad Ah"];

    // Round 3: four sevens in the guest's hand — an instant win, 12 stakes.
    private static readonly string[] CatteInstantHands = ["As Ks Qh Jd 9c 8c", "7s 7c 7d 7h 2s 3c"];

    /// <summary>
    /// Two players at a table of two at 100,000 from the generation-B lobby — 311 lists every stake whose twelve-stake hold the grant
    /// covers, <c>ri</c> names gid 18 and the row 603 —, three rounds. Round 1 is played to round 6; on the way the guest's socket
    /// closes and it comes back to a 202 with <c>re</c> that shows its own five cards on its row and no other's, the cards played as
    /// its page shows them and the seat to play; the owner's turn is played by the machine. Round 2 ends when the guest is shut out;
    /// its cards face down reach its own socket alone. Round 3 is an instant win: no 1800. Each round settled on the ledger as the
    /// rules price it, the rake 2 % of what the winner collects; the reconciliation clean after each.
    /// </summary>
    [Fact]
    public async Task Three_rounds_of_catte_from_the_generation_b_lobby_settle_on_the_ledger_as_the_rules_price_them_and_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.CatteDealing.Plan(CatteShowdownHands, leader: 0);
        await host.ServeAsync(CatteWire.CanonicalGameId);
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbcatte01", "genbcatteshow1"), await host.SignUpAsync("genbcatte02", "genbcatteshow2"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);

        // 311 under gid 18: every stake of 603 whose hold — twelve stakes, at either size — the grant covers.
        var catte = host.Services.GetServices<ITableGame>().Single(game => game.GameId == CatteWire.CanonicalGameId);
        await owner.SendAsync(Lobby(TableFrames.GenerationBCreateTable, CatteWire.GameId));
        var stakes = (await owner.NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. catte.Rules.Stakes.Where(stake => Grant >= catte.ToSit(stake, 2))], stakes);
        Assert.Equal((12 * 500_000L, 500_000L), (catte.ToSit(500_000, 2), stakes[^1]));
        var tableId = await CatteTableAsync(host, owner, guest);

        // Round 1, to round 6.
        RoomClient[] seats = [owner, guest];
        var round = await DealCatteAsync(host, tableId, seats, dealt: true);
        Assert.Equal(S("Ks Jh 9c Qs 10d Ac"), CatteHand(owner.Of(CatteWire.Deal)[^1]));
        Assert.Equal(S("As 10h Qc 8s 9h 2c"), CatteHand(guest.Of(CatteWire.Deal)[^1]));
        await CatteAsync(host, tableId, seats, owner, CatteWire.PlayUp, "Ks");
        await CatteAsync(host, tableId, seats, guest, CatteWire.PlayUp, "As");

        // The guest's page loses its socket and comes back: its own five cards on its own row, A♠ still face up, K♠ beaten (-1), its turn.
        guest.Dispose();
        var (back, info) = await host.CardAsync(second);
        Assert.Equal($$"""{"gid":{{CatteWire.GameId}},"rid":{{tableId}},"pwd":""}""", info["lr"]!.ToJsonString());
        await back.SendAsync([3, TableWire.Zone, tableId, "", true]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await back.NextAsync()).ToJsonString());
        var resume = await back.NextAsync(TableWire.Snapshot);
        Assert.Equal(("true", 4L, CatteWire.ShowdownResultMilliseconds), (resume["re"]!.ToJsonString(), (long)resume["gS"]!, (long)resume["tfegTb"]!));
        var rows = resume["ps"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => (string)row["uid"]!);
        Assert.Equal(
            $$"""{"pi":true,"dCs":[{{C("As").Code}}],"iTn":true,"cs":[{{string.Join(',', S("10h Qc 8s 9h 2c").Select(card => card.Code))}}]}""",
            Picked(rows[Uid(second.PlayerId)], "pi", "dCs", "iTn", "cs"));
        Assert.Equal("""{"pi":true,"dCs":[-1]}""", Picked(rows[Uid(first.PlayerId)], "pi", "dCs", "iTn", "cs").Replace(",\"iTn\":null,\"cs\":null", "", StringComparison.Ordinal));
        Assert.InRange((long)resume["rmT"]!, 1, CatteWire.TurnBarMilliseconds);
        await host.PastQuietAsync();
        seats = [owner, back];

        await CatteAsync(host, tableId, seats, back, CatteWire.PlayUp, "10h");
        await CatteAsync(host, tableId, seats, owner, CatteWire.PlayUp, "Jh");

        // The owner leads round 3 and its clock runs out: the machine leads its lowest card face up, 9♣ (§4.8).
        await CattePassAsync(host, CatteClock.Turn + TimeSpan.FromSeconds(1), seats);
        await host.SettleAsync(tableId, seats);
        Assert.Equal(
            $$"""{"uid":"{{Uid(first.PlayerId)}}","r":3,"c":{{C("9c").Code}}}""",
            back.Of(CatteWire.Turn)[^1]["fP"]!.ToJsonString());
        await CatteAsync(host, tableId, seats, back, CatteWire.PlayUp, "Qc");
        await CatteAsync(host, tableId, seats, back, CatteWire.PlayUp, "8s");
        await CatteAsync(host, tableId, seats, owner, CatteWire.PlayUp, "Qs");
        await CatteAsync(host, tableId, seats, owner, CatteWire.PlayUp, "10d");
        await CatteAsync(host, tableId, seats, back, CatteWire.PlayUp, "9h");
        var finished = await CatteSettledAsync(host, round, coins, seats, [(first, 4 * CatteStake * 98 / 100), (second, -4 * CatteStake)], 4 * CatteStake / 50);
        Assert.Equal(
            ($$"""{"uid":"{{Uid(first.PlayerId)}}","c":{{C("Ac").Code}},"mX":392000,"m":10392000}""", $$"""[{"uid":"{{Uid(second.PlayerId)}}","c":{{C("2c").Code}},"mX":-400000,"m":9600000}]"""),
            (finished["fP"]!.ToJsonString(), finished["ps"]!.ToJsonString()));

        // Round 2, led by the last winner: the guest lays a card face down four times and is shut out with two aces in hand.
        await CattePassAsync(host, CatteClock.ShowdownResultPhase(2) + TimeSpan.FromSeconds(1), seats);
        host.CatteDealing.Plan(CatteShutOutHands, leader: null);
        round = await DealCatteAsync(host, tableId, seats, dealt: true);
        foreach (var (up, down) in new[] { ("Ks", "2c"), ("Qs", "3c"), ("Js", "4c"), ("10s", "5c") })
        {
            await CatteAsync(host, tableId, seats, owner, CatteWire.PlayUp, up);
            await CatteAsync(host, tableId, seats, back, CatteWire.PlayDown, down);
        }

        // The cards face down reached the guest's socket alone (iGC); the owner read -1 for each, and the seat shut out with the last.
        bool ByGuest(JsonObject turn) => turn["fP"] is JsonObject played && (string?)played["uid"] == Uid(second.PlayerId);
        Assert.Equal([.. S("2c 3c 4c 5c").Select(card => (long)card.Code)], back.Of(CatteWire.Turn).Where(ByGuest).TakeLast(4).Select(turn => (long)turn["fP"]!["iGC"]!));
        Assert.All(owner.Of(CatteWire.Turn).Where(ByGuest).TakeLast(4), turn => Assert.True((long)turn["fP"]!["c"]! == -1 && !turn["fP"]!.AsObject().ContainsKey("iGC"), turn.ToJsonString()));
        Assert.Equal($"""["{Uid(second.PlayerId)}"]""", owner.Of(CatteWire.Turn)[^1]["iDTA"]!.ToJsonString());
        finished = await CatteSettledAsync(host, round, coins, seats, [(first, 12 * CatteStake * 98 / 100), (second, -12 * CatteStake)], 12 * CatteStake / 50);
        Assert.Equal(
            ($$"""{"uid":"{{Uid(first.PlayerId)}}","mX":1176000,"m":11568000}""", $$"""[{"uid":"{{Uid(second.PlayerId)}}","lt":2,"mX":-1200000,"m":8400000}]"""),
            (finished["fP"]!.ToJsonString(), finished["ps"]!.ToJsonString()));

        // Round 3: four sevens in the guest's hand. No 1800: the 1801 deals every hand itself.
        await CattePassAsync(host, CatteClock.LastStandingResultPhase + TimeSpan.FromSeconds(1), seats);
        host.CatteDealing.Plan(CatteInstantHands, leader: null);
        var deals = seats.Select(socket => socket.Of(CatteWire.Deal).Count).ToList();
        round = await DealCatteAsync(host, tableId, seats, dealt: false);
        Assert.Equal(deals, seats.Select(socket => socket.Of(CatteWire.Deal).Count));
        finished = await CatteSettledAsync(host, round, coins, seats, [(first, -12 * CatteStake), (second, 12 * CatteStake * 98 / 100)], 12 * CatteStake / 50);
        Assert.Equal(
            $$"""[{"uid":"{{Uid(first.PlayerId)}}","cs":[{{CatteCodes("As Ks Qh Jd 9c 8c")}}],"lt":1,"mX":-1200000,"m":10368000},{"uid":"{{Uid(second.PlayerId)}}","cs":[{{CatteCodes("7s 7c 7d 7h 2s 3c")}}],"wcr":3,"mX":1176000,"m":9576000}]""",
            finished["ps"]!.ToJsonString());
        Assert.False(finished.ContainsKey("fP"));

        // Three rounds of 603 on the table's rows, each held at twelve stakes a seat, each raked 2 % of what its winner collected.
        Assert.Equal(
            "603:1200000:8000:2,603:1200000:24000:2,603:1200000:24000:2",
            await db.ScalarAsync<string>($"SELECT string_agg(concat_ws(':', game_id, hold, rake, status), ',' ORDER BY id) FROM game.card_round WHERE table_id = {tableId}"));
    }

    /// <summary>
    /// The owner opens a table of two at <see cref="CatteStake"/> (308, <c>Mu</c> 2: the client's create-table form offers 2 and 6,
    /// TaoBanViewController.ts:67-71); the guest taps the row of that stake and size in the list (300). <c>ri</c> names gid 18, the
    /// table's row 603. The table's id.
    /// </summary>
    private static async Task<long> CatteTableAsync(GenerationBSlice host, RoomClient owner, RoomClient guest)
    {
        await owner.SendAsync([6, TableWire.Zone, "channelPlugin", new JsonObject
        {
            ["cmd"] = TableWire.CreateTable, ["aid"] = "1", ["gid"] = CatteWire.GameId, ["b"] = CatteStake, ["Mu"] = 2, ["iJ"] = true, ["inc"] = false, ["pwd"] = "",
        }]);
        var ticket = (JsonObject)(await owner.NextAsync(TableWire.CreateTable))["ri"]!;
        Assert.Equal(((long)CatteWire.GameId, CatteStake, 2L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var tableId = await JoinAsync(owner, (long)ticket["rid"]!);
        await GenerationBSlice.UntilAsync(
            async () => await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL") == 1,
            "The owner's seat was never written.");

        await guest.SendAsync(Lobby(TableWire.TableList, CatteWire.GameId));
        var listed = Assert.Single((await guest.NextAsync(TableWire.TableList))["rs"]!.AsArray(), row => (long?)row!["uC"] == 1)!.AsObject();
        Assert.Equal(((long)CatteWire.GameId, 2L, CatteStake), ((long)listed["gid"]!, (long)listed["Mu"]!, (long)listed["b"]!));
        Assert.Equal(tableId, await JoinAsync(guest, (long)listed["rid"]!));
        Assert.Equal((short)CatteWire.CanonicalGameId, await host.Db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        return tableId;
    }

    /// <summary>
    /// The guest ready, then the owner starts (cmd 5 both: OwnerStarts, CC:952-954): the round held under 603 at twelve stakes a seat;
    /// each seat told its own 1800 — none when <paramref name="dealt"/> is false, an instant win. The round's id.
    /// </summary>
    private static async Task<long> DealCatteAsync(GenerationBSlice host, long tableId, RoomClient[] seats, bool dealt)
    {
        await host.PastQuietAsync();
        var before = await host.Db.ScalarAsync<long>($"SELECT coalesce(max(id), 0) FROM game.card_round WHERE table_id = {tableId}");
        var deals = seats.Select(seat => seat.Of(CatteWire.Deal).Count).ToList();
        await seats[1].SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, seats);
        await seats[0].SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, seats);
        var round = await host.Db.ScalarAsync<long>($"SELECT max(id) FROM game.card_round WHERE table_id = {tableId}");
        Assert.True(
            round > before && deals.Select(count => count + (dealt ? 1 : 0)).SequenceEqual(seats.Select(seat => seat.Of(CatteWire.Deal).Count)),
            $"Not dealt as expected (round {round} after {before}): "
            + string.Join(" || ", seats.Select(seat => $"{seat.Trail[Math.Max(0, seat.Trail.Length - 200)..]} :: {string.Join(" | ", seat.Of(TableWire.Error).Select(error => error.ToJsonString()))}")));
        Assert.Equal($"{CatteWire.CanonicalGameId},{12 * CatteStake}", await host.Db.ScalarAsync<string>($"SELECT game_id || ',' || hold FROM game.card_round WHERE id = {round}"));
        Assert.Equal(0, host.CatteDealing.Left);
        return round;
    }

    /// <summary>A card of the seat as its page sends it (<c>{cs:[code]}</c>, CatteRequest.ts:28-41), then everything it set off; refused, the test fails with the words.</summary>
    private static async Task CatteAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, long command, string card)
    {
        var refused = seat.Of(TableWire.Error).Count;
        await seat.SendAsync(ClientFrames.Room(tableId, command, new JsonObject { ["cs"] = new JsonArray(JsonValue.Create((long)C(card).Code)) }));
        await host.SettleAsync(tableId, everybody);
        Assert.True(seat.Of(TableWire.Error).Count == refused, $"{command} {card}: {string.Join(" | ", seat.Of(TableWire.Error).Skip(refused).Select(error => error.ToJsonString()))}");
    }

    /// <summary>
    /// The round settled — and FIRST the card tables' reconciliation, clean: a round of 603 whose ledger says other than its rows is a
    /// violation it names (Q10) —, then every coin where it was, the rake the round's row says, and the last 1801 each socket read: every
    /// row's net what the settlement wrote (<paramref name="nets"/>) and its balance what the database holds. The first socket's.
    /// </summary>
    private static async Task<JsonObject> CatteSettledAsync(GenerationBSlice host, long round, long coins, RoomClient[] seats, (SignedIn Player, long Net)[] nets, long rake)
    {
        Assert.Equal((short)CardRoundStatus.Settled, await host.Db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        var report = await new LedgerReconciler(
            host.Db.App, new OutboxMonitor(host.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
            NullLogger<LedgerReconciler>.Instance, null, null).RunAsync(Ct);
        Assert.True(report.IsClean, $"The reconciliation after round {round}: {string.Join(" | ", report.Violations.Select(violation => $"{violation.Check}: {violation}"))}");
        Assert.True(report.TransactionsExamined > 0, "The reconciliation read no transaction.");
        Assert.Equal(coins, await CoinsAsync(host.Db));
        Assert.Equal(rake, await host.Db.ScalarAsync<long>($"SELECT rake FROM game.card_round WHERE id = {round}"));
        foreach (var socket in seats)
        {
            var finish = socket.Of(CatteWire.Finish)[^1];
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Concat(finish["fP"] is JsonObject leader ? [leader] : []).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(nets.Length, rows.Count);
            foreach (var (player, net) in nets)
            {
                var row = rows[Uid(player.PlayerId)];
                Assert.Equal((net, (await host.MoneyAsync(player)).Main), ((long)row["mX"]!, (long)row["m"]!));
            }
        }

        Assert.Empty(host.Logs.Errors);
        return seats[0].Of(CatteWire.Finish)[^1];
    }

    /// <summary>
    /// The clock on by <paramref name="by"/>, a second at a time — every step shorter than a budget of the host's database work —, each
    /// page pinging after each step as a page does ([7,"Simms",id,0], Heartbeat): a seat silent past TablePolicy.AliveWithin (12 s) is
    /// nobody's, and its owner's start deals nothing.
    /// </summary>
    private static async Task CattePassAsync(GenerationBSlice host, TimeSpan by, RoomClient[] pages)
    {
        var ping = 0;
        for (var moved = TimeSpan.Zero; moved < by; moved += TimeSpan.FromSeconds(1))
        {
            await host.StepAsync(TimeSpan.FromSeconds(1));
            ping++;
            foreach (var page in pages)
            {
                await page.SendAsync([7, TableWire.Zone, ping, 0]);
            }
        }
    }

    private static global::Games.Catte.CardSet CatteHand(JsonObject deal) => global::Games.Catte.CardSet.Of([.. deal["cs"]!.AsArray().Select(code => new global::Games.Catte.Card((int)(long)code!))]);

    private static string CatteCodes(string cards) => string.Join(',', S(cards).Select(card => card.Code));
}
