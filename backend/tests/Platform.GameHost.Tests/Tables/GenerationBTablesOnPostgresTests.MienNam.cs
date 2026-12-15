using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.StakeMultiples;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Tiến Lên Miền Nam (StakeMultiples, 3001) on the generation-B wire (docs/cong/go88/THIET-KE-BAN-CHOI.md, B5; contract
/// docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.3): the client's gid 11 in every frame, 3001 in every row. A table of four is played from the
/// lobby until every place is taken and settled on the ledger: the seat that goes out first is chopped on its last card and pays, the
/// seat that never played is knocked out below every place ("D bét, C ba"), every trick led free is marked on the 251 before it
/// (<c>nR</c>), and the 252 tells the play that ended the round, every seat's place and its mark. Its hold is 16 stakes a seat.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    // The hands of StakeMultiplesRoundTests: A goes out first on the 2♥, B chops it with four sixes and goes out second on a pair of
    // aces, C plays one card, D none. No hand is an instant win.
    private const string MienNamA = "3s 5d 5h 7s 8s 9s 10s Js Qs Kc Kh Ah 2h";
    private const string MienNamB = "4c 6s 6c 6d 6h 8c 9d 10d Jd Qd Kd As Ad";
    private const string MienNamC = "3c 4s 4d 5c 7c 8d 9c 10c Jc Qc Ks Ac 2c";
    private const string MienNamD = "3d 3h 4h 5s 7d 7h 8h 9h 10h Jh Qh 2s 2d";

    /// <summary>The stake quick play picks with the signup grant at a table of four: the highest whose hold, 16 stakes, it covers.</summary>
    private const long MienNamStake = 500_000;

    [Fact]
    public async Task A_table_of_four_of_mien_nam_is_played_under_gid_11_until_every_place_is_taken_and_settled_on_the_ledger_as_3001()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.TienLenDealing.Plan(DealOf(firstSeat: 0, MienNamA, MienNamB, MienNamC, MienNamD));
        await host.ServeAsync(TienLenVariants.StakeMultiplesGameId);
        var coins = await CoinsAsync(db);
        SignedIn[] players =
        [
            await host.SignUpAsync("genbtlmn01", "genbtlmnshow1"),
            await host.SignUpAsync("genbtlmn02", "genbtlmnshow2"),
            await host.SignUpAsync("genbtlmn03", "genbtlmnshow3"),
            await host.SignUpAsync("genbtlmn04", "genbtlmnshow4"),
        ];
        var clients = new RoomClient[players.Length];
        for (var i = 0; i < players.Length; i++)
        {
            (clients[i], _) = await host.CardAsync(players[i]);
        }

        // 311: every stake of 3001 whose hold — 16 stakes (StakeMultiplesRules.MaximumBillInUnits, half stakes) — the grant covers.
        // Sunwin's 100 stakes would stop at 100,000; twice the hold at 200,000.
        var mienNam = host.Services.GetServices<ITableGame>().Single(game => game.GameId == TienLenVariants.StakeMultiplesGameId);
        await clients[0].SendAsync(Lobby(TableFrames.GenerationBCreateTable, StakeMultiplesWire.GameId));
        var stakes = (await clients[0].NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. mienNam.Rules.Stakes.Where(stake => Grant >= mienNam.ToSit(stake, 4))], stakes);
        Assert.Equal((16 * MienNamStake, MienNamStake), (mienNam.ToSit(MienNamStake, 4), stakes[^1]));
        Assert.Equal(16, StakeMultiplesRules.MaximumBillInUnits / 2);
        Assert.Equal(1, stakes.Count(stake => stake == MienNamStake));

        // Quick play at a table of four (Mu 4): ri names gid 11, never 3001; all four in one table, 3001 in its row.
        long pool = 0;
        long tableId = 0;
        foreach (var client in clients)
        {
            await client.SendAsync(QuickPlayAtFour(StakeMultiplesWire.GameId));
            var ticket = (JsonObject)(await client.NextAsync(TableWire.QuickPlay))["ri"]!;
            Assert.Equal(((long)StakeMultiplesWire.GameId, MienNamStake, 4L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
            pool = pool == 0 ? (long)ticket["rid"]! : pool;
            Assert.Equal(pool, (long)ticket["rid"]!);
            var joined = await JoinAsync(client, pool);
            tableId = tableId == 0 ? joined : tableId;
            Assert.Equal(tableId, joined);
        }

        Assert.Equal((short)TienLenVariants.StakeMultiplesGameId, await db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));

        // Ready, the owner last: dealt and held under 3001 at 16 stakes a seat.
        await host.PastQuietAsync();
        foreach (var client in clients[1..])
        {
            await client.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
            await host.SettleAsync(tableId, clients);
        }

        await clients[0].SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, clients);
        var round = await db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal(
            $"{TienLenVariants.StakeMultiplesGameId},4,{16 * MienNamStake}",
            await db.ScalarAsync<string>($"SELECT game_id || ',' || dealt || ',' || hold FROM game.card_round WHERE id = {round}"));
        Assert.All(clients, client => Assert.Single(client.Of(TienLenWire.Deal)));

        foreach (var (seat, cards) in new (int, string?)[]
        {
            (0, "3s"), (1, "4c"), (2, "5c"), (3, null), (0, "Ah"), (1, null), (2, null),
            (0, "7s 8s 9s 10s Js Qs"), (1, null), (2, null), (3, null),
            (0, "5d 5h"), (1, null), (2, null), (3, null),
            (0, "Kc Kh"), (1, null), (2, null), (3, null),
            (0, "2h"),
            (1, "6s 6c 6d 6h"), (2, null),
            (1, "8c 9d 10d Jd Qd Kd"), (2, null),
            (1, "As Ad"),
        })
        {
            await clients[seat].SendAsync(ClientFrames.Room(tableId, cards is null ? TienLenWire.Pass : TienLenWire.Play, cards is null ? Pass() : Play(cards)));
            await host.SettleAsync(tableId, clients);
        }

        // Every 251 says the next seat is to act, and whether a free trick follows it: nR true on six of them, false on every other.
        var moves = clients[3].Of(TienLenWire.Move);
        Assert.Equal(24, moves.Count);
        Assert.All(moves, move => Assert.Equal(3L, (long)move["tP"]!["pS"]!));
        Assert.All(moves, move => Assert.Contains(move["nR"]?.GetValueKind(), new JsonValueKind?[] { JsonValueKind.True, JsonValueKind.False }));
        Assert.Equal([6, 10, 14, 18, 21, 23], moves.Select((move, index) => (move, index)).Where(each => (bool)each.move["nR"]!).Select(each => each.index));

        // A went out on its 2♥, and B's four sixes chopped it: A pays one stake, named on the chop.
        var chop = (JsonObject)moves[20]["fP"]!;
        Assert.Equal((Uid(players[1]), Uid(players[0]), MienNamStake, -MienNamStake), ((string)chop["uid"]!, (string)chop["puid"]!, (long)chop["mX"]!, (long)chop["lm"]!));

        // Settled under 3001: D pays A 3½ stakes (cóng, and its 2♦ and 2♠), C pays B one (third place), A pays B one (the chop); the
        // rake 2 % of what A and B are paid at the end, none of the chop.
        long[] nets = [(7 * MienNamStake / 2) - (7 * MienNamStake / 2 / 50) - MienNamStake, MienNamStake - (MienNamStake / 50) + MienNamStake, -MienNamStake, -7 * MienNamStake / 2];
        Assert.Equal([1_215_000L, 990_000L, -500_000L, -1_750_000L], nets);
        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal(45_000L, await db.ScalarAsync<long>($"SELECT rake FROM game.card_round WHERE id = {round}"));
        Assert.Equal(coins, await CoinsAsync(db));

        // The 252, the same to every seat: fP B's pair of aces, B second; A first with nothing left; C third, its 2♣ unmarked; D
        // fourth, "cóng". Each net the settlement wrote, each balance the database holds.
        var expected = new Dictionary<string, (long Place, long Mark, long Net, long Main)>();
        for (var i = 0; i < players.Length; i++)
        {
            expected[Uid(players[i])] = (new long[] { 1, 2, 3, 4 }[i], i == 3 ? 1L : 0L, nets[i], (await host.MoneyAsync(players[i])).Main);
            Assert.Equal((Grant + nets[i], 0L), await host.MoneyAsync(players[i]));
        }

        foreach (var client in clients)
        {
            var finish = Assert.Single(client.Of(TienLenWire.Finish));
            var ender = (JsonObject)finish["fP"]!;
            Assert.Equal((Uid(players[1]), Wire("As Ad")), ((string)ender["uid"]!, ender["dCs"]!.ToJsonString()));
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).Append(ender).ToList();
            Assert.Equal(4, rows.Count);
            Assert.All(rows, row => Assert.Equal(
                expected[(string)row["uid"]!],
                ((long)row["wI"]!, (long)row["lT"]!, (long)row["mX"]!, (long)row["m"]!)));
            var byPlayer = rows.ToDictionary(row => (string)row["uid"]!);
            Assert.Equal(("[]", "[]"), (byPlayer[Uid(players[0])]["cs"]!.ToJsonString(), byPlayer[Uid(players[0])]["dCs"]!.ToJsonString()));
            Assert.Equal(Wire("3c 4s 4d 7c 8d 9c 10c Jc Qc Ks Ac 2c"), byPlayer[Uid(players[2])]["cs"]!.ToJsonString());
            Assert.Equal(Wire(MienNamD), byPlayer[Uid(players[3])]["cs"]!.ToJsonString());
        }

        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>307 at a table of four, as the generation-B client writes it with a size (RC:157-180).</summary>
    private static JsonArray QuickPlayAtFour(int gid)
    {
        var frame = Lobby(TableWire.QuickPlay, gid);
        ((JsonObject)frame[3]!)["Mu"] = 4;
        return frame;
    }

    private static string Uid(SignedIn player) => Uid(player.PlayerId);
}
