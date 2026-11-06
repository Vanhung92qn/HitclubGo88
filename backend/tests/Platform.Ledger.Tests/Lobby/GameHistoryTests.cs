using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Baccarat;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Qilin;
using Platform.Ledger.Tests.RongHo;
using Platform.Ledger.Tests.Roulette;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;
using Platform.Ledger.Tests.SunRong;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XocDia;
using Platform.Ledger.Tests.Xeng;
using BauCuaAnimal = Games.BauCua.Animal;
using BauCuaDice = Games.BauCua.Dice;
using QilinGate = Games.Qilin.Gate;
using SicboDice = Games.Sicbo.Dice;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The lobby's game history (docs/HOP-DONG-TAI-KHOAN-SANH.md §2) against real PostgreSQL, as the runtime role, over rounds
/// played through each game's own store: ONE line per round once it has ended — what the player put in, the result in its
/// game's words, what it netted on the main account — and nothing else (the owner: "lịch sử chơi = lịch sử cược"), newest
/// first; only what moved within the player's keep time and since it last cleared its history.
/// </summary>
public sealed class GameHistoryTests(PostgresFixture fixture)
{
    private const string TaiXiu = "Tài Xỉu";

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- One line per round, in its game's words ----

    /// <summary>
    /// Tài 6,000 against Xỉu 3,000, Tài wins: Tài gets 3,000 back by balancing and is paid 5,940 (rake 60) — one line each,
    /// only once the round is settled, at its last movement, with the round's whole net.
    /// </summary>
    [Fact]
    public async Task A_tai_xiu_round_is_one_line_once_settled_with_its_side_its_refund_its_dice_and_its_net()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);

        // Open, then closed: the bet is in, the round has not ended — no line for it yet.
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(102_940, await world.BalanceAsync(tai.Main, Ct));
        Assert.Equal([TaiWon(round, 102_940)], Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct)));
        Assert.Equal([XiuLost(round, 97_000)], Lines(await history.ReadPageAsync(xiu.Id, 0, 50, Ct)));
        // The line's time is the round's last movement on the player's main account.
        var lines = await history.ReadPageAsync(tai.Id, 0, 50, Ct);
        Assert.Equal(Assert.Single(await EntryTimesAsync(db, tai.Main, take: 1)), lines[0].At);
    }

    /// <summary>A round that moved nothing in the end — a lone stake balanced back whole, a void — shows no line: the client would print "-0".</summary>
    [Fact]
    public async Task A_round_that_netted_nothing_shows_no_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alone = await world.PlayerAsync(100_000, Ct);

        // Settled: nobody on Xỉu, the whole stake comes back.
        var balanced = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(balanced.Id, TaiXiuWorld.Bet(alone, TaiXiuSide.Tai, 3_000)), Ct);
        await world.MakeDueAsync(balanced.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, balanced.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, balanced.Id, Ct));

        // Voided: every stake refunded.
        var voided = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(voided.Id, TaiXiuWorld.Bet(alone, TaiXiuSide.Xiu, 2_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, voided.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, voided.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(alone.Main, Ct));
        Assert.Empty(await history.ReadPageAsync(alone.Id, 0, 50, Ct));
    }

    /// <summary>
    /// A nine (2, 2, 5): Xỉu, Đôi(2) and Tổng(9) win, Tài loses. Two requests — the second raises Tổng(9) to 3,000 — make one
    /// line, each gate summed, in gate order, in the words of the table (cc-common BTPopupHistory.ts:411-596).
    /// </summary>
    [Fact]
    public async Task A_sicbo_round_is_one_line_with_each_gate_summed_in_the_tables_words_and_the_dice_total()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(new SicboDice(2, 2, 5)), Ct);
        // Gates: 3 Tài, 4 Xỉu, 6 Đôi(2), 44 Tổng(9). A request names the player's TOTAL on each of its gates.
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (3, 1_000), (44, 1_000)));
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 2, (44, 3_000), (6, 1_000), (4, 2_000)));
        Assert.Equal(93_000, await world.BalanceAsync(player.Main, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.Empty(await history.ReadPageAsync(player.Id, 0, 50, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var balance = await world.BalanceAsync(player.Main, Ct);
        var net = balance - 100_000;
        Assert.True(net > 0);
        Assert.Equal(
            [("Sicbo", $"#SB{round.Gn} - Đặt Tài(1,000), Xỉu(2,000), Đôi(2)(1,000), Tổng(9)(3,000), Kết quả : 9 / XỈU, Thắng " + net.ToString("#,0", CultureInfo.InvariantCulture), net, balance)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>Nai, Nai, Cua: Nai 10,000 pays three times, Bầu is lost (BauCuaRoundStoreTests' own example), on Lộc Thú and on the classic table.</summary>
    [Theory]
    [InlineData(BauCuaWorld.GameId, "Bầu Cua Lộc Thú")]
    [InlineData(BauCuaWorld.ClassicGameId, "Bầu Cua")]
    public async Task A_bau_cua_round_is_one_line_with_its_animals_and_the_three_it_rolled(short game, string service)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, game);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, new BauCuaDice(BauCuaAnimal.Deer, BauCuaAnimal.Deer, BauCuaAnimal.Crab), Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, ((int)BauCuaAnimal.Gourd, 5_000), ((int)BauCuaAnimal.Deer, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(115_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [(service, $"#BC{round.Gn} - Đặt Nai(10,000), Bầu(5,000), Kết quả : Nai,Nai,Cua, Thắng 15,000", 15_000L, 115_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>The Dragon's black king against the Tiger's nine of hearts: Rồng and Rồng Đen win, Hổ is lost.</summary>
    [Fact]
    public async Task A_rong_ho_round_is_one_line_with_its_gates_and_the_gates_it_won()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, RongHoWorld.Deal("ks", "9h"), Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            RongHoWorld.Request(player, 1, (Games.RongHo.Gate.Tiger, 5_000), (Games.RongHo.Gate.Dragon, 10_000), (Games.RongHo.Gate.DragonBlack, 2_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // 10,000 x 2 + 2,000 x 4 = 28,000 back on 17,000.
        Assert.Equal(111_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Rồng Hổ", $"#RH{round.Gn} - Đặt Rồng(10,000), Hổ(5,000), Rồng Đen(2,000), Kết quả : Rồng, Rồng Đen, Thắng 11,000", 11_000L, 111_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>A panel cashed out at 1.50, a panel lost: 5,000 + 3,000 staked, 7,500 back.</summary>
    [Fact]
    public async Task An_aviator_round_is_one_line_with_what_it_staked_and_where_it_crashed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await Platform.Ledger.Tests.Aviator.AviatorWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(Platform.Ledger.Tests.Aviator.AviatorWorld.Bet(player, 1, 5_000, 150), Ct);
        await world.Store.PlaceBetAsync(Platform.Ledger.Tests.Aviator.AviatorWorld.Bet(player, 2, 3_000), Ct);
        await world.LiftAsync(lease, round.Id, 205, cancellationToken: Ct);
        await world.CrashAsync(lease, round.Id, Ct);

        Assert.Equal(
            [("Sun Phụng", $"#AV{round.Gn} - Cược 8,000, Kết quả : x2.05, Thua 500", -500L, 99_500L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>Two requests, three colours; the wheel on Red: 10,000 x 18 = 180,000 back on 13,000. A refunded round is no line.</summary>
    /// <summary>
    /// Two requests, three gates; the qilin from tile 1 to tile 10 (Lam, Chẵn): 30,000 + 2,000 back on 13,000. A refunded round is no
    /// line. Then a triple from tile 10 to tile 19 (Đỏ, Lẻ): 2,000 x 5 x 1.5 = 15,000 back.
    /// </summary>
    [Fact]
    public async Task A_qilin_round_is_one_line_with_its_gates_and_where_the_qilin_stopped()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (QilinGate.Blue, 10_000), (QilinGate.Even, 1_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (QilinGate.Red, 2_000)), Ct)).Taken);
        await world.CloseAndSettleAsync(lease, round.Id, QilinWorld.DiceTo(1, 10), Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Rest, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, refunded, (QilinGate.Purple, 4_000)), Ct)).Taken);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var triple = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, triple, (QilinGate.Red, 2_000)), Ct)).Taken);
        await world.CloseAndSettleAsync(lease, triple.Id, QilinWorld.DiceTo(10, 19, triple: true), Ct);

        Assert.Equal(132_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [
                ("Sun Lân", $"#KL{triple.Gn} - Đặt Đỏ(2,000), Kết quả : Đỏ, Lẻ, bộ ba, Thắng 13,000", 13_000L, 132_000L),
                ("Sun Lân", $"#KL{round.Gn} - Đặt Chẵn(1,000), Đỏ(2,000), Lam(10,000), Kết quả : Lam, Chẵn, Thắng 19,000", 19_000L, 119_000L),
            ],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    [Fact]
    public async Task A_sun_rong_round_is_one_line_with_its_colours_and_the_colour_the_wheel_stopped_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Games.SunRong.Gem.Red, 10_000), (Games.SunRong.Gem.White, 2_000)), Ct)).Taken);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Games.SunRong.Gem.Green, 1_000)), Ct)).Taken);
        await world.CloseAndSettleAsync(lease, round.Id, SunRongWorld.On(Games.SunRong.Gem.Red), Ct);
        await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Result, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        Assert.True((await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, refunded, (Games.SunRong.Gem.Blue, 4_000)), Ct)).Taken);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));

        Assert.Equal(267_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Sun Rồng", $"#SR{round.Gn} - Đặt Đỏ(10,000), Lục(1,000), Trắng(2,000), Kết quả : Đỏ, Thắng 167,000", 167_000L, 267_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>The Banker's natural 8 on two fours: Cái and Cái Đôi win, Con is lost — 43,500 back on 17,000.</summary>
    [Fact]
    public async Task A_baccarat_round_is_one_line_with_its_gates_and_the_gates_it_won()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BaccaratWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, BaccaratWorld.Deal("2c 3d", "4h 4s"), Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BaccaratWorld.Request(player, 1, (Games.Baccarat.Gate.Banker, 10_000), (Games.Baccarat.Gate.Player, 5_000), (Games.Baccarat.Gate.BankerPair, 2_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // 10,000 x 1.95 + 2,000 x 12 = 43,500 back on 17,000.
        Assert.Equal(126_500, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Baccarat", $"#BA{round.Gn} - Đặt Con(5,000), Cái(10,000), Cái Đôi(2,000), Kết quả : Cái, Cái Đôi, Thắng 26,500", 26_500L, 126_500L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>
    /// 17 comes: the straight pays 36 times, Lẻ twice. What the cancel took back is neither shown nor counted, and the line's net
    /// holds the whole round on the wallet: 5,000 out and back, then 3,000 + 2,000 out, 108,000 + 4,000 back.
    /// </summary>
    [Fact]
    public async Task A_roulette_round_is_one_line_with_the_gates_still_held_and_its_number()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 2, (18, 3_000), (RouletteWorld.Odd, 2_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, 17, Ct);

        Assert.Equal(207_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Roulette", $"#RL{round.Gn} - Đặt 17(3,000), Lẻ(2,000), Kết quả : 17, Thắng 107,000", 107_000L, 207_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>
    /// LUCKY picks BAR x100 and Cam on a 9: BAR 1,000 × 100, Cam 3,000 × 20 and Tài 2,000 × 2 — 164,000 back on 8,000, Xỉu lost. The
    /// gates in their order on the table's boxes, the light and the score in the rules pages' words.
    /// </summary>
    [Fact]
    public async Task A_xeng_round_is_one_line_with_its_gates_where_the_light_stopped_and_the_score()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XengWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-1", (Games.Xeng.Gate.Bar, 1_000), (Games.Xeng.Gate.Big, 2_000), (Games.Xeng.Gate.Small, 2_000)));
        await world.BetAsync(round.Id, Ct, XengWorld.Request(player, "c-2", (Games.Xeng.Gate.Orange, 3_000)));
        await world.CloseAndSettleOnAsync(lease, round.Id, Games.Xeng.RoundResult.Of(9, [Games.Xeng.Ring.LuckyCell, 6, 9]), Ct);

        Assert.Equal(256_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Xèng", $"#XG{round.Gn} - Đặt Tài(2,000), Xỉu(2,000), Cam(3,000), BAR(1,000), Kết quả : LUCKY (BAR x100, Cam) - 9 Tài, Thắng 156,000", 156_000L, 256_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>A round whose every bet was taken back moved nothing: no line, whatever the ball did.</summary>
    [Fact]
    public async Task A_roulette_round_cancelled_whole_has_no_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RouletteWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, Ct);
        await world.BetAsync(round.Id, Ct, RouletteWorld.Request(player, 1, (RouletteWorld.Red, 5_000)));
        await world.Store.CancelBetsAsync(RouletteWorld.Cancel(round.Id, player), Ct);
        await world.CloseAndSettleOnAsync(lease, round.Id, 1, Ct);

        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Empty(Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>Four red: 4 Đỏ and Chẵn win, Lẻ loses (XocDiaRoundStoreTests' own example) — 178,200 back on 30,000.</summary>
    [Fact]
    public async Task A_xoc_dia_round_is_one_line_with_its_doors_and_its_result_in_the_tables_words()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (5, 10_000), (0, 10_000), (2, 10_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(1_148_200, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(
            [("Xóc Dĩa Tứ Linh", $"#XD{round.Gn} - Đặt 4 Đỏ(10,000), Chẵn(10,000), Lẻ(10,000), Kết quả : Chẵn/4 Đỏ, Thắng 148,200", 148_200L, 1_148_200L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>
    /// Two white, two red is "Sấp Đôi" only on a table that has that door (XocDiaFullScreenGameView.ts:717,
    /// XocDiaTuLinhGameView.ts:886-903): Tứ Linh's Hoa Chu Tước and Hải Huyền Vũ; not Hoàng Kim Long, Phong Bạch Hổ, nor
    /// the classic game's six doors.
    /// </summary>
    [Theory]
    [InlineData(XocDiaWorld.GameId, XocDiaWorld.HoaChuTuoc, "Xóc Dĩa Tứ Linh", "Chẵn/Sấp Đôi")]
    [InlineData(XocDiaWorld.GameId, XocDiaWorld.HaiHuyenVu, "Xóc Dĩa Tứ Linh", "Chẵn/Sấp Đôi")]
    [InlineData(XocDiaWorld.GameId, XocDiaWorld.HoangKimLong, "Xóc Dĩa Tứ Linh", "Chẵn")]
    [InlineData(XocDiaWorld.GameId, XocDiaWorld.PhongBachHo, "Xóc Dĩa Tứ Linh", "Chẵn")]
    [InlineData(XocDiaWorld.ClassicGameId, (short)0, "Xóc Dĩa", "Chẵn")]
    [InlineData(XocDiaWorld.ClassicGameId, (short)5, "Xóc Dĩa", "Chẵn")]
    public async Task Two_white_coins_are_named_sap_doi_only_where_the_table_has_that_door(short game, short room, string service, string result)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = game == XocDiaWorld.GameId
            ? await XocDiaWorld.CreateAsync(db, Ct)
            : await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.BettingAsync(lease, room, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(player, (5, 1_000)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(
            [(service, $"#XD{round.Gn} - Đặt Lẻ(1,000), Kết quả : {result}, Thua 1,000", -1_000L, 99_000L)],
            Lines(await history.ReadPageAsync(player.Id, 0, 50, Ct)));
    }

    /// <summary>
    /// A card round (CardTableSettleTests' own example): the hold goes to the table's stack and comes back with the net — the
    /// line is the net alone, and the client names no result there.
    /// </summary>
    [Fact]
    public async Task A_card_round_is_one_line_with_its_stake_and_its_net_once_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var history = new GameHistory(db.App);
        var (ann, bob) = (await world.PlayerAsync(500_000), await world.PlayerAsync(300_000));
        var (_, round) = await world.HeldAsync(ann, bob);

        // Held: the hold left the main account, the round has not ended.
        Assert.Empty(await history.ReadPageAsync(ann.Id, 0, 50, Ct));

        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(round, collected: 7_000, -7_000, 7_000), Ct));

        Assert.Equal(
            [("Tiến Lên MN", $"#TL{round} - Cược bàn 1,000, Thua 7,000", -7_000L, 493_000L)],
            Lines(await history.ReadPageAsync(ann.Id, 0, 50, Ct)));
        Assert.Equal(
            [("Tiến Lên MN", $"#TL{round} - Cược bàn 1,000, Thắng 6,860", 6_860L, 306_860L)],
            Lines(await history.ReadPageAsync(bob.Id, 0, 50, Ct)));
    }

    /// <summary>
    /// Each card game on the tables is named as its client names it (textclient.ts:311 sam_name, :271 binh_name, :266
    /// lieng_name; AloneInvitePopup.ts:132 Poker); a card game the history does not know yet is "Game bài", never a blank.
    /// </summary>
    [Theory]
    [InlineData(1, "Tiến Lên MN")]
    [InlineData(2, "Sâm Lốc")]
    [InlineData(4, "Mậu Binh")]
    [InlineData(5, "Liêng")]
    [InlineData(6, "Poker")]
    [InlineData(7, "Xì Tố")]
    [InlineData(8, "Phỏm")]
    [InlineData(3, "Game bài")]
    public void A_card_game_is_named_by_its_clients_name_in_the_history(long gameId, string service)
    {
        Assert.Equal(service, HistoryWords.ServiceOf(gameId));
    }

    // ---- Rounds only, the order, the page ----

    /// <summary>
    /// "Lịch sử chơi = lịch sử cược" (the owner, 2026-10-18): moves of the safe, the coins the test gave, a transfer are no
    /// lines — the rounds alone, newest first, each with the balance its own last movement left.
    /// </summary>
    [Fact]
    public async Task Only_rounds_are_lines_newest_first_and_a_page_is_a_slice_of_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var safe = SafeOf(db);
        await MoveAsync(safe, tai, SafeMove.Deposit, 3_000);
        await MoveAsync(safe, tai, SafeMove.Withdrawal, 1_000);
        await db.Ledger.PostAsync(Commands.Transfer("history:test:move-1", tai.Main, xiu.Main, 250), Ct);
        var first = await PlayAsync(world, lease, tai, xiu);
        await MoveAsync(safe, tai, SafeMove.Deposit, 500);
        var second = await PlayAsync(world, lease, tai, xiu);
        var third = await PlayAsync(world, lease, tai, xiu);

        // Tài: 100,000 − 3,000 + 1,000 − 250 = 97,750, then +2,940 a round — and 500 into the safe after the first.
        var all = Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct));
        Assert.Equal([TaiWon(third, 106_070), TaiWon(second, 103_130), TaiWon(first, 100_690)], all);
        Assert.Equal(
            [XiuLost(third, 91_250), XiuLost(second, 94_250), XiuLost(first, 97_250)],
            Lines(await history.ReadPageAsync(xiu.Id, 0, 50, Ct)));

        Assert.Equal(all[1..3], Lines(await history.ReadPageAsync(tai.Id, 1, 2, Ct)));
        Assert.Equal(all[2..], Lines(await history.ReadPageAsync(tai.Id, 2, 5, Ct)));
        Assert.Empty(await history.ReadPageAsync(tai.Id, 3, 5, Ct));
        Assert.Empty(await history.ReadPageAsync(9_999_999, 0, 5, Ct));
    }

    /// <summary>The read goes on, batch after batch, past what is no round: a round behind 520 moves of the safe is found.</summary>
    [Fact]
    public async Task A_read_longer_than_one_batch_goes_on_into_the_next()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(1_000_000, Ct);
        var xiu = await world.PlayerAsync(1_000_000, Ct);
        var round = await PlayAsync(world, lease, tai, xiu);
        var safe = SafeOf(db);
        for (var i = 0; i < 520; i++)
        {
            await MoveAsync(safe, tai, SafeMove.Deposit, 1);
        }

        Assert.Equal([TaiWon(round, 1_002_940)], Lines(await new GameHistory(db.App).ReadPageAsync(tai.Id, 0, 50, Ct)));
    }

    // ---- The keep time and the clearing ----

    [Fact]
    public async Task The_keep_time_is_15_minutes_until_the_player_sets_one_of_the_four()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var players = new TaiXiuWorld(db);
        var player = await players.PlayerAsync(0, Ct);
        var other = await players.PlayerAsync(0, Ct);
        var history = new GameHistory(db.App);

        Assert.Equal(15, await history.ReadKeepMinutesAsync(player.Id, Ct));
        await history.SetKeepMinutesAsync(player.Id, 60, Ct);
        Assert.Equal(60, await history.ReadKeepMinutesAsync(player.Id, Ct));
        await history.SetKeepMinutesAsync(player.Id, 0, Ct);
        Assert.Equal(0, await history.ReadKeepMinutesAsync(player.Id, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => history.SetKeepMinutesAsync(player.Id, 7, Ct));
        Assert.Equal(0, await history.ReadKeepMinutesAsync(player.Id, Ct));
        Assert.Equal(15, await history.ReadKeepMinutesAsync(other.Id, Ct));

        // A clearing leaves the keep time as it was, and a keep time set after a clearing leaves the clearing.
        await history.HideAllAsync(other.Id, Ct);
        Assert.Equal(15, await history.ReadKeepMinutesAsync(other.Id, Ct));
        await history.SetKeepMinutesAsync(other.Id, 2, Ct);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.player_setting WHERE player_id = {other.Id} AND history_hidden_before IS NOT NULL AND history_keep_minutes = 2"));
    }

    /// <summary>
    /// The window is the keep time: a round that ended half a minute inside it is shown, half a minute outside it is not. The
    /// entries' times are moved back as the OWNER — the hour cannot be waited for.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(15)]
    [InlineData(60)]
    public async Task A_round_is_shown_for_the_keep_time_and_no_longer(int keep)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        if (keep != 15)
        {
            await history.SetKeepMinutesAsync(tai.Id, keep, Ct);
        }

        await PlayAsync(world, lease, tai, xiu);
        var first = await LastPositionAsync(db, tai.Main);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(keep + 5), after: 0, through: first);
        await PlayAsync(world, lease, tai, xiu);
        var second = await LastPositionAsync(db, tai.Main);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(keep + 0.5), after: first, through: second);
        var shown = await PlayAsync(world, lease, tai, xiu);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(keep - 0.5), after: second, through: await LastPositionAsync(db, tai.Main));
        var newest = await PlayAsync(world, lease, tai, xiu);

        Assert.Equal([TaiWon(newest, 111_760), TaiWon(shown, 108_820)], Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct)));
    }

    /// <summary>"0 phút": the history keeps nothing in view, not even a round that ended a moment ago.</summary>
    [Fact]
    public async Task A_keep_time_of_0_shows_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        await history.SetKeepMinutesAsync(tai.Id, 0, Ct);
        await PlayAsync(world, lease, tai, xiu);

        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));
    }

    /// <summary>
    /// An entry's time is its transaction's START: a transaction that began earlier may take its place in the account after
    /// one that began later. The read goes on a minute past the window, so such an entry does not end it early.
    /// </summary>
    [Fact]
    public async Task An_older_entry_placed_after_a_newer_one_does_not_end_the_read_early()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var funded = await LastPositionAsync(db, tai.Main);
        var round = await PlayAsync(world, lease, tai, xiu);
        var played = await LastPositionAsync(db, tai.Main);
        await MoveAsync(SafeOf(db), tai, SafeMove.Deposit, 1_000);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(30), after: 0, through: funded);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(14.5), after: funded, through: played);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(15.5), after: played, through: await LastPositionAsync(db, tai.Main));

        Assert.Equal([TaiWon(round, 102_940)], Lines(await new GameHistory(db.App).ReadPageAsync(tai.Id, 0, 50, Ct)));
    }

    /// <summary>A round is shown when it ENDED within the window, with everything it moved — a bet placed before the window too.</summary>
    [Fact]
    public async Task A_round_that_ended_within_the_keep_time_shows_its_whole_net_even_if_its_bet_is_older()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);
        // The coins given (position 1) forty minutes ago, the bet (position 2) twenty.
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(40), after: 0, through: 1);
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(20), after: 1, through: 2);

        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal([TaiWon(round, 102_940)], Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct)));
    }

    /// <summary>A round whose last movement is before the window shows no line, however its older movements are read.</summary>
    [Fact]
    public async Task A_round_that_ended_before_the_keep_time_shows_no_line()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var round = await PlayAsync(world, lease, tai, xiu);

        // Every movement fifteen and a half minutes ago: past the default window, within the minute the read goes on.
        await AgeAsync(db, tai.Main, TimeSpan.FromMinutes(15.5), after: 0, through: await LastPositionAsync(db, tai.Main));
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));

        await history.SetKeepMinutesAsync(tai.Id, 60, Ct);
        Assert.Equal([TaiWon(round, 102_940)], Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct)));
    }

    /// <summary>"Xoá lịch sử": no round that ended before it is shown again — the ledger keeps them all — and one after it is.</summary>
    [Fact]
    public async Task Clearing_hides_every_round_before_it_and_shows_one_that_ends_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var history = new GameHistory(db.App);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var tai = await world.PlayerAsync(100_000, Ct);
        var xiu = await world.PlayerAsync(100_000, Ct);
        var first = await PlayAsync(world, lease, tai, xiu);

        await history.HideAllAsync(tai.Id, Ct);
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));

        var second = await PlayAsync(world, lease, tai, xiu);
        Assert.Equal([TaiWon(second, 105_880)], Lines(await history.ReadPageAsync(tai.Id, 0, 50, Ct)));

        // Cleared again: the newer clearing counts. The other player's history is its own.
        await history.HideAllAsync(tai.Id, Ct);
        Assert.Empty(await history.ReadPageAsync(tai.Id, 0, 50, Ct));
        Assert.Equal([XiuLost(second, 94_000), XiuLost(first, 97_000)], Lines(await history.ReadPageAsync(xiu.Id, 0, 50, Ct)));
        Assert.Equal(2L, await db.ScalarAsync<long>(
            $"SELECT count(DISTINCT t.reference_id) FROM ledger.entry AS e JOIN ledger.transaction AS t ON t.id = e.transaction_id WHERE e.account_id = {tai.Main.Value} AND t.reference_kind = 2"));
    }

    // ---- Helpers ----

    private static (string Service, string Description, long Change, long Balance) TaiWon(RoundRecord round, long balance) =>
        (TaiXiu, $"#TX{round.Sid} - Đặt Tài(6,000), Hoàn 3,000, Kết quả : 2-5-6(Tài), Thắng 2,940", 2_940L, balance);

    private static (string Service, string Description, long Change, long Balance) XiuLost(RoundRecord round, long balance) =>
        (TaiXiu, $"#TX{round.Sid} - Đặt Xỉu(3,000), Kết quả : 2-5-6(Tài), Thua 3,000", -3_000L, balance);

    private static (string Service, string Description, long Change, long Balance)[] Lines(IEnumerable<HistoryLine> lines) =>
        [.. lines.Select(line => (line.Service, line.Description, line.Change, line.Balance))];

    /// <summary>
    /// One Tài Xỉu round, settled now: Tài 6,000 against Xỉu 3,000 and 13 — Tài nets +2,940 (3,000 balanced back, 5,940 paid),
    /// Xỉu −3,000.
    /// </summary>
    private static async Task<RoundRecord> PlayAsync(TaiXiuWorld world, TaiXiuLease lease, TestPlayer tai, TestPlayer xiu)
    {
        var round = await world.OpenAsync(lease, Ct);
        var bets = await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, TaiXiuSide.Tai, 6_000), TaiXiuWorld.Bet(xiu, TaiXiuSide.Xiu, 3_000)), Ct);
        Assert.Equal(2, bets.Taken.Count);
        await world.MakeDueAsync(round.Id, Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Thirteen, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        return round;
    }

    private static PlayerSafe SafeOf(TestDatabase db) => new(db.App, db.Ledger, TimeProvider.System, NullLogger<PlayerSafe>.Instance);

    private static async Task MoveAsync(PlayerSafe safe, TestPlayer player, SafeMove move, long amount) =>
        Assert.IsType<SafeMoveOutcome.Moved>(await safe.MoveAsync(player.Id, move, amount, Guid.NewGuid(), Ct));

    /// <summary>The times of the account's newest entries, newest first.</summary>
    private static async Task<DateTimeOffset[]> EntryTimesAsync(TestDatabase db, AccountId account, int take)
    {
        await using var command = db.Admin.CreateCommand("SELECT created_at FROM ledger.entry WHERE account_id = $1 ORDER BY account_seq DESC LIMIT $2");
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = account.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = take });
        var times = new List<DateTimeOffset>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            times.Add(reader.GetFieldValue<DateTimeOffset>(0));
        }

        return [.. times];
    }

    /// <summary>The position of the account's newest entry.</summary>
    private static Task<long> LastPositionAsync(TestDatabase db, AccountId account) =>
        db.ScalarAsync<long>($"SELECT max(account_seq) FROM ledger.entry WHERE account_id = {account.Value}");

    /// <summary>
    /// Dates the account's entries past position <paramref name="after"/> up to <paramref name="through"/>
    /// <paramref name="ago"/> before now, as the OWNER with the triggers off: the ledger lets nobody else touch an entry.
    /// </summary>
    private static async Task AgeAsync(TestDatabase db, AccountId account, TimeSpan ago, long after, long through)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var update = new NpgsqlCommand(
            "UPDATE ledger.entry SET created_at = clock_timestamp() - $4 WHERE account_id = $1 AND account_seq > $2 AND account_seq <= $3",
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = account.Value });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = after });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = through });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Interval, Value = ago });
            Assert.Equal(through - after, await update.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>
    /// A shared jackpot's pop shared into a wallet is a line of the history: "Nổ hũ" and the gate it popped on, after the round's
    /// code. Every game with a code for its pops names the gate its asker writes — Aviator's gate 0 too, whose missing words threw
    /// and took the player's whole history popup with them (production had such a pop, 2026-11-06).
    /// </summary>
    [Theory]
    [InlineData(16, 2)]
    [InlineData(12, 3)]
    [InlineData(14, 0)]
    [InlineData(9, 0)]
    [InlineData(507, 1)]
    [InlineData(427, 17)]
    [InlineData(506, 0)]
    [InlineData(4156, 6)]
    [InlineData(4158, 8)]
    [InlineData(501, 1)]
    [InlineData(501, 7)]
    [InlineData(508, 0)]
    [InlineData(508, 6)]
    public void Every_game_with_a_code_for_its_pops_names_the_gate_it_pops_on(short gameId, short gate)
    {
        Assert.NotEqual("Game bài", HistoryWords.ServiceOf(gameId));
        Assert.NotEmpty(HistoryWords.RoundCode(gameId));
        Assert.NotEmpty(HistoryWords.JackpotGate(gameId, gate));
    }
}
