using Games.BauCua;
using Games.Keno.TwentyOfEighty;
using Games.LoDe;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.BatMon;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.LoDe;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.TamHoa;
using Platform.Ledger.Tests.XiDach;
using Platform.Ledger.Tests.XocDia;
using TaiXiuDice = Games.TaiXiu.Dice;
using TaiXiuSide = Games.TaiXiu.Side;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The generation-B all-games history's "Huỷ" (ticket C, C2b; docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9) against real PostgreSQL, as the
/// runtime role, every round voided through its game's own store (its VoidRefund, never a row written by hand): a round voided and refunded
/// is a line of its own (<see cref="HistoryEnd.Voided"/>) with what was put in, a net of 0, no result and the balance its refund left; a Tài Xỉu
/// bet whose whole stake came back by balancing is <see cref="HistoryEnd.WhollyRefunded"/> (the lead, C2b Q2); a void not over yet is no line;
/// and the quests and the popup never count a voided round (C3b: settled rounds alone).
/// </summary>
public sealed class AllGamesVoidedHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private const short LoDeMd5Game = 2303;

    /// <summary>Lô 2 số: the client's betTypeId 1 (V680, SC:32-56).</summary>
    private const short LoTwoDigits = 1;

    /// <summary>Xóc Đĩa's Chẵn (Games.XocDia Gate, eid 2).</summary>
    private const int Even = 2;

    /// <summary>Tài: 2 + 5 + 6 = 13.</summary>
    private static readonly TaiXiuDice Thirteen = new(2, 5, 6);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round of each generation-B family voided and refunded, one after another — Tài Xỉu, Bát Môn, Tam Hoa, Keno 2415, Lô Đề MD5,
    /// Xóc Đĩa 2009, Bầu Cua 2012, a live table (321) and Xì Dách: each a line, newest first, voided, its stake what was put in, a net of 0, no
    /// result, the balance after it the whole funds again. A Tài Xỉu bet alone on its side, its whole stake back by balancing: wholly
    /// refunded. A round frozen to void, not refunded yet: no line. The quests count the settled round alone; the popup none of them.
    /// </summary>
    [Fact]
    public async Task A_voided_round_of_each_family_is_a_line_of_its_stake_netting_nothing_and_no_quest_counts_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var taiXiu = new TaiXiuWorld(db);
        var batMon = await BatMonWorld.CreateAsync(db, Ct);
        var tamHoa = await TamHoaWorld.CreateAsync(db, Ct);
        var keno = await KenoTwentyOfEightyWorld.CreateAsync(db, Ct);
        var loDe = await LoDeWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(LoDeMd5Game, open: true, "the tests", "open for the tests", Ct));
        var xocDia = await XocDiaWorld.CreateAsync(db, Ct);
        var bauCua = await BauCuaWorld.CreateAsync(db, Ct);
        var live = await LiveWorld.CreateAsync(db, Ct);
        var xiDach = await XiDachWorld.CreateAsync(db, Ct);
        var me = await taiXiu.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var voided = new List<(short Kind, long Id, short Game, long Stake)>();

        // Tài Xỉu 100: Tài 2,000, frozen and refunded.
        var taiXiuLease = await taiXiu.LeaseAsync(cancellationToken: Ct);
        var taiXiuRound = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(taiXiuRound.Id, TaiXiuWorld.Bet(me, TaiXiuSide.Tai, 2_000)), Ct);
        Assert.True(await taiXiu.Store.FreezeForVoidAsync(taiXiuLease, taiXiuRound.Id, Ct));
        Assert.True(await taiXiu.Store.VoidAsync(taiXiuLease, taiXiuRound.Id, Ct));
        voided.Add((LedgerReferenceKind.GameRound, taiXiuRound.Id, 100, 2_000));

        // Bát Môn 601: gate 6 4,000.
        var batMonLease = await batMon.LeaseAsync(cancellationToken: Ct);
        var batMonRound = await batMon.OpenAsync(batMonLease, Ct);
        await batMon.TakeAsync(batMonRound.Id, me, Ct, (6, 4_000));
        Assert.True(await batMon.Store.FreezeForVoidAsync(batMonLease, batMonRound.Id, Ct));
        Assert.True(await batMon.Store.VoidAsync(batMonLease, batMonRound.Id, Ct));
        voided.Add((LedgerReferenceKind.BatMonRound, batMonRound.Id, 601, 4_000));

        // Tam Hoa 602: gate 2 3,000.
        var tamHoaLease = await tamHoa.LeaseAsync(cancellationToken: Ct);
        var tamHoaRound = await tamHoa.OpenAsync(tamHoaLease, Ct);
        await tamHoa.TakeAsync(tamHoaRound.Id, me, Ct, (2, 3_000));
        Assert.True(await tamHoa.Store.FreezeForVoidAsync(tamHoaLease, tamHoaRound.Id, Ct));
        Assert.True(await tamHoa.Store.VoidAsync(tamHoaLease, tamHoaRound.Id, Ct));
        voided.Add((LedgerReferenceKind.TamHoaRound, tamHoaRound.Id, 602, 3_000));

        // Keno 2415: Tài 5,000.
        var kenoLease = await keno.LeaseAsync(cancellationToken: Ct);
        var kenoRound = await keno.OpenAsync(kenoLease, Ct);
        await keno.TakeAsync(kenoRound.Id, me, TwentyOfEightyBetType.Big, 5_000, Ct);
        Assert.True(await keno.Store.FreezeForVoidAsync(kenoLease, kenoRound.Id, Ct));
        Assert.True(await keno.Store.VoidAsync(kenoLease, kenoRound.Id, Ct));
        voided.Add((LedgerReferenceKind.KenoTwentyOfEightyRound, kenoRound.Id, 2415, 5_000));

        // Lô Đề MD5, stream 1: a lô 2 số on "75", 27 numbers of 1,000 — the draw voided while open, every ticket's cost given back.
        var loDeLease = await loDe.LeaseAsync(LoDeMd5Game, cancellationToken: Ct);
        var draw = (await new LoDeMd5Store(db.App).OpenAsync(loDeLease, PlanOf(901, "1"), new Games.LoDe.CryptoRandomSource(), leversOn: false, Ct))!.Draw;
        Assert.True((await loDe.Store.SellAsync(
            new LoDeTicketOrder(Guid.NewGuid(), LoDeMd5Game, draw.Id, me.Id, me.LoginId, LoTwoDigits, ["75"], 1_000, 27_000), Ct)).IsSold);
        Assert.True(await loDe.Store.VoidAsync(loDeLease, draw.Id, Ct));
        voided.Add((LedgerReferenceKind.LoDeDraw, draw.Id, LoDeMd5Game, 27_000));

        // Xóc Đĩa 2009: Chẵn 5,000.
        var xocDiaLease = await xocDia.LeaseAsync(cancellationToken: Ct);
        var xocDiaRound = await xocDia.BettingAsync(xocDiaLease, XocDiaWorld.Table100, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(0)), Ct);
        await xocDia.BetAsync(xocDiaRound.Id, Ct, XocDiaWorld.Request(me, (Even, 5_000)));
        Assert.True(await xocDia.Store.FreezeForVoidAsync(xocDiaLease, xocDiaRound.Id, Ct));
        Assert.True(await xocDia.Store.VoidAsync(xocDiaLease, xocDiaRound.Id, Ct));
        voided.Add((LedgerReferenceKind.XocDiaRound, xocDiaRound.Id, XocDiaWorld.GameId, 5_000));

        // Bầu Cua 2012: Nai 10,000.
        var bauCuaLease = await bauCua.LeaseAsync(cancellationToken: Ct);
        var bauCuaRound = await bauCua.BettingAsync(bauCuaLease, new Dice(Animal.Deer, Animal.Deer, Animal.Crab), Ct);
        await bauCua.BetAsync(bauCuaRound.Id, Ct, BauCuaWorld.Request(me, 1, ((int)Animal.Deer, 10_000)));
        Assert.True(await bauCua.Store.FreezeForVoidAsync(bauCuaLease, bauCuaRound.Id, Ct));
        Assert.True(await bauCua.Store.VoidAsync(bauCuaLease, bauCuaRound.Id, Ct));
        voided.Add((LedgerReferenceKind.BauCuaRound, bauCuaRound.Id, BauCuaWorld.GameId, 10_000));

        // A live table (321): its gate A 7,000, closed, voided by the operator.
        var liveLease = await live.LeaseAsync(cancellationToken: Ct);
        var liveRound = await live.OpenAsync(liveLease, 1, Ct);
        await live.BetAsync(liveRound.Id, Ct, LiveWorld.Request(me, (LiveWorld.A, 7_000)));
        await live.CloseAsync(liveLease, liveRound.Id, Ct);
        Assert.True(await live.Store.VoidByOperatorAsync(liveRound.Id, "the tests", Ct));
        voided.Add((LedgerReferenceKind.LiveRound, liveRound.Id, LiveWorld.GameId, 7_000));

        // Xì Dách: the main bet 6,000, voided before the deal.
        var xiDachLease = await xiDach.LeaseAsync(cancellationToken: Ct);
        var table = await xiDach.PublicTableAsync(cancellationToken: Ct);
        Assert.True((await xiDach.Store.SitAsync(table, me.Id, Funds, Ct)).Answer.IsDone);
        var xiDachRound = await xiDach.BettingAsync(xiDachLease, table, Ct);
        Assert.True((await xiDach.BetAsync(xiDachRound, table, me, XiDachWorld.Command(), XiDachWorld.MainBet(6_000))).IsDone);
        Assert.True(await xiDach.Store.VoidAsync(xiDachLease, xiDachRound, Ct));
        voided.Add((LedgerReferenceKind.XiDachRound, xiDachRound, XiDachWorld.GameId, 6_000));

        // Tài Xỉu 100 again: alone on Tài, settled — the whole 3,000 back by balancing.
        var alone = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(alone.Id, TaiXiuWorld.Bet(me, TaiXiuSide.Tai, 3_000)), Ct);
        await taiXiu.MakeDueAsync(alone.Id, Ct);
        Assert.True(await taiXiu.Store.CloseAsync(taiXiuLease, alone.Id, Thirteen, Ct));
        Assert.True(await taiXiu.Store.SettleAsync(taiXiuLease, alone.Id, Ct));

        // And a round frozen to void, its refund not run yet: its stake is out, no line.
        var frozen = await taiXiu.OpenAsync(taiXiuLease, Ct);
        await taiXiu.Store.PostBetBatchAsync(TaiXiuWorld.Batch(frozen.Id, TaiXiuWorld.Bet(me, TaiXiuSide.Xiu, 1_000)), Ct);
        Assert.True(await taiXiu.Store.FreezeForVoidAsync(taiXiuLease, frozen.Id, Ct));
        Assert.Equal(Funds - 1_000, await taiXiu.BalanceAsync(me.Main, Ct));

        var page = await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct);
        Assert.Equal(voided.Count + 1, page.Total);
        var wholly = page.Lines[0];
        Assert.Equal(
            (LedgerReferenceKind.GameRound, alone.Id, HistoryEnd.WhollyRefunded, 0L, 0L, (long?)Funds, "Đặt Tài(3,000), Hoàn 3,000", (string?)"2-5-6(Tài)"),
            (wholly.Kind, wholly.Id, wholly.End, wholly.Stake, wholly.Net, wholly.BalanceAfter, wholly.Played, wholly.Result));
        Assert.Equal(
            Enumerable.Reverse(voided).Select(round => (round.Kind, round.Id, round.Game, HistoryEnd.Voided, round.Stake, 0L, (long?)Funds, (string?)null)),
            page.Lines.Skip(1).Select(line => (line.Kind, line.Id, line.Game, line.End, line.Stake, line.Net, line.BalanceAfter, line.Result)));
        Assert.All(page.Lines.Skip(1), line => Assert.StartsWith("Đặt ", line.Played, StringComparison.Ordinal));

        // The quests (C3b): the settled round alone — a voided one is no round played. The balancing's refund is a round played all the same,
        // and staked nothing: 3,000 placed, 0 of it played (ticket 06, package 1b).
        var ended = await history.ReadEndedRoundsAsync(me.Id, from, new HashSet<(short, long)>(), Ct);
        Assert.Equal(
            [(LedgerReferenceKind.GameRound, alone.Id, 3_000L, 0L)],
            ended.Select(round => (round.Kind, round.Id, round.Placed, round.Stake)));
        // The popup: none (every one netted to nothing).
        Assert.Empty(await history.ReadPageAsync(me.Id, 0, 50, Ct));
    }

    /// <summary>
    /// Aviator voided in flight (the lead, C2b Q3): a round of the player's with a bet cashed out before the void kept its win — told by its
    /// net, not voided, and with no result (the bird never crashed); a round whose every bet was refunded is voided. A hold-model card round
    /// voided (Q8): its line voided, the table's stake, the balance after its hold came back. A table-stack round voided moves no money: no line.
    /// </summary>
    [Fact]
    public async Task An_aviator_void_after_a_cash_out_is_told_by_its_net_and_a_card_rounds_void_by_its_hold_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var aviator = await AviatorWorld.CreateAsync(db, Ct);
        var me = await aviator.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var lease = await aviator.LeaseAsync(cancellationToken: Ct);

        // Two bets, one cashed out in flight, then the round frozen for a drain and voided: the other bet refunded.
        var flown = await aviator.OpenAsync(lease, Ct);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 1, 10_000), Ct)).Refusal);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 2, 5_000), Ct)).Refusal);
        await aviator.LiftAsync(lease, flown.Id, 900, flownMs: 12_000, Ct);
        var cashed = await aviator.Store.CashOutAsync(me.Id, 1, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, cashed.Fate);
        var won = cashed.Won!.Value;
        Assert.True(await aviator.Store.FreezeForDrainAsync(lease, flown.Id, Ct));
        Assert.True(await aviator.Store.VoidAsync(lease, flown.Id, Ct));
        var afterFlown = await aviator.BalanceAsync(me.Main, Ct);
        Assert.Equal(Funds - 10_000 + won, afterFlown);

        // One bet, refunded whole (the next round may open once the last one's time is behind it).
        await aviator.ShiftAsync(flown.Id, TimeSpan.FromSeconds(60), Ct);
        var drained = await aviator.OpenAsync(lease, Ct);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 1, 3_000), Ct)).Refusal);
        Assert.True(await aviator.Store.FreezeForDrainAsync(lease, drained.Id, Ct));
        Assert.True(await aviator.Store.VoidAsync(lease, drained.Id, Ct));

        Assert.Equal(
            [
                (drained.Id, HistoryEnd.Voided, 3_000L, 0L, (long?)afterFlown, (string?)null),
                // The staked column is the bet that played; the 5,000 the void gave back is off it (ticket 06, item 1).
                (flown.Id, HistoryEnd.Settled, 10_000L, won - 10_000, (long?)afterFlown, null),
            ],
            (await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines.Select(line => (line.Id, line.End, line.Stake, line.Net, line.BalanceAfter, line.Result)));

        // A hold-model card round (Tiến Lên's model), voided: the table's stake, a net of 0, the main balance its hold came back to.
        await using var holdDb = await fixture.CreateDatabaseAsync();
        var holds = await CardTableWorld.CreateAsync(holdDb);
        var (cho, dan) = (await holds.PlayerAsync(500_000), await holds.PlayerAsync(300_000));
        var (_, held) = await holds.HeldAsync(cho, dan);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await holds.Store.VoidAsync(held, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var holdLine = Assert.Single((await new GameHistory(holdDb.App).ReadAllGamesAsync(cho.Id, from, 0, 50, Ct)).Lines);
        Assert.Equal(
            (LedgerReferenceKind.TableRound, held, HistoryEnd.Voided, 1_000L, 0L, (long?)500_000),
            (holdLine.Kind, holdLine.Id, holdLine.End, holdLine.Stake, holdLine.Net, holdLine.BalanceAfter));

        // A table-stack round (Liêng's model), voided: nothing moved, no line — the buy-ins are none either.
        await using var stackDb = await fixture.CreateDatabaseAsync();
        var stacks = await CardTableStackWorld.CreateAsync(stackDb);
        var (ann, bob) = (await stacks.PlayerAsync(), await stacks.PlayerAsync());
        var (stackTable, rows) = await stacks.TableOfAsync(ann, bob);
        await stacks.BuyAsync(stackTable, rows[0], 0, ann, 0, 50_000);
        await stacks.BuyAsync(stackTable, rows[1], 1, bob, 0, 30_000);
        var (stackRound, _) = await stacks.DealtAsync(stackTable, ann, bob);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(
            await stacks.Store.VoidAsync(stackRound, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        Assert.Equal(0, (await new GameHistory(stackDb.App).ReadAllGamesAsync(ann.Id, from, 0, 50, Ct)).Total);
    }

    /// <summary>A draw of the stream (its minutes) of 16 December 2026, open since a second ago.</summary>
    private static LoDeDrawPlan PlanOf(int sequence, string stream)
    {
        var opens = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(1);
        var closes = opens + TimeSpan.FromMinutes(int.Parse(stream, System.Globalization.CultureInfo.InvariantCulture));
        return new LoDeDrawPlan(stream, DrawStreamSchedule.KeyOf(new DateOnly(2026, 12, 16), sequence), new DateOnly(2026, 12, 16), Region.North, opens, closes, closes);
    }
}
