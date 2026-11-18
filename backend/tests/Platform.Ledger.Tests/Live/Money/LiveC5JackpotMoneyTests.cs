using System.Globalization;
using Games.XocDia.C5;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.C5;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The C5 jackpot's steps B1 and B2 (the owner, 2026-11-17 and 2026-11-18: shared as 305/306): a C5 jackpot table (Baccarat 324, Tài Xỉu JP
/// 327, the two-tier Xóc Đĩa JP 329) pays its pops like Sunwin 305/306, but the pool is the amount the round froze at its RESULT (<c>jackpot_amount_at_result</c>, the progressive meter at the lock), NOT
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

    /// <summary>
    /// Step B2, on Xóc Đĩa JP 329's own rules: a MINOR pop — its round as the live pop of 18/11 (the GRAND's meter 382,673,580 when it opened,
    /// slot "minorJP,minorJP,minorJP,4_red", bowl "4", the 104's pool 45,473,620) — pays the MINOR's pool on the bonus gate 4 Đỏ by stake,
    /// not the GRAND meter it opened with; Chẵn, a winning gate too, is no popped gate.
    /// </summary>
    [Fact]
    public async Task A_two_tier_pop_pays_the_popped_tiers_pool_on_the_bonus_gate_not_the_grand_meter_it_opened_with()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await C5World.CreateAsync(db, new LiveRulesCatalog().RulesOf(329)!);
        var fourRed = XocDiaC5Gates.GateOf(global::Games.XocDia.Gate.FourRed);
        var even = XocDiaC5Gates.GateOf(global::Games.XocDia.Gate.Even);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var carol = await world.Players.PlayerAsync(1_000_000, Ct);

        var round = await world.OpenAsync(862_022, openMeter: 382_673_580);
        await world.BetAsync(round.Id, (alice, fourRed, 300_000), (carol, even, 200_000));
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(round.Id, [new(7, "khach7", fourRed, 100_000)]);
        await world.DealerAsync(862_022, "4", "minorJP,minorJP,minorJP,4_red", resultPool: 45_473_620, popped: true);

        var pop = Assert.IsType<LiveJackpotPop>(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        // The MINOR's pool on 4 Đỏ: alice 300 000 + the guest 100 000 = 400 000 ⇒ alice 3/4, the guest 1/4, nothing left over.
        Assert.Equal((LiveJackpotReason.Shared, 45_473_620L, 400_000L, 34_105_215L), (pop.Reason, pop.Jackpot!.Value, pop.Staked, pop.Paid));
        Assert.Equal([fourRed], pop.Gates);
        Assert.Equal(
            [(true, alice.Id, 300_000L, 34_105_215L), (false, 7L, 100_000L, 11_368_405L)],
            pop.Shares.Select(s => (s.Wallet, s.PersonId, s.Stake, s.Won)).OrderByDescending(s => s.Wallet).ThenBy(s => s.PersonId).ToList());
        Assert.Equal(house - 34_105_215, await world.HouseCapitalAsync());

        // The round settles as the page pays (4 Đỏ 15.5, Chẵn 1.95) and the reconciliation sees nothing wrong.
        Assert.True(await world.Store.SettleAsync(world.Lease, round.Id, Ct));
        Assert.Equal(1_000_000 - 300_000 + 34_105_215 + 4_650_000, await world.Balance(alice));
        Assert.Equal(1_000_000 - 200_000 + 390_000, await world.Balance(carol));
        Assert.DoesNotContain(
            (await world.ReconcileAsync()).Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
    }

    /// <summary>
    /// 329's upstream raises its pop flag on a slot of three reels on one NUMBER too, the bowl winning its bonus gate (7 rounds of the prod
    /// mirror 17–18/11: the slot's multiplier, none of them a pop of
    /// its history). Such a round pops nothing of ours — no pop, no transfer, no violation — and is no notice of the upstream and the rules
    /// apart (<see cref="ILiveJackpotRules.FlagIsNotAPop"/>). A slot of one TIER flagged where the bowl does not win the bonus gate is still
    /// noticed: it may be a pop the rules miss. The control: a flagged tier pop the rules name is no notice either.
    /// </summary>
    [Fact]
    public async Task A_flag_on_a_slot_of_one_number_pops_nothing_and_is_no_notice_but_a_flagged_tier_slot_the_rules_do_not_pop_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await C5World.CreateAsync(db, new LiveRulesCatalog().RulesOf(329)!);
        var odd = XocDiaC5Gates.GateOf(global::Games.XocDia.Gate.Odd);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);

        // A slot of one number, flagged, the bowl on its gate (Lẻ, "1"): nothing is shared.
        var round = await world.OpenAsync(71, openMeter: 382_673_580);
        await world.BetAsync(round.Id, (alice, odd, 100_000));
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(round.Id, []);
        await world.DealerAsync(71, "1", "2,2,2,odd", resultPool: null, popped: true);
        Assert.Null(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.True(await world.Store.SettleAsync(world.Lease, round.Id, Ct));

        // 72: a tier's slot flagged, but the bowl ("2") does not win its bonus gate 4 Đỏ · 73: a tier's pop the rules name.
        await using (var rounds = db.Admin.CreateCommand(
            """
            INSERT INTO game.live_round (game_id, session_id, phase, result_raw, lightning, result_at, result_recorded_at, jackpot_raw, is_jackpot)
            VALUES (329, 72, 2, '2|', '', now(), now(), 'minorJP,minorJP,minorJP,4_red', true),
                   (329, 73, 2, '4|', '', now(), now(), 'grandJP,grandJP,grandJP,4_red', true)
            """))
        {
            Assert.Equal(2, await rounds.ExecuteNonQueryAsync(Ct));
        }

        var report = await world.ReconcileAsync();

        Assert.DoesNotContain(report.Violations, v => v.Check.ToString().StartsWith("Livestream", StringComparison.Ordinal));
        var apart = report.Notices.Where(n => n.Detail.Contains("Sunwin", StringComparison.Ordinal)).ToList();
        Assert.Equal([72L], apart.Select(n => n.Subject));
        Assert.Contains("narrower than Sunwin's", apart[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// The game's jackpot start (V434; the lead's review of step B, 2026-11-18). A C5 jackpot table turned on keeps, in the reconciliation's
    /// two-day window, the rounds its old hosts settled with no decision — prod had 9 of 324, 4 of 327 and 17 of 329 whose Dealer popped —:
    /// they are before the game's start and no violation. The first decision of a host that pays its pops starts it, once; a round settled
    /// after it with no decision is a missed pop, a violation. While the start is not set and the game's rounds settle, a notice says the
    /// check is blind. The start is set once, from not yet to an instant: the runtime role moves it neither on nor back.
    /// </summary>
    [Fact]
    public async Task Rounds_settled_before_the_games_jackpot_start_are_not_held_to_its_rules_and_one_missed_after_it_is()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await C5World.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        Assert.Equal("infinity", await StartAsync(db));

        // An old host's round: the Dealer popped on A, the round settled with no decision.
        var before = await world.OpenAsync(51, openMeter: 500_000);
        await world.BetAsync(before.Id, (alice, A, 100_000));
        await world.CloseAsync(before.Id, []);
        await world.DealerAsync(51, "A", "3,3", resultPool: 884_000);
        Assert.True(await world.Store.SettleAsync(world.Lease, before.Id, Ct));
        var early = await world.ReconcileAsync();
        Assert.Empty(MissedPops(early));
        // Not a violation, but said: the game pays a jackpot, its start is not set, and its rounds settle (the lead's review of step B).
        var notStarted = Assert.Single(early.Notices, n => n.Detail.Contains("has not started", StringComparison.Ordinal));
        Assert.Equal((long?)Game, notStarted.Subject);
        Assert.Contains("1 round(s) of ours settled in the last hour", notStarted.Detail, StringComparison.Ordinal);

        // The first decision starts the game's jackpot; the round it decides is clean.
        var decided = await world.OpenAsync(52, openMeter: 500_000);
        await world.BetAsync(decided.Id, (alice, A, 100_000));
        await world.CloseAsync(decided.Id, []);
        await world.DealerAsync(52, "A", "3,3", resultPool: 900_000);
        Assert.Equal(LiveJackpotReason.Shared, Assert.IsType<LiveJackpotPop>(await world.Jackpot.DecideAsync(world.Lease, decided.Id, Ct)).Reason);
        Assert.True(await world.Store.SettleAsync(world.Lease, decided.Id, Ct));
        Assert.Equal(
            "true true",
            await db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture,
                $"""
                SELECT ((SELECT settled_at FROM game.live_bet_round WHERE id = {before.Id}) < s.since)::text
                       || ' ' || ((SELECT settled_at FROM game.live_bet_round WHERE id = {decided.Id}) >= s.since)::text
                  FROM game.live_jackpot_start AS s WHERE s.game_id = {Game}
                """)));
        var started = await world.ReconcileAsync();
        Assert.Empty(MissedPops(started));
        Assert.DoesNotContain(started.Notices, n => n.Detail.Contains("has not started", StringComparison.Ordinal));

        // A round settled after the start with no decision: its pop is missed.
        var missed = await world.OpenAsync(53, openMeter: 500_000);
        await world.BetAsync(missed.Id, (alice, A, 100_000));
        await world.CloseAsync(missed.Id, []);
        await world.DealerAsync(53, "A", "3,3", resultPool: 910_000);
        Assert.True(await world.Store.SettleAsync(world.Lease, missed.Id, Ct));
        Assert.Equal([(long?)missed.Id], MissedPops(await world.ReconcileAsync()));

        // Set once: another store's decision moves nothing; the runtime role moves it neither on nor back to not yet.
        var since = await StartAsync(db);
        Assert.NotEqual("infinity", since);
        Assert.Null(await new LiveJackpotStore(db.App, db.Ledger, world.Catalog).DecideAsync(world.Lease, missed.Id, Ct));
        Assert.Equal(since, await StartAsync(db));
        foreach (var to in new[] { "clock_timestamp()", "'infinity'", "'-infinity'" })
        {
            await using var move = db.App.CreateCommand(
                string.Create(CultureInfo.InvariantCulture, $"UPDATE game.live_jackpot_start SET since = {to} WHERE game_id = {Game}"));
            Assert.Equal("GAM02", (await Assert.ThrowsAsync<PostgresException>(() => move.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        Assert.Equal(since, await StartAsync(db));
    }

    private static Task<string> StartAsync(TestDatabase db) =>
        db.ScalarAsync<string>(string.Create(CultureInfo.InvariantCulture, $"SELECT since::text FROM game.live_jackpot_start WHERE game_id = {Game}"));

    private static long?[] MissedPops(ReconciliationReport report) =>
        [.. report.Violations.Where(v => v.Check == ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay).Select(v => v.Subject).Order()];

    /// <summary>A result-pool jackpot game (a C5 table) over its own database, its Dealer rounds written as the feed writes them.</summary>
    private sealed class C5World
    {
        private readonly LiveWorld _time;

        private C5World(TestDatabase db, LiveWorld time, LiveLease lease, ILiveRules rules)
        {
            Db = db;
            _time = time;
            Lease = lease;
            Rules = rules;
            Catalog = new LiveWorld.TestCatalog(rules);
        }

        public TestDatabase Db { get; }

        /// <summary>The game's rules: the test's own result-pool rules (game 327), or a lane's real ones.</summary>
        public ILiveRules Rules { get; }

        public short GameId => Rules.GameId;

        public LiveWorld.TestCatalog Catalog { get; }

        public LiveBetStore Store => new(Db.App, Db.Ledger, Catalog, TimeProvider.System);

        public LiveJackpotStore Jackpot => new(Db.App, Db.Ledger, Catalog);

        public LiveRoundStore Mirror => new(Db.App);

        public TaiXiuWorld Players => _time.Players;

        public LiveLease Lease { get; }

        public static Task<C5World> CreateAsync(TestDatabase db) => CreateAsync(db, new ResultPoolRules());

        public static async Task<C5World> CreateAsync(TestDatabase db, ILiveRules rules)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(rules.GameId, open: true, "the tests", "open for the tests", Ct));
            var time = await LiveWorld.CreateAsync(db, Ct);
            var store = new LiveBetStore(db.App, db.Ledger, new LiveWorld.TestCatalog(rules), TimeProvider.System);
            var lease = await store.TryAcquireLeaseAsync(rules.GameId, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
                ?? throw new InvalidOperationException("The lease is held elsewhere.");
            return new C5World(db, time, lease, rules);
        }

        /// <summary>The Dealer opens round <paramref name="session"/> with its meter at <paramref name="openMeter"/>; our round opens on it.</summary>
        public async Task<LiveBetRoundRecord> OpenAsync(long session, long openMeter)
        {
            await using (var open = Db.Admin.CreateCommand(string.Create(CultureInfo.InvariantCulture,
                $"INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet) VALUES ({GameId}, {session}, 1, clock_timestamp(), clock_timestamp() + interval '1 minute', 60)")))
            {
                Assert.Equal(1, await open.ExecuteNonQueryAsync(Ct));
            }

            await Mirror.RecordJackpotAsync(GameId, session, new LiveJackpotSighting(Amount: openMeter), Ct);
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
            Assert.Equal(1, await Store.CloseDueAsync(Lease, new Shown(GameId, guests), Ct));
        }

        /// <summary>
        /// The Dealer's result (104): its slot <paramref name="jackpotRaw"/>, the upstream's word on whether it popped (<paramref name="popped"/>;
        /// by default by the rules), and — a C5 table — the pool it froze at the lock (<paramref name="resultPool"/>, the 104's jackpotAmount,
        /// kept as the amount at result); null when the result carried no amount.
        /// </summary>
        public async Task DealerAsync(long session, string result, string jackpotRaw, long? resultPool, bool? popped = null)
        {
            if (resultPool is { } pool)
            {
                await Mirror.RecordJackpotAsync(GameId, session, new LiveJackpotSighting(AmountAtResult: pool, Raw: jackpotRaw), Ct);
            }

            var flag = popped ?? ((ILiveJackpotRules)Rules).PoppedGates(result, jackpotRaw) is { Count: > 0 };
            // A table whose results carry a lightning (329, live-core-15) settles with its slot's, as the feed does.
            var settled = C5GameOptions.All.Single(game => game.GameId == GameId).SlotLightning is { } lightningOf
                ? await Mirror.SettleWithLightningAsync(GameId, session, result, lightningOf(jackpotRaw)!, null, jackpotRaw, flag, DateTimeOffset.UtcNow, Ct)
                : await Mirror.SettleAsync(GameId, session, result, null, null, jackpotRaw, flag, DateTimeOffset.UtcNow, Ct);
            Assert.Equal(LiveSettleResult.Settled, settled.Result);
        }

        public Task<long> HouseCapitalAsync() => _time.HouseCapitalAsync();

        public Task<long> Balance(TestPlayer player) => Db.Ledger.GetBalanceAsync(player.Main, Ct);

        public Task<ReconciliationReport> ReconcileAsync() =>
            new LedgerReconciler(
                Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance, null, Catalog).RunAsync(Ct);

        private sealed class Shown(short game, IReadOnlyList<LiveShownStake> guests) : ILiveShownStakes
        {
            public short GameId => game;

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
