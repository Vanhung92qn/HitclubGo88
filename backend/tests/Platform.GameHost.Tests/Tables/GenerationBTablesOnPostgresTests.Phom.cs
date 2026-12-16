using System.Text.Json.Nodes;
using Games.Phom;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;
using static Platform.GameHost.Tests.Phom.PhomCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Phỏm on the generation-B wire (docs/cong/go88/HOP-DONG-PHOM.md): the client's gid 8 is 2008 — eats priced 1, 2, 2 and 4 by the
/// eater, a lay or a send down to one card wins and is covered by the last final eater (RisingEats) — on the real Hitclub host over
/// PostgreSQL, a hold per round. The frames of that wire: a 202 of the waiting table that draws no row as dealt, every 851 with
/// <c>fP.pS</c> 4, every 853 with the eater's balance as its row shows it in the round's own 202 (<c>fP.m</c>) and <c>−mX</c> at the
/// victim (<c>fP.lm</c>), a resume with the bar's length (<c>tft</c>), an 855 whose rows lay no meld a second time — and the round that a
/// send wins ends on it: no turn after. Every coin where it was, every 855 row what the database holds.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    private const int PhomGid = 8;

    /// <summary>
    /// The stake quick play picks with the signup grant: the highest whose hold at the table's four seats — 17 stakes for every other
    /// seat (RisingEats), 51 — it covers.
    /// </summary>
    private const long PhomStake = 100_000;

    // RisingEatsTests' ThreePlainEats: seat 1 eats seat 0's 7♠, 9♣ and K♦ — none of them a final card — and declares on its draw of 8♣,
    // three melds and one card out of them.
    private static readonly string[] PlainEatsHands = ["7s 9c Kd 2h 3c 8h 10c Qs Jh 6d", "5s 6s 9h 9d Jd Qd Ac 2d 4s"];
    private const string PlainEatsStock = "10h 3d 5c 8c";

    // RisingEatsTests' ThreeSeats: A (seat 0) first; B (1) eats A's K♠ as its final card in its laying turn, beside K♦ K♥; C (2) holds
    // 2♠ 2♣ 2♦ · 5♥…9♥ and K♣, and draws 10♥ in its laying turn.
    private static readonly string[] FinalEatHands = ["Ks 4c 7d 10s 2h 5c 8d Jh Ah 6s", "Kd Kh 3h 3d 8c 9d 4s Jc Ac", "2s 2c 2d 5h 6h 7h 8h 9h Kc"];
    private const string FinalEatStock = "As 3s 5s 8s 6c 7c 9c 4d Js 10h";

    /// <summary>
    /// Two players by quick play under gid 8 — <c>ri</c> names gid 8, every row 2008 —, the waiting table's 202 with no row dealt, the
    /// round held at 17 stakes a seat. Seat 1 eats seat 0's discards three times, 1, 2 and 2 stakes; its socket closes between two eats
    /// and it comes back to a 202 that says <c>tft</c> and shows its row at its balance; every 853 says that balance — the grant, the hold
    /// in it — and the price at the victim. On its laying turn its draw suggests a lay of nine cards or more (sMs), which its page
    /// answers with 858 at once: the win, its melds laid by the 855, no row laying its melds again. Settled on the ledger as 2008: the
    /// eats 5 stakes, the win 5, the rake 2 % of the win alone.
    /// </summary>
    [Fact]
    public async Task A_round_of_phom_2008_from_the_generation_b_lobby_prices_its_eats_1_2_2_shows_the_eaters_balance_and_settles_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.PhomDealing.Plan(PlainEatsHands, PlainEatsStock);
        await host.ServeAsync(PhomVariants.RisingEatsGameId);
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbphom01", "genbphomshow1"), await host.SignUpAsync("genbphom02", "genbphomshow2"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);

        // 307 without b or Mu: the highest stake whose hold at four seats the grant covers; 311 every stake it covers at four seats.
        var phom = host.Services.GetServices<ITableGame>().Single(game => game.GameId == PhomVariants.RisingEatsGameId);
        Assert.Equal((51 * PhomStake, PhomStake), (phom.ToSit(PhomStake, 4), phom.Rules.Stakes.Last(stake => Grant >= phom.ToSit(stake, 4))));
        await owner.SendAsync(Lobby(TableFrames.GenerationBCreateTable, PhomGid));
        var stakes = (await owner.NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. phom.Rules.Stakes.Where(stake => Grant >= phom.ToSit(stake, 4))], stakes);
        var tableId = await PhomTableAsync(host, owner, guest);

        // The waiting table's 202: its page takes a row without pi:false for a dealt one (PC:216).
        Assert.All(guest.Of(TableWire.Snapshot), body => Assert.All(body["ps"]!.AsArray(), row => Assert.False((bool)row!["pi"]!)));
        await GenerationBSlice.UntilAsync(
            async () => await db.ScalarAsync<long>($"SELECT count(*) FROM game.card_seat WHERE table_id = {tableId} AND left_at IS NULL") == 2,
            "The seats' rows were never written.");
        await owner.SendAsync(Lobby(300, PhomGid));
        var listed = Assert.Single((await owner.NextAsync(300))["rs"]!.AsArray(), row => (long?)row!["uC"] == 2)!.AsObject();
        Assert.Equal(((long)PhomGid, 4L, PhomStake), ((long)listed["gid"]!, (long)listed["Mu"]!, (long)listed["b"]!));

        RoomClient[] seats = [owner, guest];
        var round = await DealPhomAsync(host, tableId, seats, dealt: 2);
        await PhomAsync(host, tableId, seats, owner, PhomWire.Discard, "7s");
        await PhomAsync(host, tableId, seats, guest, PhomWire.Eat);
        await PhomAsync(host, tableId, seats, guest, PhomWire.Discard, "2d");

        // The guest's page loses its socket between two eats, logs in again and comes back to its round.
        guest.Dispose();
        var (back, info) = await host.CardAsync(second);
        Assert.Equal($$"""{"gid":{{PhomGid}},"rid":{{tableId}},"pwd":""}""", info["lr"]!.ToJsonString());
        await back.SendAsync([3, TableWire.Zone, tableId, "", true]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await back.NextAsync()).ToJsonString());
        var resume = await back.NextAsync(TableWire.Snapshot);
        Assert.Equal(("true", 4L, PhomWire.TurnBarMilliseconds, Uid(first.PlayerId)), (resume["re"]!.ToJsonString(), (long)resume["gS"]!, (long)resume["tft"]!, (string)resume["cP"]!));
        var shown = resume["ps"]!.AsArray().ToDictionary(row => (string)row!["uid"]!, row => (long)row!["m"]!);
        Assert.Equal(Grant, shown[Uid(second.PlayerId)]);
        await host.PastQuietAsync();
        seats = [owner, back];

        await PhomAsync(host, tableId, seats, owner, PhomWire.Draw);
        await PhomAsync(host, tableId, seats, owner, PhomWire.Discard, "9c");
        await PhomAsync(host, tableId, seats, back, PhomWire.Eat);
        await PhomAsync(host, tableId, seats, back, PhomWire.Discard, "4s");
        await PhomAsync(host, tableId, seats, owner, PhomWire.Draw);
        await PhomAsync(host, tableId, seats, owner, PhomWire.Discard, "Kd");
        await PhomAsync(host, tableId, seats, back, PhomWire.Eat);
        await PhomAsync(host, tableId, seats, back, PhomWire.Discard, "Ac");
        await PhomAsync(host, tableId, seats, owner, PhomWire.Draw);
        await PhomAsync(host, tableId, seats, owner, PhomWire.Discard, "5c");
        await PhomAsync(host, tableId, seats, back, PhomWire.Draw);

        // Its draw suggests a lay of nine cards or more: its page sends 858 at once (PC:864) — and the win is taken.
        var drawn = back.Of(PhomWire.Draw)[^1];
        Assert.Equal(C("8c").Code, (int)(long)drawn["cs"]!);
        Assert.True(drawn["sMs"]!.AsArray().Count >= 9, drawn.ToJsonString());
        await PhomAsync(host, tableId, seats, back, PhomWire.Declare);

        // Every 853 either socket read: the eater's balance as its row showed it, the price — 1, 2, 2 stakes — and −mX at the victim.
        var eats = owner.Of(PhomWire.Eat).Concat(guest.Of(PhomWire.Eat)).Concat(back.Of(PhomWire.Eat)).Select(eat => eat["fP"]!.AsObject()).ToList();
        Assert.Equal(6, eats.Count);
        Assert.Equal(
            [1 * PhomStake, 2 * PhomStake, 2 * PhomStake],
            owner.Of(PhomWire.Eat).Select(eat => (long)eat["fP"]!["mX"]!));
        Assert.All(eats, paid => Assert.Equal(
            (Uid(second.PlayerId), Uid(first.PlayerId), shown[Uid(second.PlayerId)], -(long)paid["mX"]!),
            ((string)paid["uid"]!, (string)paid["puid"]!, (long)paid["m"]!, (long)paid["lm"]!)));
        Assert.All(seats.SelectMany(socket => socket.Of(PhomWire.Turn)), turn => Assert.Equal(4L, (long)turn["fP"]!["pS"]!));

        // The 855: the win told with its three melds, no row laying them again; settled on the ledger as 2008. Seat 0 pays the eats,
        // 5 stakes, and the win, 5; the rake is 2 % of the win alone.
        var finished = await PhomSettledAsync(host, round, coins, seats, [(first, -10 * PhomStake), (second, (10 * PhomStake) - (PhomStake / 10))]);
        Assert.Equal((Uid(second.PlayerId), 6L, 3), ((string)finished["fP"]!["uid"]!, (long)finished["fP"]!["pS"]!, finished["fP"]!["lCs"]!.AsArray().Count));
        Assert.Equal(
            [(Uid(first.PlayerId), 0L), (Uid(second.PlayerId), 10L)],
            finished["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (long)row["fT"]!)).OrderBy(row => row.Item1, StringComparer.Ordinal));
    }

    /// <summary>
    /// Three players. B eats A's K♠ as its final card — 4 stakes — and lays its kings; C's socket closes and it comes back to a 202 that
    /// shows B's row at the balance every 853 said; a fourth player sits down to watch, dealt nothing, and when the result is over its
    /// plain 202 draws no row as dealt. C draws 10♥ in its laying turn, lays eight cards and sends K♣ onto B's kings: one
    /// card left, a win by a send — the round ends on the 856. No 851 or 852 follows, whatever the clock does; the 855 says
    /// <c>{uid, pS:6, lCs:[]}</c> (its melds are on the table), C won covered (7), B covers the table (12), A shows nothing (0), and no
    /// row lays its melds again. Settled on the ledger: A pays B the final card, B pays C the win for the whole table, 5 stakes for each
    /// other seat; the rake 2 % of the win.
    /// </summary>
    [Fact]
    public async Task Phom_2008_won_by_a_send_down_to_one_card_ends_on_it_and_the_last_final_eater_covers_the_table_on_the_ledger()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.PhomDealing.Plan(FinalEatHands, FinalEatStock);
        await host.ServeAsync(PhomVariants.RisingEatsGameId);
        var coins = await CoinsAsync(db);
        var players = new[]
        {
            await host.SignUpAsync("genbphom11", "genbphomshow11"), await host.SignUpAsync("genbphom12", "genbphomshow12"),
            await host.SignUpAsync("genbphom13", "genbphomshow13"),
        };
        var seats = new RoomClient[players.Length];
        for (var i = 0; i < players.Length; i++)
        {
            (seats[i], _) = await host.CardAsync(players[i]);
        }

        var tableId = await PhomTableAsync(host, seats);
        var round = await DealPhomAsync(host, tableId, seats, dealt: 3);
        var (a, b) = (seats[0], seats[1]);
        await PhomAsync(host, tableId, seats, a, PhomWire.Discard, "10s");
        var next = 1;
        foreach (var card in new[] { "As", "3s", "5s", "8s", "6c", "7c", "9c", "4d" })
        {
            await PhomAsync(host, tableId, seats, seats[next], PhomWire.Draw);
            await PhomAsync(host, tableId, seats, seats[next], PhomWire.Discard, card);
            next = (next + 1) % 3;
        }

        await PhomAsync(host, tableId, seats, a, PhomWire.Draw);
        await PhomAsync(host, tableId, seats, a, PhomWire.Discard, "Ks");
        await PhomAsync(host, tableId, seats, b, PhomWire.Eat);
        await PhomAsync(host, tableId, seats, b, PhomWire.Lay);
        await PhomAsync(host, tableId, seats, b, PhomWire.Discard, "Ac");

        // C's page loses its socket and comes back: B's row shows what every 853 said.
        seats[2].Dispose();
        var (c, _) = await host.CardAsync(players[2]);
        await c.SendAsync([3, TableWire.Zone, tableId, "", true]);
        Assert.Equal($"[3,true,0,{tableId},\"\"]", (await c.NextAsync()).ToJsonString());
        var resume = await c.NextAsync(TableWire.Snapshot);
        Assert.Equal(("true", PhomWire.TurnBarMilliseconds, Uid(players[2].PlayerId)), (resume["re"]!.ToJsonString(), (long)resume["tft"]!, (string)resume["cP"]!));
        var bShown = (long)resume["ps"]!.AsArray().Single(row => (string)row!["uid"]! == Uid(players[1].PlayerId))!["m"]!;
        Assert.Equal(Grant, bShown);
        await host.PastQuietAsync();
        var told = seats.Take(2).Append(c).ToArray();
        var eats = told.SelectMany(socket => socket.Of(PhomWire.Eat)).Select(eat => eat["fP"]!.AsObject()).ToList();
        Assert.Equal(2, eats.Count);
        Assert.All(eats, paid => Assert.Equal(
            (Uid(players[1].PlayerId), Uid(players[0].PlayerId), 4 * PhomStake, bShown, -4 * PhomStake),
            ((string)paid["uid"]!, (string)paid["puid"]!, (long)paid["mX"]!, (long)paid["m"]!, (long)paid["lm"]!)));

        // A fourth player sits down in the middle of the round, dealt nothing: its 202 is the round's own, the bar's length in it, every
        // dealt row pi:true and its own pi:false (gen-B contract §4).
        var (w, _) = await host.CardAsync(await host.SignUpAsync("genbphom14", "genbphomshow14"));
        Assert.Equal(tableId, await PhomTableAsync(host, w));
        var watching = Assert.Single(w.Of(TableWire.Snapshot));
        Assert.Equal((4L, PhomWire.TurnBarMilliseconds), ((long)watching["gS"]!, (long)watching["tft"]!));
        Assert.Equal([true, true, true, false], watching["ps"]!.AsArray().OrderBy(row => (long)row!["sit"]!).Select(row => (bool)row!["pi"]!));
        await host.PastQuietAsync();
        told = [.. told, w];

        await PhomAsync(host, tableId, told, c, PhomWire.Draw);
        await PhomAsync(host, tableId, told, c, PhomWire.Lay, "2s 2c 2d 5h 6h 7h 8h 9h");
        await PhomAsync(host, tableId, told, c, PhomWire.Send, "Kc");

        // H3: the round ended on the send. Past a whole turn's bar and more, nothing of a turn comes: on every socket the 856 is the last
        // move told and the 855 the one frame of the game after it.
        await UntilPhomFinishAsync(host, tableId, told, c);
        for (var beat = 0; beat < 25; beat++)
        {
            await BeatAsync(host, tableId, told);
        }

        // The result over, the watcher gets the plain 202 of the waiting table — told before the table's seats forget who was dealt
        // (TableActor.TellViewers) — and it draws no row as dealt: its page would read dCs off a row with pi:true (PC:216, :267).
        Assert.Equal(2, w.Of(TableWire.Snapshot).Count);
        var waiting = w.Of(TableWire.Snapshot)[^1];
        Assert.NotEqual(4L, (long)waiting["gS"]!);
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.False((bool)row!["pi"]!, row!.ToJsonString()));

        foreach (var socket in told)
        {
            var game = socket.Seen.Select(frame => frame[1] as JsonObject).OfType<JsonObject>().Select(body => (long?)body["cmd"] ?? 0)
                .Where(command => command is >= PhomWire.Deal and <= PhomWire.Declare).ToList();
            var sent = game.FindLastIndex(command => command == PhomWire.Send);
            Assert.True(sent >= 0 && game.Skip(sent + 1).SequenceEqual([PhomWire.Finish]), $"after the send: {string.Join(", ", game.Skip(sent + 1))}");
        }

        var finished = await PhomSettledAsync(
            host, round, coins, told, [(players[0], -4 * PhomStake), (players[1], (4 * PhomStake) - (10 * PhomStake)), (players[2], (10 * PhomStake) - (PhomStake / 5))]);
        Assert.Equal($$"""{"uid":"{{Uid(players[2].PlayerId)}}","pS":6,"lCs":[]}""", finished["fP"]!.ToJsonString());
        Assert.Equal(
            [(Uid(players[0].PlayerId), 0L), (Uid(players[1].PlayerId), 12L), (Uid(players[2].PlayerId), 7L)],
            finished["ps"]!.AsArray().Select(row => ((string)row!["uid"]!, (long)row["fT"]!)).OrderBy(row => row.Item1, StringComparer.Ordinal));
    }

    /// <summary>
    /// The players at a table of 2008 by quick play from the generation-B lobby, the first its owner: <c>ri</c> names gid 8 at the
    /// stake the grant covers and four seats, the row 2008. The table's id.
    /// </summary>
    private static async Task<long> PhomTableAsync(GenerationBSlice host, params RoomClient[] seats)
    {
        long? tableId = null;
        foreach (var seat in seats)
        {
            await seat.SendAsync(Lobby(TableWire.QuickPlay, PhomGid));
            var ticket = (JsonObject)(await seat.NextAsync(TableWire.QuickPlay))["ri"]!;
            Assert.Equal(((long)PhomGid, PhomStake, 4L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
            var joined = await JoinAsync(seat, (long)ticket["rid"]!);
            Assert.Equal(tableId ?? joined, joined);
            tableId = joined;
        }

        Assert.Equal((short)PhomVariants.RisingEatsGameId, await host.Db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));
        return tableId!.Value;
    }

    /// <summary>
    /// Every guest ready, then the owner starts (cmd 5 both: OwnerStarts): the round dealt and held under 2008 at 17 stakes for every
    /// other seat dealt in, each seat told its own 850. The round's id.
    /// </summary>
    private static async Task<long> DealPhomAsync(GenerationBSlice host, long tableId, RoomClient[] seats, int dealt)
    {
        await host.PastQuietAsync();
        foreach (var guest in seats.Skip(1))
        {
            await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, seats);
        }

        await seats[0].SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, seats);
        Assert.All(seats, seat => Assert.Single(seat.Of(PhomWire.Deal)));
        var round = await host.Db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal(
            $"{PhomVariants.RisingEatsGameId},{17 * (dealt - 1) * PhomStake}",
            await host.Db.ScalarAsync<string>($"SELECT game_id || ',' || hold FROM game.card_round WHERE id = {round}"));
        Assert.Equal(0, host.PhomDealing.Left);
        return round;
    }

    /// <summary>
    /// A move of the seat as its page sends it — a throw <c>{cs: code}</c>, a lay or a send <c>{cs: [codes]}</c>, anything else a bare
    /// command — then everything it set off; refused, the test fails with the words.
    /// </summary>
    private static async Task PhomAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient seat, long command, string cards = "")
    {
        var refused = seat.Of(1).Count;
        var codes = new JsonArray([.. PhomCodes(cards).Select(code => (JsonNode?)JsonValue.Create((long)code))]);
        var body = command == PhomWire.Discard ? new JsonObject { ["cs"] = codes.Single()!.DeepClone() }
            : command is PhomWire.Lay or PhomWire.Send ? new JsonObject { ["cs"] = codes }
            : null;
        await seat.SendAsync(ClientFrames.Room(tableId, command, body));
        await host.SettleAsync(tableId, everybody);
        Assert.True(seat.Of(1).Count == refused, $"{command} {cards}: {string.Join(" | ", seat.Of(1).Skip(refused).Select(error => error.ToJsonString()))}");
    }

    private static async Task UntilPhomFinishAsync(GenerationBSlice host, long tableId, RoomClient[] everybody, RoomClient watched)
    {
        for (var beats = 0; watched.Of(PhomWire.Finish).Count == 0; beats++)
        {
            Assert.True(beats < 20, $"855 was never told: {watched.Trail} | errors {string.Join(" / ", host.Logs.Errors)} | {host.Describe()}");
            await BeatAsync(host, tableId, everybody);
        }
    }

    /// <summary>
    /// The round settled on the ledger — every coin where it was — and the one 855 each socket read: every row's net what the
    /// settlement wrote (<paramref name="nets"/>) and its balance what the database holds, no row with <c>mes</c>. The first socket's 855.
    /// </summary>
    private static async Task<JsonObject> PhomSettledAsync(GenerationBSlice host, long round, long coins, RoomClient[] seats, (SignedIn Player, long Net)[] nets)
    {
        Assert.Equal((short)CardRoundStatus.Settled, await host.Db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal(coins, await CoinsAsync(host.Db));
        foreach (var socket in seats)
        {
            var finish = Assert.Single(socket.Of(PhomWire.Finish));
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(nets.Length, rows.Count);
            foreach (var (player, net) in nets)
            {
                var row = rows[Uid(player.PlayerId)];
                Assert.Equal((net, (await host.MoneyAsync(player)).Main, Grant + net), ((long)row["mX"]!, (long)row["m"]!, (long)row["m"]!));
                Assert.False(row.ContainsKey("mes"), row.ToJsonString());
            }
        }

        Assert.Empty(host.Logs.Errors);
        return Assert.Single(seats[0].Of(PhomWire.Finish));
    }

    private static IEnumerable<int> PhomCodes(string cards) => S(cards).Select(card => card.Code);
}
