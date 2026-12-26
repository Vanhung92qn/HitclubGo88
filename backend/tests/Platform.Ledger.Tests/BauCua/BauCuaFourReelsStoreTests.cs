using System.Globalization;
using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Ledger.Compaction;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Compaction;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bầu Cua FourReels (2012; docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2, §9.3, §19 H3) in the database, through the runtime role: its rounds
/// open with four mini-slot cells and read them back; its jackpot runs as version 2 (docs/THIET-KE-HU.md §4–§6) — an operator's ask
/// stands whoever bet, the close shares the pool with everyone on the asked gate, the real players beside the names the virtual
/// table showed, lays the gate's animal on the four cells and keeps the dice, drawn or set (the lead's L-B4: a set result does not
/// cancel the pop) —, and the real players' shares are paid by one ledger transfer before the settlement, once whatever is sent
/// again. A popped round compacts as any round, its pop and its seven results kept. Amounts worked out by hand.
/// </summary>
public sealed class BauCuaFourReelsStoreTests(PostgresFixture fixture)
{
    private const short FourReels = 2012;
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    /// <summary>A name of the virtual table: an id no player of the tests has (theirs start at 9,001).</summary>
    private const long Anna = 7_000_001;

    private static readonly Dice DeerDeerFish = new(Animal.Deer, Animal.Deer, Animal.Fish);
    private static readonly BauCuaReels FishGourdCrabDeer = new(Animal.Fish, Animal.Gourd, Animal.Crab, Animal.Deer);
    private static readonly BauCuaReels FourCrabs = new(Animal.Crab, Animal.Crab, Animal.Crab, Animal.Crab);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_of_2012_opens_with_its_four_cells_and_they_are_read_back_as_its_result()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // The version opens with four cells, never fewer: said by the store before the database's CHECK would.
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, null, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.OpenAsync(
            lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, new BauCuaReels(Animal.Fish, Animal.Gourd), Ct));
        Assert.Null(await world.Store.ReadLatestRoundAsync(Ct));

        var round = await BettingAsync(world, lease, FishGourdCrabDeer);
        Assert.Equal((FishGourdCrabDeer, DeerDeerFish), (round.Reels, round.Dice));
        Assert.Equal([Animal.Fish, Animal.Gourd, Animal.Crab, Animal.Deer], round.Reels!.Value.Animals);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(FishGourdCrabDeer, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reels);
        Assert.Equal([FishGourdCrabDeer], (await new BauCuaHistoryStore(db.App, FourReels).ReadLastResultsAsync(5, Ct)).Select(result => result.Reels));
    }

    [Fact]
    public async Task A_pop_is_shared_with_the_real_players_on_its_gate_laid_on_the_four_cells_and_paid_once_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        var houseBefore = await world.HouseCapitalAsync();
        var round = await BettingAsync(world, lease, FishGourdCrabDeer);
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Crab, 10_000), (Deer, 5_000)),
            BauCuaWorld.Request(b, 1, (Crab, 30_000)),
            BauCuaWorld.Request(c, 1, (Fish, 20_000)));

        // Real players bet, and the ask stands: version 2 shares with them.
        var asked = await Asker(db).AskAsync(FourReels, Crab, "owner", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // 50,000,000 (V980) + 650 ten-thousandths of the 65,000 the players staked and the 1,000,000 the table showed (69,225): 50,069,225 to share
        // over the 50,000 on Crab — a's 10,000, b's 30,000, anna's 10,000 — a fifth, three fifths, a fifth.
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(1_000_000, (Crab, Anna, "anna", 10_000), (Fish, Anna + 1, "binh", 5_000)), Ct);

        Assert.Equal((true, JackpotPopStatus.Popped, asked.Pop!.Id, 50_069_225L), (closed.Closed, closed.Jackpot!.Status, closed.Jackpot.Id, closed.Jackpot.Amount!.Value));
        // The dice as drawn, then the gate's animal on the four cells.
        Assert.Equal([Deer, Deer, Fish, Crab, Crab, Crab, Crab], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((BauCuaRoundStatus.Closed, DeerDeerFish, (BauCuaReels?)FourCrabs), (read!.Status, read.Dice, read.Reels));
        var jackpots = new JackpotStore(db.App);
        Assert.Equal(
            [
                new JackpotShare(b.Id, $"name{b.Id}", 30_000, 30_041_535, Wallet: true),
                new JackpotShare(a.Id, $"name{a.Id}", 10_000, 10_013_845, Wallet: true),
                new JackpotShare(Anna, "anna", 10_000, 10_013_845),
            ],
            await jackpots.ReadSharesAsync(closed.Jackpot.Id, 25, Ct));
        Assert.Equal((50_000_000L, round.Id), ((await jackpots.ReadPoolAsync(FourReels, Ct))!.Amount, (await jackpots.ReadPoolAsync(FourReels, Ct))!.LastRoundId));
        Assert.Equal(0L, await PopTransfersAsync(db));

        // The lobby's row while the round has not paid: what popped, never the seed the pool went back to — nor anything while the game is closed.
        var history = new BauCuaHistoryStore(db.App, FourReels);
        Assert.Equal(50_069_225L, await history.ReadLobbyPoolAsync(Ct));
        var switches = new GameSwitchStore(db.App);
        Assert.NotNull(await switches.SetAsync(FourReels, open: false, "the tests", "closed for a look", Ct));
        Assert.Null(await history.ReadLobbyPoolAsync(Ct));
        Assert.NotNull(await switches.SetAsync(FourReels, open: true, "the tests", "open again", Ct));

        // Not yet due: nothing paid, nothing settled.
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0L, await PopTransfersAsync(db));

        // An earlier settlement paid the shares and stopped before its own transaction; the settlement pays them again with the
        // pop's key — applied once — then settles: a's Deer twice (×3), c's Fish once (×2), every Crab lost.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var earlier = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, FourReels, round.Id, Ct);
        Assert.Equal((closed.Jackpot.Id, 40_055_380L, 2, true), (earlier!.PopId, earlier.Paid, earlier.Players, earlier.AppliedNow));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(50_000_000L, await history.ReadLobbyPoolAsync(Ct));
        // Sent again: the shares' key and the settlement's answer it, and nothing moves (the balances below).
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        var again = await JackpotStore.PayWalletSharesAsync(db.App, db.Ledger, FourReels, round.Id, Ct);
        Assert.Equal((earlier.TransactionId, false), (again!.TransactionId, again.AppliedNow));

        Assert.Equal(1L, await PopTransfersAsync(db));
        Assert.Equal(
            (100_000 - 15_000 + 10_013_845 + 15_000L, 100_000 - 30_000 + 30_041_535L, 100_000 - 20_000 + 40_000L),
            (await world.BalanceAsync(a.Main, Ct), await world.BalanceAsync(b.Main, Ct), await world.BalanceAsync(c.Main, Ct)));
        // The house paid the real players' shares, and kept 65,000 − 55,000 of the round.
        Assert.Equal(houseBefore - 40_055_380 + 10_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        await AssertReconcilesCleanAsync(db);
    }

    [Fact]
    public async Task A_result_set_for_the_round_does_not_cancel_its_pop_the_dice_are_the_set_ones_and_the_cells_the_gates()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var levers = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build();
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four, levers);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await BettingAsync(world, lease, FishGourdCrabDeer);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Crab, 2_000)));
        await ExecuteAsOwnerAsync(
            db,
            $"INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by) VALUES ({FourReels}, {Gourd}, {Gourd}, {Gourd}, 'admin:owner')");
        Assert.True((await Asker(db).AskAsync(FourReels, Crab, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // 50,000,000 + 650 ten-thousandths of 2,000 (130), all to a, alone on Crab.
        var closed = await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.Equal((JackpotPopStatus.Popped, 50_000_130L), (closed.Jackpot!.Status, closed.Jackpot.Amount!.Value));
        Assert.Equal([Gourd, Gourd, Gourd, Crab, Crab, Crab, Crab], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd), (BauCuaReels?)FourCrabs), (read!.Dice, read.Reels));
        Assert.Equal(
            $"2,{round.Id}",
            await db.ScalarAsync<string>($"SELECT status || ',' || applied_round_id FROM game.baucua_result_override WHERE game_id = {FourReels}"));

        // a's Crab loses on the set dice; its share is paid once.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 2_000 + 50_000_130L, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(1L, await PopTransfersAsync(db));
        await AssertReconcilesCleanAsync(db);
    }

    [Fact]
    public async Task Nobody_on_the_asked_gate_cancels_the_ask_and_the_cells_stay_as_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await BettingAsync(world, lease, FishGourdCrabDeer);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Crab, 4_000)));
        Assert.True((await Asker(db).AskAsync(FourReels, Shrimp, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(10_000, (Crab, Anna, "anna", 10_000)), Ct);

        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.NobodyOnTheGate(round.Gn)), (closed.Jackpot!.Status, closed.Jackpot.Reason));
        Assert.Equal(FishGourdCrabDeer, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Reels);
        // The round added to the pool all the same: 650 ten-thousandths of 14,000.
        Assert.Equal(50_000_910L, (await new JackpotStore(db.App).ReadPoolAsync(FourReels, Ct))!.Amount);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0L, await PopTransfersAsync(db));
    }

    /// <summary>
    /// H8 of the contract: the compaction takes a popped round of 2012 whole, as any round; its pop, the real players' payment and the
    /// seven results stay — the history still shows it —, the newest round keeps its four cells, and the books reconcile.
    /// </summary>
    [Fact]
    public async Task A_popped_round_is_compacted_whole_and_its_pop_keeps_its_seven_results_and_its_payment()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var compaction = await CompactionWorld.PlayAsync(db);
        var world = await BauCuaWorld.CreateAsync(db, Ct, FourReels, ReelLayout.Four);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var popped = await BettingAsync(world, lease, FishGourdCrabDeer);
        await world.BetAsync(popped.Id, Ct, BauCuaWorld.Request(a, 1, (Fish, 3_000)));
        Assert.True((await Asker(db).AskAsync(FourReels, Fish, "owner", null, Ct)).Stands);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(22), Ct);
        var pop = (await world.Store.CloseAsync(lease, popped.Id, JackpotClose.Nothing, Ct)).Jackpot!;
        Assert.Equal(JackpotPopStatus.Popped, pop.Status);
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, popped.Id, Ct));
        await world.ShiftAsync(popped.Id, TimeSpan.FromSeconds(60), Ct);
        var newest = await BettingAsync(world, lease, FishGourdCrabDeer);
        await world.ShiftAsync(newest.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await world.Store.CloseAsync(lease, newest.Id, JackpotClose.Nothing, Ct)).Closed);
        await world.ShiftAsync(newest.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, newest.Id, Ct));
        var balances = await compaction.BalancesAsync();
        await compaction.AgeAsync(TimeSpan.FromDays(40));

        var summary = await compaction.Compactor().RunAsync("the tests", dryRun: false, Ct);

        Assert.True(summary.Verdict == CompactionVerdict.Done, summary.Refusal ?? string.Join("; ", summary.After?.FirstBooksViolations ?? []));
        Assert.Equal(balances, await compaction.BalancesAsync());
        Assert.Equal(
            newest.Id.ToString(CultureInfo.InvariantCulture),
            await db.ScalarAsync<string>($"SELECT string_agg(id::text, ',') FROM game.baucua_round WHERE game_id = {FourReels}"));
        Assert.Equal(FishGourdCrabDeer, (await world.Store.ReadRoundAsync(newest.Id, Ct))!.Reels);
        var (history, count) = await new JackpotStore(db.App).ReadHistoryAsync(FourReels, 5, 0, Ct);
        Assert.Equal(1, count);
        Assert.Equal(pop.Id, history[0].Pop.Id);
        Assert.Equal([Deer, Deer, Fish, Fish, Fish, Fish, Fish], history[0].Pop.Results);
        Assert.Equal([a.Id], history[0].Winners.Select(winner => winner.PlayerId));
        Assert.Equal(1L, await PopTransfersAsync(db));
        Assert.Empty(CompactionWorld.BooksViolations(await compaction.Reconciler().RunAsync(Ct)));
    }

    [Fact]
    public async Task The_runtime_role_neither_makes_a_pool_nor_changes_its_seed_rate_or_cap()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        await AssertDeniedAsync(db, "INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, updated_at) VALUES (99, 1, 1, 0, now())");
        await AssertDeniedAsync(db, $"UPDATE game.jackpot_pool SET seed = 1 WHERE game_id = {FourReels}");
        await AssertDeniedAsync(db, $"UPDATE game.jackpot_pool SET contribution_bps = 10000 WHERE game_id = {FourReels}");
        await AssertDeniedAsync(db, $"UPDATE game.jackpot_pool SET cap = 1 WHERE game_id = {FourReels}");
        await AssertDeniedAsync(db, "DELETE FROM game.jackpot_pop");
        await AssertDeniedAsync(db, "DELETE FROM game.jackpot_share");
    }

    private static BauCuaJackpotAsker Asker(TestDatabase db) => new(db.App, [FourReels], [FourReels]);

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    private static async Task<BauCuaRoundRecord> BettingAsync(BauCuaWorld world, BauCuaLease lease, BauCuaReels reels)
    {
        var round = await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, reels, Ct)
            ?? throw new InvalidOperationException("The round did not open.");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        return round;
    }

    private static Task<long> PopTransfersAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND kind = {(short)TransactionKind.Transfer}");

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var report = await new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static async Task ExecuteAsOwnerAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertDeniedAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        var denied = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }
}
