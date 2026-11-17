using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The C5 jackpot's step B1 (the owner, 2026-11-17): a single-tier C5 jackpot table (Baccarat 324, Tài Xỉu JP 327) pays its pops like Sunwin
/// 305/306, but the pool is the amount the round froze at its RESULT (<c>jackpot_amount_at_result</c>, the progressive meter at the lock), NOT
/// the amount it opened with — the meter ticked up through the betting, so open and result differing is normal and no "amounts disagree"
/// (<see cref="LiveJackpotPoolSource.ResultAmount"/>). The pop records that pool as its jackpot, shares it on the popped gates by stake, the
/// players paid and the guests shown, and the reconciliation is clean. On a real PostgreSQL, as the runtime role.
/// </summary>
public sealed class LiveC5JackpotMoneyTests(PostgresFixture fixture)
{
    private const short Game = 327;   // a game the money tables are widened to (V434); these tests' rules say PoolSource = ResultAmount.
    private const short A = 1;
    private const short B = 2;
    private const short Tie = 3;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pop_pays_the_pool_at_the_result_not_the_open_meter_and_the_ticking_meter_is_no_disagreement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await C5World.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var carol = await world.Players.PlayerAsync(1_000_000, Ct);

        // The round's meter stood at 500 000 when it opened and ticked to 884 000 frozen at the lock — the pool paid is the lock's.
        var round = await world.OpenAsync(41, openMeter: 500_000);
        await world.BetAsync(round.Id, (alice, A, 300_000), (carol, B, 200_000));
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(round.Id, [new(7, "khach7", A, 100_000)]);
        await world.DealerAsync(41, "A", "3,3", resultPool: 884_000);

        var pop = Assert.IsType<LiveJackpotPop>(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        // The RESULT pool (884 000), not the open meter (500 000), shared on A by stake: alice 300 000 + the guest 100 000 = 400 000.
        Assert.Equal((LiveJackpotReason.Shared, 884_000L, 400_000L, 663_000L), (pop.Reason, pop.Jackpot!.Value, pop.Staked, pop.Paid));
        Assert.Equal([A], pop.Gates);
        Assert.Equal(
            [(true, alice.Id, 300_000L, 663_000L), (false, 7L, 100_000L, 221_000L)],
            pop.Shares.Select(s => (s.Wallet, s.PersonId, s.Stake, s.Won)).OrderByDescending(s => s.Wallet).ThenBy(s => s.PersonId).ToList());

        // One transfer: the house pays alice's share (the guest is shown only); carol, on B, is in no pop.
        Assert.Equal(house - 663_000, await world.HouseCapitalAsync());
        Assert.Equal(1_000_000 - 300_000 + 663_000, await world.Balance(alice));
        Assert.Equal(1_000_000 - 200_000, await world.Balance(carol));
        Assert.Equal(
            $"{LiveJackpotStore.KeyOf(round.Id)}",
            await db.ScalarAsync<string>($"SELECT min(t.idempotency_key) FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.LiveJackpotPop} AND t.reference_id = {round.Id}"));

        // The round then settles as any (A pays 1.95, B loses) and the reconciliation sees nothing wrong.
        Assert.True(await world.Store.SettleAsync(world.Lease, round.Id, Ct));
        Assert.Equal(1_000_000 - 300_000 + 663_000 + 585_000, await world.Balance(alice));
        Assert.DoesNotContain(
            (await world.ReconcileAsync()).Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_result_pool_game_whose_round_has_no_amount_at_result_pays_nothing_though_its_open_meter_is_known()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await C5World.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);

        // The open meter is known (500 000), but no amount came at the result: a result-pool game pays nothing on the open meter (NoAmount).
        var round = await world.OpenAsync(42, openMeter: 500_000);
        await world.BetAsync(round.Id, (alice, A, 100_000));
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(round.Id, []);
        await world.DealerAsync(42, "A", "3,3", resultPool: null);

        var pop = Assert.IsType<LiveJackpotPop>(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        Assert.Equal((LiveJackpotReason.NoAmount, 0L), (pop.Reason, pop.Paid));
        Assert.Null(pop.Jackpot);
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(1_000_000 - 100_000, await world.Balance(alice));
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveJackpotPop} AND reference_id = {round.Id}"));
    }

    /// <summary>A result-pool jackpot game (a C5 table) over its own database, its Dealer rounds written as the feed writes them.</summary>
    private sealed class C5World
    {
        private readonly LiveWorld _time;

        private C5World(TestDatabase db, LiveWorld time, LiveLease lease)
        {
            Db = db;
            _time = time;
            Lease = lease;
        }

        public TestDatabase Db { get; }

        public static ResultPoolRules Rules { get; } = new();

        public LiveWorld.TestCatalog Catalog { get; } = new(Rules);

        public LiveBetStore Store => new(Db.App, Db.Ledger, Catalog, TimeProvider.System);

        public LiveJackpotStore Jackpot => new(Db.App, Db.Ledger, Catalog);

        public LiveRoundStore Mirror => new(Db.App);

        public TaiXiuWorld Players => _time.Players;

        public LiveLease Lease { get; }

        public static async Task<C5World> CreateAsync(TestDatabase db)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
            var time = await LiveWorld.CreateAsync(db, Ct);
            var store = new LiveBetStore(db.App, db.Ledger, new LiveWorld.TestCatalog(Rules), TimeProvider.System);
            var lease = await store.TryAcquireLeaseAsync(Game, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
                ?? throw new InvalidOperationException("The lease is held elsewhere.");
            return new C5World(db, time, lease);
        }

        /// <summary>The Dealer opens round <paramref name="session"/> with its meter at <paramref name="openMeter"/>; our round opens on it.</summary>
        public async Task<LiveBetRoundRecord> OpenAsync(long session, long openMeter)
        {
            await using (var open = Db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture,
                $"INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet) VALUES ({Game}, {session}, 1, clock_timestamp(), clock_timestamp() + interval '1 minute', 60)")))
            {
                Assert.Equal(1, await open.ExecuteNonQueryAsync(Ct));
            }

            await Mirror.RecordJackpotAsync(Game, session, new LiveJackpotSighting(Amount: openMeter), Ct);
            return await Store.OpenNextAsync(Lease, LiveRoundTiming.Default, Ct) ?? throw new InvalidOperationException("The round did not open.");
        }

        public async Task BetAsync(long roundId, params (TestPlayer Player, short Gate, long Amount)[] bets)
        {
            var outcome = await Store.PostBetBatchAsync(
                LiveWorld.Batch(roundId, [.. bets.Select(bet => LiveWorld.Request(bet.Player, (bet.Gate, bet.Amount)))]), Ct);
            Assert.NotNull(outcome);
        }

        /// <summary>Closes the round as the driver does, the table saying <paramref name="guests"/> it showed (its window moved into the past first).</summary>
        public async Task CloseAsync(long roundId, IReadOnlyList<LiveShownStake> guests)
        {
            await _time.ShiftAsync(roundId, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await Store.CloseDueAsync(Lease, new Shown(guests), Ct));
        }

        /// <summary>
        /// The Dealer's result (104): its slot <paramref name="jackpotRaw"/>, Sunwin's word on whether it popped (by the rules, as the feed's
        /// does), and — a C5 table — the pool it froze at the lock (<paramref name="resultPool"/>, the 104's jackpotAmount, kept as the amount
        /// at result); null when the result carried no amount.
        /// </summary>
        public async Task DealerAsync(long session, string result, string jackpotRaw, long? resultPool)
        {
            if (resultPool is { } pool)
            {
                await Mirror.RecordJackpotAsync(Game, session, new LiveJackpotSighting(AmountAtResult: pool, Raw: jackpotRaw), Ct);
            }

            var popped = Rules.PoppedGates(result, jackpotRaw) is { Count: > 0 };
            Assert.Equal(LiveSettleResult.Settled, (await Mirror.SettleAsync(Game, session, result, null, null, jackpotRaw, popped, DateTimeOffset.UtcNow, Ct)).Result);
        }

        public Task<long> HouseCapitalAsync() => _time.HouseCapitalAsync();

        public Task<long> Balance(TestPlayer player) => Db.Ledger.GetBalanceAsync(player.Main, Ct);

        public Task<ReconciliationReport> ReconcileAsync() =>
            new LedgerReconciler(
                Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance, null, Catalog).RunAsync(Ct);

        private sealed class Shown(IReadOnlyList<LiveShownStake> guests) : ILiveShownStakes
        {
            public short GameId => Game;

            public IReadOnlyList<LiveShownStake>? AtClose(long sessionId) => guests;
        }
    }

    /// <summary>
    /// A result-pool jackpot game's rules: gates A, B, Tie (A pays A at 1.95, B pays B at 2, T pays Tie at 9 and gives A and B back); the
    /// jackpot pops on slot "3,3" on the winning gate; the pool is the amount at the result (<see cref="LiveJackpotPoolSource.ResultAmount"/>).
    /// </summary>
    private sealed class ResultPoolRules : ILiveRules, ILiveJackpotRules
    {
        public short GameId => Game;

        public IReadOnlyList<short> Gates { get; } = [A, B, Tie];

        public LiveStakeLimits Limits { get; } = new(1_000, 1_000, 1_000_000, 1_500_000);

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

        public int RakeBp => 0;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => resultRaw switch
        {
            "A" => new Dictionary<short, int> { [A] = 19_500, [B] = 0, [Tie] = 0 },
            "B" => new Dictionary<short, int> { [A] = 0, [B] = 20_000, [Tie] = 0 },
            "T" => new Dictionary<short, int> { [A] = 10_000, [B] = 10_000, [Tie] = 100_000 },
            _ => null,
        };

        public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw) => (resultRaw, jackpotRaw) switch
        {
            (_, "x") => null,
            ("A", "3,3") => [A],
            ("B", "3,3") => [B],
            ("T", "3,3") => [A, B],
            _ => [],
        };

        public LiveJackpotPoolSource PoolSource => LiveJackpotPoolSource.ResultAmount;

        public string GateWords(short gate) => gate.ToString(CultureInfo.InvariantCulture);

        public string ResultWords(string resultRaw) => resultRaw;
    }
}
