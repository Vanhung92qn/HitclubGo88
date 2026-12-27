using System.Text.Json;
using Games.BauCua;
using Games.BauCua.Bonus;
using Games.Plinko;
using Games.Slots;
using Games.Slots.ThanTai;
using Games.XocDia.SevenGates;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.BauCua.Bonus;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;
using Platform.Ledger.Tests.Plinko;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.XocDia;
using XocDiaGate = Games.XocDia.Gate;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// What a line of the generation-B all-games history tells beyond its words (<see cref="AllGamesLine.Detail"/>; ticket C, C2b-2;
/// docs/cong/go88/HOP-DONG-DANG-NHAP.md §4.9) against real PostgreSQL, as the runtime role, each round played through its game's own store:
/// the facts the client's cell for that game reads — a slot spin's lines played and paid, an Aviator round's number and the best rate the
/// player cashed out at, a gated round's stake on each gate and its faces (none when voided), a live round's gates and the result its source
/// told, a Bầu Cua Bonus round as its own history reads it, and a jackpot pop's round and gate. The wire words are the dialect's (Api tests).
/// </summary>
public sealed class AllGamesDetailHistoryTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private const short ThanTai = SlotMachines.ThanTaiWildPopsGid;

    /// <summary>Line 0, the middle row, five Wilds; the rows above and below Q K J J J.</summary>
    private static readonly short[] FiveWildsGrid =
    [
        ThanTaiGrid.Queen, ThanTaiGrid.King, ThanTaiGrid.Jack, ThanTaiGrid.Jack, ThanTaiGrid.Jack,
        ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild, ThanTaiGrid.Wild,
        ThanTaiGrid.Queen, ThanTaiGrid.King, ThanTaiGrid.Jack, ThanTaiGrid.Jack, ThanTaiGrid.Jack,
    ];

    /// <summary>The coins of <see cref="XocDiaWorld.CoinsWithWhiteCount"/>(2) as the round keeps them: white (1), white, red (0), red.</summary>
    private static readonly short[] TwoWhite = [1, 1, 0, 0];

    /// <summary>What the all-games cell cuts a Lô Đề row at, or the server joins its tickets by.</summary>
    private static readonly string[] LoDeCuts = ["đánh", "rate", ",", ";", "/con"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One player's round of each family whose cell reads more than words, one after another — a Thần Tài spin of three lines, two Aviator
    /// rounds (two bets, one cashed out; one bet, none), a Xóc Đĩa 2009 round settled and one voided, a Bầu Cua 2012 round, a live round —:
    /// each line carries its family's facts, as the round was played.
    /// </summary>
    [Fact]
    public async Task Each_line_carries_the_facts_its_games_cell_reads()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var slots = await SlotWorld.CreateAsync(db, Ct);
        await slots.OpenAsync(ThanTai, Ct);
        var aviator = await AviatorWorld.CreateAsync(db, Ct);
        var xocDia = await XocDiaWorld.CreateAsync(db, Ct);
        var bauCua = await BauCuaWorld.CreateAsync(db, Ct);
        var live = await LiveWorld.CreateAsync(db, Ct);
        var me = await slots.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);

        // Thần Tài WildPops 2204: lines 0, 1 and 2 at 100, the middle row five Wilds.
        await slots.OrderAsync(me, ThanTai, FiveWildsGrid, Ct);
        var spin = (await slots.Store.SpinAsync(await slots.SpinOrderAsync(me, ThanTai, 100, [0, 1, 2], Ct), Ct)).Taken!;
        Assert.Contains(spin.Lines, line => line.Line == 0);

        // Aviator 2506: 10,000 on panel 1 cashed out in flight, 5,000 on panel 2 lost at the crash; then a round of one bet, lost.
        var aviatorLease = await aviator.LeaseAsync(cancellationToken: Ct);
        var flown = await aviator.OpenAsync(aviatorLease, Ct);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 1, 10_000), Ct)).Refusal);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 2, 5_000), Ct)).Refusal);
        await aviator.LiftAsync(aviatorLease, flown.Id, 900, flownMs: 12_000, Ct);
        var cashed = await aviator.Store.CashOutAsync(me.Id, 1, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, cashed.Fate);
        var rate = cashed.Rate!.Value;
        Assert.InRange(rate, 101, 899);
        await aviator.CrashAsync(aviatorLease, flown.Id, Ct);
        await aviator.ShiftAsync(flown.Id, TimeSpan.FromSeconds(60), Ct);
        var lost = await aviator.OpenAsync(aviatorLease, Ct);
        Assert.Null((await aviator.Store.PlaceBetAsync(AviatorWorld.Bet(me, 1, 2_000), Ct)).Refusal);
        await aviator.LiftAsync(aviatorLease, lost.Id, 150, cancellationToken: Ct);
        await aviator.CrashAsync(aviatorLease, lost.Id, Ct);

        // Xóc Đĩa 2009, two white (Chẵn, Sấp Đôi): Lẻ 3,000 and Chẵn 5,000, bet in that order; then a round voided, its coins never shown.
        var xocDiaLease = await xocDia.LeaseAsync(cancellationToken: Ct);
        var xocDiaRound = await xocDia.BettingAsync(xocDiaLease, XocDiaWorld.Table100, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await xocDia.BetAsync(xocDiaRound.Id, Ct, XocDiaWorld.Request(me, ((int)XocDiaGate.Odd, 3_000)));
        await xocDia.BetAsync(xocDiaRound.Id, Ct, XocDiaWorld.Request(me, ((int)XocDiaGate.Even, 5_000)));
        await xocDia.ShiftAsync(xocDiaRound.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await xocDia.Store.CloseAsync(xocDiaLease, xocDiaRound.Id, Ct));
        Assert.True(await xocDia.Store.SettleAsync(xocDiaLease, xocDiaRound.Id, Ct));
        var xocDiaVoided = await xocDia.BettingAsync(xocDiaLease, XocDiaWorld.Table1K, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(4)), Ct);
        await xocDia.BetAsync(xocDiaVoided.Id, Ct, XocDiaWorld.Request(me, ((int)XocDiaGate.FourWhite, 1_000)));
        Assert.True(await xocDia.Store.FreezeForVoidAsync(xocDiaLease, xocDiaVoided.Id, Ct));
        Assert.True(await xocDia.Store.VoidAsync(xocDiaLease, xocDiaVoided.Id, Ct));

        // Bầu Cua 2012, Cua Cua Nai: Cá 2,000 and Nai 4,000.
        var bauCuaLease = await bauCua.LeaseAsync(cancellationToken: Ct);
        var bauCuaRound = await bauCua.BettingAsync(bauCuaLease, new Dice(Animal.Crab, Animal.Crab, Animal.Deer), Ct);
        await bauCua.BetAsync(bauCuaRound.Id, Ct, BauCuaWorld.Request(me, 1, ((int)Animal.Fish, 2_000), ((int)Animal.Deer, 4_000)));
        await bauCua.ShiftAsync(bauCuaRound.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await bauCua.Store.CloseAsync(bauCuaLease, bauCuaRound.Id, JackpotClose.Nothing, Ct)).Closed);
        await bauCua.ShiftAsync(bauCuaRound.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await bauCua.Store.SettleAsync(bauCuaLease, bauCuaRound.Id, Ct));

        // A live table (321): Tie 1,000 and A 5,000, the Dealer's "A".
        var liveLease = await live.LeaseAsync(cancellationToken: Ct);
        var liveRound = await live.OpenAsync(liveLease, 7, Ct);
        await live.BetAsync(liveRound.Id, Ct, LiveWorld.Request(me, (LiveWorld.Tie, 1_000), (LiveWorld.A, 5_000)));
        await live.CloseAndSettleOnAsync(liveLease, liveRound, "A", Ct);

        var lines = (await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines;
        Assert.Equal(7, lines.Count);
        var bySpin = Assert.IsType<SpinLinesDetail>(Line(lines, LedgerReferenceKind.SlotSpin, spin.SpinId).Detail);
        Assert.Equal([0, 1, 2], bySpin.Lines);
        Assert.Equal([.. spin.Lines.Select(line => (short)line.Line)], bySpin.PaidLines);
        Assert.Equal(new CashOutDetail(flown.Gn, rate), Line(lines, LedgerReferenceKind.AviatorRound, flown.Id).Detail);
        Assert.Equal(new CashOutDetail(lost.Gn, null), Line(lines, LedgerReferenceKind.AviatorRound, lost.Id).Detail);
        // Each gate once, its stake summed, ascending by gate; the four coins as drawn (1 white).
        AssertGates(
            Line(lines, LedgerReferenceKind.XocDiaRound, xocDiaRound.Id),
            [((short)XocDiaGate.Even, 5_000), ((short)XocDiaGate.Odd, 3_000)],
            TwoWhite);
        AssertGates(Line(lines, LedgerReferenceKind.XocDiaRound, xocDiaVoided.Id), [((short)XocDiaGate.FourWhite, 1_000)], []);
        AssertGates(
            Line(lines, LedgerReferenceKind.BauCuaRound, bauCuaRound.Id),
            [((short)Animal.Deer, 4_000), ((short)Animal.Fish, 2_000)],
            [(short)Animal.Crab, (short)Animal.Crab, (short)Animal.Deer]);
        var byLive = Assert.IsType<LiveGatesDetail>(Line(lines, LedgerReferenceKind.LiveRound, liveRound.Id).Detail);
        Assert.Equal([LiveWorld.A, LiveWorld.Tie], byLive.Gates);
        Assert.Equal("A", byLive.ResultRaw);
    }

    /// <summary>
    /// A Bầu Cua Bonus (3012) round's line carries the round as the game's own history reads it — its dice, its cells, the player's stake on
    /// each gate and what came back —, so the all-games cell and the game's own page read one thing.
    /// </summary>
    [Fact]
    public async Task A_bau_cua_bonus_line_carries_the_round_as_its_own_history_reads_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // Cell 1: Crab (index 4 of six), line 1 -> 2 dice x10. Cell 2: Deer (index 0 of the five left), line 1 -> 2 dice x10.
        var world = await BauCuaBonusStoreTests.BonusWorldAsync(
            db, new BonusSetting(BauCuaBonusStoreTests.TwoCells), new BauCuaBonusStoreTests.ScriptedDraws(4, 1, 0, 1));
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var me = await world.Players.PlayerAsync(100_000, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var round = await world.BettingAsync(lease, new Dice(Animal.Crab, Animal.Crab, Animal.Deer), Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(me, 1, ((int)Animal.Crab, 10_000), ((int)Animal.Fish, 2_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var line = Assert.Single((await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines);
        var detail = Assert.IsType<BauCuaBonusDetail>(line.Detail);
        var own = Assert.Single((await new BauCuaBonusHistoryStore(db.App, BauCuaBonusGame.GameId).ReadPlayerHistoryAsync(me.Id, 0, 10, Ct)).Rounds);
        Assert.Equal(JsonSerializer.Serialize(own), JsonSerializer.Serialize(detail.Round));
        Assert.Equal((round.Gn, 12_000L, 110_000L), (detail.Round.Gn, detail.Round.Stake, detail.Round.Returned));
        Assert.Equal(2, detail.Round.Cells.Count);
    }

    /// <summary>
    /// Plinko 608: a spin whose balls an operator laid — ten at 100, one of them in the 150× bin — and the mini game a won "Thử Vận May"
    /// opened. A spin's bet and its win are ONE ledger transaction (docs/cong/go88/HOP-DONG-PLINKO.md §9), so the main account moves by the
    /// net alone: the line's "Cược" must be the spin's own total bet, never what moved. Its cell carries the bet level, the balls, what the
    /// bins and the lucky wheel paid (none here: no ball in the middle bin, so no wheel), every mini game level's pay and the jackpot's. The
    /// won try is a line of its own that staked nothing — no quest counts it — and paid what its mini game came to.
    /// </summary>
    [Fact]
    public async Task A_plinko_line_stakes_the_whole_spin_and_carries_what_its_bins_its_wheel_and_its_mini_game_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var me = await world.Players.PlayerAsync(Funds, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        const long stake = 100;

        await world.OrderAsync(me, PlinkoWorld.TenWithA150, Ct);
        var spin = (await world.SpinAsync(me, stake, 10, Ct)).Taken!;
        await world.SetMeterAsync(me, stake, Meter.Total, Ct);
        var won = (await world.Store.TryAsync(await world.TryOrderAsync(me, stake, Ct), Ct)).Taken!;
        var opened = won.Opened!;
        Assert.True(won.Won);

        var lines = (await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines;
        Assert.Equal(2, lines.Count);

        // 150× and nine 0.2× on 100: 15,000 + 180. The whole bet is the line's stake, though only the net left the wallet.
        var bins = Board.Pay(6, stake) + (9 * Board.Pay(1, stake));
        var line = Line(lines, LedgerReferenceKind.PlinkoSpin, spin.SpinId);
        Assert.Equal((spin.TotalBet, spin.Paid - spin.TotalBet, "Cược 1,000", "10 bi: 1 ô 150×, 9 ô 0.2×"), (line.Stake, line.Net, line.Played, line.Result));
        var spun = Assert.IsType<PlinkoDetail>(line.Detail);
        Assert.Equal((stake, 10, bins, 0L, 0L), (spun.Stake, spun.Balls, spun.BinsWon, spun.WheelWon, spun.JackpotWon));
        Assert.Empty(spun.FirstMiniGame);
        Assert.Empty(spun.SecondMiniGame);
        Assert.Equal((bins, 0L), (spin.BallsPaid, spin.WheelPay));
        Assert.Equal("Plinko", line.Service);

        // The won try: a mini game of one or two levels, as the game drew it; what each level paid, level by level.
        var mini = Line(lines, LedgerReferenceKind.PlinkoSpin, opened.SpinId);
        var detail = Assert.IsType<PlinkoDetail>(mini.Detail);
        Assert.Equal((0L, opened.Paid, "Thử vận may"), (mini.Stake, mini.Net, mini.Played));
        Assert.Equal((stake, 0, 0L, 0L), (detail.Stake, detail.Balls, detail.BinsWon, detail.WheelWon));
        Assert.Equal([.. opened.MiniGame!.First.Levels.Select(level => level.Paid)], detail.FirstMiniGame);
        Assert.Equal([.. opened.MiniGame.Second?.Levels.Select(level => level.Paid) ?? []], detail.SecondMiniGame);
        Assert.Equal(opened.JackpotWon, detail.JackpotWon);
        Assert.Equal(detail.FirstMiniGame.Sum() + detail.SecondMiniGame.Sum() + detail.JackpotWon, opened.Paid);
        Assert.StartsWith("mini game ", mini.Result);
    }

    /// <summary>
    /// Xóc Đĩa 2009's Phoenix room, asked by an operator (the owner, 2026-12-26: only an ask pops it): the cells come up alike its bowl and the
    /// pool pops on the bowl's gate (Sấp Đôi), the player alone there. The pop is a line of its own, carrying its round's number and that gate;
    /// the round's line carries its stakes and its coins.
    /// </summary>
    [Fact]
    public async Task A_jackpot_pop_line_carries_its_rounds_number_and_the_gate_it_popped_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A popping slot of three cells alike the bowl: the odd cell's place (3) and its figure (0).
        var slot = new ScriptedCells(XocDiaSevenGatesSlot.MatchWeight, 3, 0);
        var world = await XocDiaWorld.CreateAsync(db, Ct, slotRandom: slot);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var me = await world.Players.PlayerAsync(100_000, Ct);
        var history = new GameHistory(db.App);
        var from = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(1);
        var round = await world.BettingAsync(lease, XocDiaSevenGatesJackpotRoom.Room, XocDiaWorld.Draw(XocDiaWorld.CoinsWithWhiteCount(2)), Ct);
        await world.BetAsync(round.Id, Ct, XocDiaWorld.Request(me, ((int)XocDiaGate.DoublePair, 10_000), ((int)XocDiaGate.Even, 5_000)));
        var asked = await new XocDiaSevenGatesJackpotAsker(db.App)
            .AskAsync(XocDiaSevenGatesJackpotRoom.GameId, XocDiaSevenGatesJackpotRoom.BowlGate, "owner", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        var closed = await world.Store.CloseWithJackpotAsync(lease, round.Id, JackpotClose.Nothing, Ct);
        Assert.Equal((JackpotPopStatus.Popped, (int)XocDiaGate.DoublePair), (closed.Jackpot!.Status, closed.Jackpot.Gate));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var lines = (await history.ReadAllGamesAsync(me.Id, from, 0, 50, Ct)).Lines;
        Assert.Equal(2, lines.Count);
        var pop = Line(lines, LedgerReferenceKind.JackpotPop, closed.Jackpot.Id);
        Assert.Equal((new PopDetail(round.Gn, (short)XocDiaGate.DoublePair), closed.Jackpot.Amount!.Value), (pop.Detail, pop.Net));
        AssertGates(
            Line(lines, LedgerReferenceKind.XocDiaRound, round.Id),
            [((short)XocDiaGate.Even, 5_000), ((short)XocDiaGate.DoublePair, 10_000)],
            TwoWhite);
    }

    /// <summary>
    /// The all-games cell cuts a Lô Đề Siêu Tốc row at its first "đánh " and ", rate", and strips every ".0" (G T625/LSCAllItem.ts:144-154): no
    /// sub-mode of the catalog (V680, changed only by a migration) may have a rate whose words (<see cref="Games.LoDe.Price.RateText"/>) or a
    /// name that hold ".0" — "10.05" would read "105" —, nor a name that holds what the row is cut at or joined by. Every row is read, a
    /// known one among them.
    /// </summary>
    [Fact]
    public async Task No_lo_de_sieu_toc_rate_or_name_holds_what_the_cell_cuts_or_strips()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var catalog = new List<(string Name, long RateBp)>();
        await using (var command = db.App.CreateCommand("SELECT name, rate_bp::bigint FROM game.lode_category WHERE game_id = 2303 ORDER BY region, id"))
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                catalog.Add((reader.GetString(0), reader.GetInt64(1)));
            }
        }

        Assert.Equal(13, catalog.Count);
        Assert.Contains(("Lô 2 Số", 980_000L), catalog);
        Assert.Contains(("Trượt Xiên 4", 29_000L), catalog);
        Assert.All(catalog, row =>
        {
            Assert.DoesNotContain(".0", Games.LoDe.Price.RateText(row.RateBp) + " " + row.Name, StringComparison.Ordinal);
            foreach (var cut in LoDeCuts)
            {
                Assert.DoesNotContain(cut, row.Name, StringComparison.Ordinal);
            }
        });
    }

    /// <summary>The Phoenix room's slot numbers, scripted: each in range of its draw, and every one of them drawn.</summary>
    private sealed class ScriptedCells(params int[] numbers) : Games.XocDia.IRandomSource
    {
        private readonly Queue<int> _numbers = new(numbers);

        public int NextBelow(int exclusiveMax)
        {
            var number = _numbers.Count > 0 ? _numbers.Dequeue() : throw new InvalidOperationException("The slot drew more numbers than scripted.");
            Assert.InRange(number, 0, exclusiveMax - 1);
            return number;
        }
    }

    private static AllGamesLine Line(IReadOnlyList<AllGamesLine> lines, short kind, long id) => Assert.Single(lines, line => line.Kind == kind && line.Id == id);

    private static void AssertGates(AllGamesLine line, (short Gate, long Amount)[] bets, short[] faces)
    {
        var detail = Assert.IsType<GateStakesDetail>(line.Detail);
        Assert.Equal(bets, detail.Bets);
        Assert.Equal(faces, detail.Faces);
    }
}
