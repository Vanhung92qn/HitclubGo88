using System.Globalization;
using System.Text.Json.Nodes;
using Games.TienLen;
using Games.TienLen.HeavyBombs;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// Tiến Lên Đếm Lá (HeavyBombs, 2001) on the generation-B wire (docs/cong/go88/THIET-KE-BAN-CHOI.md, B4; contract
/// docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.2): the client's gid 1 in every frame, 2001 in every row, never Sunwin's 1. Rounds are played
/// from the lobby to their 252 on the ledger: each 251 says the next seat is to act (<c>tP.pS</c> 3), each chop names who pays it and
/// what that seat loses (<c>fP.puid</c>, <c>fP.lm</c>) — the second link of a chain the chain's whole take so far, as HeavyBombs pays a
/// chain to its last chopper —, a seat that never played pays twice its 26 when the winner goes out on the 3♠, and a win at the deal is
/// one 252 whose winner's row names its hand (<c>whR</c>). Every net is HeavyBombs' price list at the table's stake, the rake 2 % of what
/// the winner collects at the end and nothing of the chops.
/// </summary>
public sealed partial class GenerationBTablesOnPostgresTests
{
    private const int TienLenGid = 1;

    /// <summary>The stake quick play picks with the signup grant: the highest whose hold, 112 stakes at two seats, it covers.</summary>
    private const long DemLaStake = 50_000;

    // Đếm Lá, two seats: seat 0 leads the 2♥ (6 cards held, so 6 chopped), seat 1 chops it with three pair-straights, seat 0
    // chops those with four nines (14 more: the chain's last chopper takes 6 + 14), seat 1 cannot answer; seat 0 leads a
    // straight nobody beats and goes out on a pair of kings. Neither hand is an instant win of the eleven (HeavyBombsRules).
    private const string ChainLeaderHand = "2h 9s 9c 9d 9h 3c 4c 5c 6c 7s 8s Kd Kc";
    private const string ChainMiddleHand = "5s 5h 6s 6h 7c 7d 3s 4h 10h Jd Qs Ah 2s";

    // Seat 0 leads a straight, two pairs nobody beats and goes out on the 3♠ alone; seat 1, the 2♥ in hand, never plays. No rank is
    // missing from neither hand's 3 to ace but one (no dragon), and seat 1 has no eight-card straight above 5 to queen.
    private const string SpadeFinisherHand = "3s 5s 6s 7s 8s 9s 10s Js Qs Kc Kh Ac Ad";
    private const string NeverPlayedHand = "4s 4c 6c 7d 10d Jh Qh Kd 2h 8h 3c 5d Ah";

    // Seat 1 holds the four twos — "tứ quý heo", whR 2 —; seat 0 no instant win (no king: no dragon; two pairs).
    private const string NoInstantWinHand = "3s 4s 5s 6c 7c 8c 9d 10d Jd Qh Ah 10s Qs";
    private const string FourTwosHand = "2s 2c 2d 2h 3c 5d 7h 9s Jc Kd 4h 6s 8d";

    [Fact]
    public async Task A_round_of_dem_la_is_played_from_the_generation_b_lobby_under_gid_1_and_settled_on_the_ledger_as_2001()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.TienLenDealing.Plan(DealOf(firstSeat: 0, ChainLeaderHand, ChainMiddleHand));
        await host.ServeAsync(TienLenVariants.HeavyBombsGameId);
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbtlen01", "genbtlenshow1"), await host.SignUpAsync("genbtlen02", "genbtlenshow2"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);

        // 311: every stake of 2001 whose hold at two seats — 112 stakes (TienLenVariants.HoldFor) — the grant covers. 100,000 is not
        // one of them: Sunwin's 100 stakes would let it in.
        var demLa = host.Services.GetServices<ITableGame>().Single(game => game.GameId == TienLenVariants.HeavyBombsGameId);
        await owner.SendAsync(Lobby(TableFrames.GenerationBCreateTable, TienLenGid));
        var stakes = (await owner.NextAsync(TableFrames.GenerationBCreateTable))["b"]!.AsArray().Select(stake => (long)stake!).ToList();
        Assert.Equal([.. demLa.Rules.Stakes.Where(stake => Grant >= demLa.ToSit(stake, 2))], stakes);
        Assert.Equal((112 * DemLaStake, DemLaStake), (demLa.ToSit(DemLaStake, 2), stakes[^1]));
        Assert.DoesNotContain(100_000L, stakes);

        var (tableId, round) = await DemLaRoundAsync(host, owner, guest);
        await PlayAsync(
            host,
            tableId,
            owner,
            guest,
            (owner, Play("2h")),
            (guest, Play("5s 5h 6s 6h 7c 7d")),
            (owner, Play("9s 9c 9d 9h")),
            (guest, Pass()),
            (owner, Play("3c 4c 5c 6c 7s 8s")),
            (guest, Pass()),
            (owner, Play("Kd Kc")));

        // Every 251 says who acts next and that it is that seat's turn: tP.pS 3 (TLDL:591).
        var moves = guest.Of(TienLenWire.Move);
        Assert.Equal(6, moves.Count);
        Assert.All(moves, move => Assert.Equal(3L, (long)move["tP"]!["pS"]!));

        // The chops: who chopped (+mX), who pays (puid) and what it loses (lm) — 6 stakes for the 2♥, then 6 + 14 for the chain.
        var (ownerUid, guestUid) = (Uid(first.PlayerId), Uid(second.PlayerId));
        var chops = moves.Select(move => move["fP"]).OfType<JsonObject>().Where(play => play.ContainsKey("mX")).ToList();
        Assert.Equal(
            [(guestUid, ownerUid, 6 * DemLaStake, -6 * DemLaStake), (ownerUid, guestUid, 20 * DemLaStake, -20 * DemLaStake)],
            chops.Select(play => ((string)play["uid"]!, (string)play["puid"]!, (long)play["mX"]!, (long)play["lm"]!)));
        Assert.All(moves.Select(move => move["fP"]).OfType<JsonObject>().Where(play => !play.ContainsKey("mX")), play => Assert.False(play.ContainsKey("puid") || play.ContainsKey("lm")));

        // Seat 1 is left with seven cards and the 2♠ (3 more): 10 stakes, the rake 2 % of them; the chops net 14 stakes to seat 0, no rake.
        await SettledAsync(host, round, coins, owner, guest, first, second, winnerNet: (10 * DemLaStake) - (DemLaStake / 5) + (14 * DemLaStake), loserNet: -24 * DemLaStake);
    }

    [Fact]
    public async Task A_seat_that_never_played_pays_twice_its_26_and_its_2_when_the_winner_goes_out_on_the_3_of_spades()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.TienLenDealing.Plan(DealOf(firstSeat: 0, SpadeFinisherHand, NeverPlayedHand));
        await host.ServeAsync(TienLenVariants.HeavyBombsGameId);
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbtlen03", "genbtlenshow3"), await host.SignUpAsync("genbtlen04", "genbtlenshow4"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);

        var (tableId, round) = await DemLaRoundAsync(host, owner, guest);
        await PlayAsync(
            host,
            tableId,
            owner,
            guest,
            (owner, Play("5s 6s 7s 8s 9s 10s Js Qs")),
            (guest, Pass()),
            (owner, Play("Kc Kh")),
            (guest, Pass()),
            (owner, Play("Ac Ad")),
            (guest, Pass()),
            (owner, Play("3s")));
        Assert.All(guest.Of(TienLenWire.Move), move => Assert.False(((JsonObject)move["fP"]!).ContainsKey("mX")));

        // "Cóng: Phạt 26 lá" and "Đút mù 3 Bích: mỗi lá còn lại x2": 26 twice, and the 2♥ held (6): 58 stakes, the rake 2 % of them.
        const int Owed = (2 * HeavyBombsRules.NeverPlayedCards) + HeavyBombsRules.CardsPerHeldRedTwo;
        Assert.Equal(58, Owed);
        var finish = await SettledAsync(host, round, coins, owner, guest, first, second, winnerNet: (Owed * DemLaStake) - (Owed * DemLaStake / 50), loserNet: -Owed * DemLaStake);
        Assert.Equal(Wire("3s"), finish["fP"]!["dCs"]!.ToJsonString());
        Assert.Equal(Wire(NeverPlayedHand), finish["ps"]![0]!["cs"]!.ToJsonString());
    }

    [Fact]
    public async Task A_win_at_the_deal_is_one_252_whose_winners_row_names_its_hand_and_every_other_seat_pays_26()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var host = new GenerationBSlice(db, slot: 1);
        host.TienLenDealing.Plan(DealOf(firstSeat: 0, NoInstantWinHand, FourTwosHand));
        await host.ServeAsync(TienLenVariants.HeavyBombsGameId);
        var coins = await CoinsAsync(db);
        var (first, second) = (await host.SignUpAsync("genbtlen05", "genbtlenshow5"), await host.SignUpAsync("genbtlen06", "genbtlenshow6"));
        var (owner, _) = await host.CardAsync(first);
        var (guest, _) = await host.CardAsync(second);

        var (_, round) = await DemLaRoundAsync(host, owner, guest);

        // No 250, no 251: one 252 without fP, a row for each seat with its thirteen cards, the winner's whR 2 ("Tứ Quý 2",
        // TLDLConstant.ts:91-92 at Go88). The loser pays "Tới trắng: Mỗi người còn lại sẽ bị phạt 26 lá".
        Assert.Empty(guest.Of(TienLenWire.Deal));
        Assert.Empty(guest.Of(TienLenWire.Move));
        const long Owed = HeavyBombsRules.InstantWinCards * DemLaStake;
        foreach (var seat in new[] { owner, guest })
        {
            var finish = Assert.Single(seat.Of(TienLenWire.Finish));
            Assert.False(finish.ContainsKey("fP"));
            var rows = finish["ps"]!.AsArray().Select(row => row!.AsObject()).ToDictionary(row => (string)row["uid"]!);
            var (lost, won) = (rows[Uid(first.PlayerId)], rows[Uid(second.PlayerId)]);
            Assert.Equal((2L, Owed - (Owed / 50), (await host.MoneyAsync(second)).Main), ((long)won["whR"]!, (long)won["mX"]!, (long)won["m"]!));
            Assert.Equal((false, -Owed, (await host.MoneyAsync(first)).Main), (lost.ContainsKey("whR"), (long)lost["mX"]!, (long)lost["m"]!));
            Assert.Equal((Wire(FourTwosHand), Wire(NoInstantWinHand)), (won["cs"]!.ToJsonString(), lost["cs"]!.ToJsonString()));
        }

        Assert.Equal((short)CardRoundStatus.Settled, await db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal(coins, await CoinsAsync(db));
        Assert.Empty(host.Logs.Errors);
    }

    /// <summary>
    /// Both players at a table of 2001 by quick play from the generation-B lobby — <c>ri</c> names gid 1, the row 2001 —, both ready,
    /// the owner last: the round dealt and held under 2001 at 112 stakes a seat. The table's id and the round's.
    /// </summary>
    private static async Task<(long TableId, long Round)> DemLaRoundAsync(GenerationBSlice host, RoomClient owner, RoomClient guest)
    {
        await owner.SendAsync(Lobby(TableWire.QuickPlay, TienLenGid));
        var ticket = (JsonObject)(await owner.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal(((long)TienLenGid, DemLaStake, 2L), ((long)ticket["gid"]!, (long)ticket["b"]!, (long)ticket["Mu"]!));
        var pool = (long)ticket["rid"]!;
        var tableId = await JoinAsync(owner, pool);
        await guest.SendAsync(Lobby(TableWire.QuickPlay, TienLenGid));
        Assert.Equal(pool, (long)(await guest.NextAsync(TableWire.QuickPlay))["ri"]!["rid"]!);
        Assert.Equal(tableId, await JoinAsync(guest, pool));
        Assert.Equal((short)TienLenVariants.HeavyBombsGameId, await host.Db.ScalarAsync<short>($"SELECT game_id FROM game.card_table WHERE id = {tableId}"));

        await host.PastQuietAsync();
        await guest.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, guest, owner);
        await owner.SendAsync(ClientFrames.Room(tableId, TableWire.Ready));
        await host.SettleAsync(tableId, owner, guest);
        var round = await host.Db.ScalarAsync<long>($"SELECT id FROM game.card_round WHERE table_id = {tableId}");
        Assert.Equal(
            $"{TienLenVariants.HeavyBombsGameId},{112 * DemLaStake}",
            await host.Db.ScalarAsync<string>($"SELECT game_id || ',' || hold FROM game.card_round WHERE id = {round}"));
        return (tableId, round);
    }

    /// <summary>The moves, in order, each by its seat — a body with cards a 253, one without a 254 — each to its effect.</summary>
    private static async Task PlayAsync(GenerationBSlice host, long tableId, RoomClient owner, RoomClient guest, params (RoomClient Seat, JsonObject Move)[] moves)
    {
        Assert.Single(owner.Of(TienLenWire.Deal));
        Assert.Single(guest.Of(TienLenWire.Deal));
        foreach (var (seat, move) in moves)
        {
            await seat.SendAsync(ClientFrames.Room(tableId, move.ContainsKey("cs") ? TienLenWire.Play : TienLenWire.Pass, move));
            await host.SettleAsync(tableId, owner, guest);
        }
    }

    /// <summary>
    /// The round settled on the ledger under 2001 — every coin where it was — and the 252 each seat was told: seat 0 (the owner) went
    /// out, seat 1 is its one row, each net the settlement wrote and each balance the database holds. The owner's 252.
    /// </summary>
    private static async Task<JsonObject> SettledAsync(
        GenerationBSlice host, long round, long coins, RoomClient owner, RoomClient guest, SignedIn first, SignedIn second, long winnerNet, long loserNet)
    {
        Assert.Equal((short)CardRoundStatus.Settled, await host.Db.ScalarAsync<short>($"SELECT status FROM game.card_round WHERE id = {round}"));
        Assert.Equal(coins, await CoinsAsync(host.Db));
        foreach (var seat in new[] { owner, guest })
        {
            var finish = Assert.Single(seat.Of(TienLenWire.Finish));
            Assert.Equal(
                (Uid(first.PlayerId), winnerNet, (await host.MoneyAsync(first)).Main),
                ((string)finish["fP"]!["uid"]!, (long)finish["fP"]!["mX"]!, (long)finish["fP"]!["m"]!));
            Assert.Equal(
                (Uid(second.PlayerId), loserNet, (await host.MoneyAsync(second)).Main),
                ((string)finish["ps"]![0]!["uid"]!, (long)finish["ps"]![0]!["mX"]!, (long)finish["ps"]![0]!["m"]!));
        }

        Assert.Empty(host.Logs.Errors);
        return Assert.Single(owner.Of(TienLenWire.Finish));
    }

    private static string Uid(long playerId) => playerId.ToString(CultureInfo.InvariantCulture);
}
