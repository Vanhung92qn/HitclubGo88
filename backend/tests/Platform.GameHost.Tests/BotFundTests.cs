using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Bots;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The shared bot fund (owner's decision B: no loss cap on the sandbox). A bot below the floor is refilled to the target
/// from coin_issuance — the same ledger path as a sign-up grant — and one at or above it is left alone. A house-banked
/// game's house_capital (which may go negative as it pays winners) is kept above its floor the same way, OUTSIDE any
/// settlement. After every run the books sum to zero: every coin came from issuance and nowhere else, and a run keyed per
/// cycle is safe to repeat (a full account is passed by, a stale re-selection is a zero-delta no-op).
/// </summary>
public sealed class BotFundTests(PostgresFixture fixture)
{
    private const long Floor = 10_000_000;
    private const long Target = 100_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BotFund Fund(TestDatabase db) => new(db.Ledger, NullLogger<BotFund>.Instance);

    private static Task<long> SumAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account");

    private static Task<long> IssuanceAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(short)AccountKind.CoinIssuance}");

    private static Task<long> HouseAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(short)AccountKind.HouseCapital}");

    [Fact]
    public async Task A_bot_below_the_floor_is_topped_up_to_the_target_and_one_above_it_is_left_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var low = await world.PlayerAsync(1_000_000, Ct);
        var full = await world.PlayerAsync(500_000_000, Ct);

        var refilled = await Fund(db).RefillAsync([low.Id, full.Id], Floor, Target, "cycle-1", Ct);

        Assert.Equal(1, refilled);
        Assert.Equal(Target, await world.BalanceAsync(low.Main, Ct));
        Assert.Equal(500_000_000, await world.BalanceAsync(full.Main, Ct));
        Assert.Equal(0L, await SumAsync(db));
    }

    [Fact]
    public async Task A_second_refill_after_the_bots_are_full_tops_up_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var low = await world.PlayerAsync(1_000_000, Ct);
        var fund = Fund(db);
        Assert.Equal(1, await fund.RefillAsync([low.Id], Floor, Target, "cycle-1", Ct));

        var again = await fund.RefillAsync([low.Id], Floor, Target, "cycle-2", Ct);

        Assert.Equal(0, again);
        Assert.Equal(Target, await world.BalanceAsync(low.Main, Ct));
        Assert.Equal(0L, await SumAsync(db));
    }

    [Fact]
    public async Task Two_callers_of_cycles_of_their_own_refilling_the_same_bots_at_once_mint_for_each_bot_once()
    {
        // Tài Xỉu's director and the slots' driver (keys apart: "<minute>" and "slot-<minute>") pick the same low bots in the same
        // minute, each reading them low before the other mints. What is minted is decided under the lock: each bot once, to the target.
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bots = new List<TestPlayer>();
        for (var i = 0; i < 20; i++)
        {
            bots.Add(await world.PlayerAsync(1_000_000, Ct));
        }

        var ids = bots.Select(bot => bot.Id).ToList();
        var issued = await IssuanceAsync(db);
        using var start = new Barrier(2);
        var counts = await Task.WhenAll(
            Task.Run(() => { start.SignalAndWait(Ct); return Fund(db).RefillAsync(ids, Floor, Target, "29421337", Ct); }, Ct),
            Task.Run(() => { start.SignalAndWait(Ct); return Fund(db).RefillAsync(ids, Floor, Target, "slot-29421337", Ct); }, Ct));

        Assert.Equal(bots.Count, counts.Sum());
        foreach (var bot in bots)
        {
            Assert.Equal(Target, await world.BalanceAsync(bot.Main, Ct));
        }

        Assert.Equal(issued - (bots.Count * (Target - 1_000_000)), await IssuanceAsync(db));
        Assert.Equal(bots.Count, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'bot-refill:%'"));
        Assert.Equal(0L, await SumAsync(db));
    }

    [Fact]
    public async Task The_house_account_below_its_floor_is_topped_up_and_a_full_one_is_left_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        const long houseFloor = 100_000_000;
        const long houseTo = 1_000_000_000;

        var minted = await Fund(db).TopUpSystemAsync(AccountKind.HouseCapital, houseFloor, houseTo, "cycle-1", Ct);

        Assert.True(minted);
        Assert.Equal(houseTo, await HouseAsync(db));
        Assert.Equal(0L, await SumAsync(db));

        // Above the floor now: a later run mints nothing.
        Assert.False(await Fund(db).TopUpSystemAsync(AccountKind.HouseCapital, houseFloor, houseTo, "cycle-2", Ct));
        Assert.Equal(houseTo, await HouseAsync(db));
    }

    [Fact]
    public async Task A_house_account_driven_negative_by_paying_winners_is_topped_back_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var winner = await world.PlayerAsync(0, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        // The house pays a winner more than it holds: house_capital goes negative (a valid state — it allows negative).
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:house-pays:1"),
                TransactionKind.Transfer,
                [new Posting(house, -200_000_000), new Posting(winner.Main, 200_000_000)]),
            Ct);
        Assert.Equal(-200_000_000, await HouseAsync(db));

        var minted = await Fund(db).TopUpSystemAsync(AccountKind.HouseCapital, 0, 500_000_000, "cycle-1", Ct);

        Assert.True(minted);
        Assert.Equal(500_000_000, await HouseAsync(db));
        Assert.Equal(0L, await SumAsync(db));
    }
}
