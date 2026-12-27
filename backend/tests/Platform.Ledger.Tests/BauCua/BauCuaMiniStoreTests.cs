using Games.BauCua;
using Games.BauCua.Mini;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bầu Cua Mini (4012; docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §6) in the database, through the runtime role. Its rounds carry a
/// six-digit lucky number (V910) and its jackpot is version 2 of the model with Mini's two differences: the pool is shared by each
/// player's TOTAL stake in the round — so the operator's ask stands on gate 0 alone, where the close gathers everybody —, and a pop
/// lays NOTHING: the dice stand as they rolled or as an admin set them, because the lucky number is not the result. Amounts worked
/// out by hand: the pool seeds at 50,000,000 and takes 650 ten-thousandths of a round's stakes (V910).
/// </summary>
public sealed class BauCuaMiniStoreTests(PostgresFixture fixture)
{
    private const short Mini = BauCuaMiniGame.GameId;
    private const int Gate = BauCuaMiniGame.JackpotGate;
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    /// <summary>A name of the virtual table: an id no player of the tests has (theirs start at 9,001).</summary>
    private const long Anna = 7_000_001;

    private static readonly Dice DeerDeerFish = new(Animal.Deer, Animal.Deer, Animal.Fish);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A round of Mini draws a lucky number, keeps it through the close and the settlement, and reads it back.</summary>
    [Fact]
    public async Task A_round_of_4012_opens_with_a_lucky_number_and_keeps_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        // The version draws one, always: the store says so before the database's CHECK would, both ways.
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => world.Store.OpenAsync(
            lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, null, BauCuaMiniTickets.Most + 1, Ct));

        var round = await BettingAsync(world, lease, 123_456);
        Assert.Equal((123_456, (BauCuaReels?)null), (round.JackpotTicket, round.Reels));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(123_456, (await world.Store.ReadRoundAsync(round.Id, Ct))!.JackpotTicket);
        Assert.Equal([123_456], (await new BauCuaHistoryStore(db.App, Mini).ReadLastResultsAsync(5, Ct)).Select(result => result.LuckyNumber));
    }

    /// <summary>
    /// The pop: asked on gate 0 whoever bet, shared by each player's whole stake in the round whatever animal it was on, laying
    /// nothing on the dice, and paid to the wallets once before the settlement.
    /// </summary>
    [Fact]
    public async Task A_pop_is_shared_by_each_players_whole_stake_lays_nothing_on_the_dice_and_is_paid_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var houseBefore = await world.HouseCapitalAsync();
        var round = await BettingAsync(world, lease, 400_000);

        // a holds 15,000 over two animals, b holds 30,000 on one: the share goes by the totals, not by the animal.
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Crab, 10_000), (Deer, 5_000)),
            BauCuaWorld.Request(b, 1, (Fish, 30_000)));

        var asked = await Asker(db).AskAsync(Mini, Gate, "owner", null, Ct);
        Assert.True(asked.Stands, asked.Refusal);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // 50,000,000 (V910) + 650 ten-thousandths of the 45,000 the players staked and the 1,000,000 the table showed (67,925):
        // 50,067,925 over the 50,000 held — a's 15,000, b's 30,000, anna's 5,000 on an animal of her own — 3/10, 6/10, 1/10.
        // The halves the floors leave go to a: one coin each to the largest remainders, ties to the larger stake (JackpotShares).
        var closed = await world.Store.CloseAsync(lease, round.Id, Shown(1_000_000, (Shrimp, Anna, "anna", 5_000)), Ct);

        Assert.Equal((true, JackpotPopStatus.Popped, asked.Pop!.Id, 50_067_925L), (closed.Closed, closed.Jackpot!.Status, closed.Jackpot.Id, closed.Jackpot.Amount!.Value));
        Assert.Equal(Gate, closed.Jackpot.Gate);
        // The dice as drawn, and nothing else: no cell, no triple of the gate's animal.
        Assert.Equal([Deer, Deer, Fish], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((BauCuaRoundStatus.Closed, DeerDeerFish, (BauCuaReels?)null, (int?)400_000), (read!.Status, read.Dice, read.Reels, read.JackpotTicket));

        var jackpots = new JackpotStore(db.App);
        Assert.Equal(
            [
                new JackpotShare(b.Id, $"name{b.Id}", 30_000, 30_040_755, Wallet: true),
                new JackpotShare(a.Id, $"name{a.Id}", 15_000, 15_020_378, Wallet: true),
                new JackpotShare(Anna, "anna", 5_000, 5_006_792),
            ],
            await jackpots.ReadSharesAsync(closed.Jackpot.Id, 25, Ct));
        Assert.Equal(50_000_000L, (await jackpots.ReadPoolAsync(Mini, Ct))!.Amount);
        Assert.Equal(0L, await PopTransfersAsync(db));

        // The settlement pays the wallets' shares once, then settles: a's Deer twice (×3 of 5,000), b's Fish once (×2 of 30,000),
        // a's Crab lost.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(1L, await PopTransfersAsync(db));
        Assert.Equal(
            (100_000 - 15_000 + 15_020_378 + 15_000L, 100_000 - 30_000 + 30_040_755 + 60_000L),
            (await world.BalanceAsync(a.Main, Ct), await world.BalanceAsync(b.Main, Ct)));
        // The house paid the two wallets' shares, took the 45,000 staked and paid 75,000 back.
        Assert.Equal(houseBefore - 45_061_133 - 30_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// A result set for the round does not cancel the pop — the ask is not about the dice — and the dice are the set ones: the
    /// pop records them and changes nothing.
    /// </summary>
    [Fact]
    public async Task A_result_set_for_the_round_stands_beside_the_pop_and_the_pop_records_the_set_dice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var levers = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" }).Build();
        var world = await WorldAsync(db, levers);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var round = await BettingAsync(world, lease, 7);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(a, 1, (Crab, 2_000)));
        await ExecuteAsOwnerAsync(
            db,
            $"INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by) VALUES ({Mini}, {Gourd}, {Gourd}, {Gourd}, 'admin:owner')");
        Assert.True((await Asker(db).AskAsync(Mini, Gate, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // 50,000,000 + 650 ten-thousandths of 2,000 (130), all to a, the only one holding anything.
        var closed = await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.Equal((JackpotPopStatus.Popped, 50_000_130L), (closed.Jackpot!.Status, closed.Jackpot.Amount!.Value));
        Assert.Equal([Gourd, Gourd, Gourd], closed.Jackpot.Results);
        var read = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal((new Dice(Animal.Gourd, Animal.Gourd, Animal.Gourd), (int?)7), (read!.Dice, read.JackpotTicket));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(100_000 - 2_000 + 50_000_130L, await world.BalanceAsync(a.Main, Ct));
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>A round nobody is in — no wallet, no name of the table — cancels the ask, and the money stays in the pool.</summary>
    [Fact]
    public async Task An_empty_round_cancels_the_ask_and_the_pool_keeps_the_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await WorldAsync(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await BettingAsync(world, lease, 999_999);
        Assert.True((await Asker(db).AskAsync(Mini, Gate, "owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        var closed = await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.NobodyOnTheGate(round.Gn)), (closed.Jackpot!.Status, closed.Jackpot.Reason));
        Assert.Equal((DeerDeerFish, (int?)999_999), ((await world.Store.ReadRoundAsync(round.Id, Ct))!.Dice, (await world.Store.ReadRoundAsync(round.Id, Ct))!.JackpotTicket));
        Assert.Equal(50_000_000L, (await new JackpotStore(db.App).ReadPoolAsync(Mini, Ct))!.Amount);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(0L, await PopTransfersAsync(db));
    }

    private static Task<BauCuaWorld> WorldAsync(TestDatabase db, IConfiguration? levers = null) =>
        BauCuaWorld.CreateAsync(
            db,
            Mini,
            test => new BauCuaRoundStore(test.App, test.Ledger, TimeProvider.System, Mini, levers, luckyNumbers: true),
            Ct);

    private static BauCuaJackpotAsker Asker(TestDatabase db) => new(db.App, [Mini], [Mini]);

    private static JackpotClose Shown(long virtualStake, params (int Gate, long Id, string Name, long Amount)[] stakes) =>
        new(virtualStake, stakes.GroupBy(stake => stake.Gate).ToDictionary(gate => gate.Key, gate => (IReadOnlyList<JackpotStake>)[.. gate.Select(stake => new JackpotStake(stake.Id, stake.Name, stake.Amount))]));

    private static async Task<BauCuaRoundRecord> BettingAsync(BauCuaWorld world, BauCuaLease lease, int ticket)
    {
        var round = await world.Store.OpenAsync(lease, BauCuaWorld.Schedule, BauCuaWorld.MinimumStake, DeerDeerFish, null, ticket, Ct)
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
}
