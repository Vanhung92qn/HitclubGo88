using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The gen-B portals' Live versions settled on real PostgreSQL by the catalog's own rules (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2b): Tài Xỉu
/// Live 2305 pays its side 1.97 with no rake and holds a player to one side; Xóc Đĩa Live 2306 pays the image's table, takes 2 % of each
/// win into the house's rake account in the same ledger transaction, and lets a player hold both Chẵn and Lẻ. The ledger holds and the
/// reconciliation, settling each round again by the same rules, finds nothing.
/// </summary>
public sealed class LiveGenBRulesMoneyTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_catalog_names_the_gen_B_rules_by_their_gids()
    {
        var catalog = new LiveRulesCatalog();

        Assert.IsType<global::Games.TaiXiu.LiveBigSmall.TaiXiuLiveBigSmallRules>(catalog.RulesOf(2305));
        Assert.IsType<global::Games.XocDia.LiveSevenGates.XocDiaLiveSevenGatesRules>(catalog.RulesOf(2306));
        Assert.Equal(2305, catalog.RulesOf(2305)!.GameId);
        Assert.Equal(2306, catalog.RulesOf(2306)!.GameId);
    }

    [Fact]
    public async Task Tai_Xiu_Live_gen_B_pays_its_side_1_97_with_no_rake_and_holds_a_player_to_one_side()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await GenBWorld.CreateAsync(db, 2305);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var bob = await game.World.Players.PlayerAsync(Funds, Ct);
        var round = await game.OpenAsync(1);

        var outcome = await game.BetAsync(round.Id, Request(alice, (1, 1_000)), Request(bob, (2, 3_000)));
        Assert.All(outcome.Answers.Values, answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
        var other = Request(alice, (2, 1_000));
        Assert.Equal(LiveBetRefusal.ExclusiveGate, (await game.BetAsync(round.Id, other)).Answers[other.RequestId].Refusal);

        // 4-5-6 is 15: Tài.
        await game.SettleOnAsync(round, "456");

        Assert.Equal(Funds - 1_000 + 1_970, await game.World.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 3_000, await game.World.BalanceAsync(bob.Main, Ct));
        Assert.Equal(0, await game.World.HouseRakeAsync());
        Assert.Equal(4_000 - 1_970, await game.World.HouseCapitalAsync());
        Assert.Equal("3 0", $"{await game.World.RoundAsync(round.Id, "status")} {await game.World.RoundAsync(round.Id, "rake_bp")}");
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task Xoc_Dia_Live_gen_B_pays_the_images_table_less_2_percent_of_each_win_booked_to_the_rake_account()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await GenBWorld.CreateAsync(db, 2306);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var bob = await game.World.Players.PlayerAsync(Funds, Ct);

        // 2 red: Chẵn and 2 Đỏ 2 Trắng win. Alice holds Chẵn AND Lẻ (no exclusive gates) and 2 Đỏ 2 Trắng: 1 980 + 2 617, raked 20 + 33.
        var even = await game.OpenAsync(1);
        var taken = await game.BetAsync(even.Id, Request(alice, (1, 1_000), (2, 1_000), (7, 1_000)), Request(bob, (3, 1_000)));
        Assert.All(taken.Answers.Values, answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
        await game.SettleOnAsync(even, "2");

        // 1 red, 3 white: Lẻ and 1 Đỏ 3 Trắng win, its mirror 3 Đỏ 1 Trắng loses. Alice 3 940 (raked 60), bob 1 980 on Lẻ (raked 20).
        var odd = await game.OpenAsync(2);
        await game.BetAsync(odd.Id, Request(alice, (6, 1_000), (5, 1_000)), Request(bob, (2, 1_000), (4, 1_000)));
        await game.SettleOnAsync(odd, "1");

        // No red: 4 Trắng pays 15 700 (raked 300).
        var white = await game.OpenAsync(3);
        await game.BetAsync(white.Id, Request(bob, (4, 1_000)));
        await game.SettleOnAsync(white, "0");

        Assert.Equal(Funds - 3_000 + 1_980 + 2_617 - 2_000 + 3_940, await game.World.BalanceAsync(alice.Main, Ct));
        Assert.Equal(Funds - 1_000 - 2_000 + 1_980 - 1_000 + 15_700, await game.World.BalanceAsync(bob.Main, Ct));
        Assert.Equal("4597 53|0 0", await PlayersOfAsync(db, even.Id));
        Assert.Equal("3940 60|1980 20", await PlayersOfAsync(db, odd.Id));
        Assert.Equal(53 + 60 + 20 + 300, await game.World.HouseRakeAsync());
        Assert.Equal("200 200 200", string.Join(' ', [await game.World.RoundAsync(even.Id, "rake_bp"), await game.World.RoundAsync(odd.Id, "rake_bp"), await game.World.RoundAsync(white.Id, "rake_bp")]));

        // Each round's rake is a line of the round's own settlement on the rake account.
        foreach (var (round, rake) in new[] { (even, 53L), (odd, 80L), (white, 300L) })
        {
            Assert.Equal(rake, await db.ScalarAsync<long>(
                $"""
                SELECT coalesce(sum(e.amount), 0)::bigint FROM ledger.entry AS e
                  JOIN ledger.transaction AS t ON t.id = e.transaction_id
                  JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {(short)AccountKind.HouseRake}
                 WHERE t.reference_kind = {LedgerReferenceKind.LiveRound} AND t.reference_id = {round.Id} AND t.idempotency_key = 'live:settle:{round.Id}'
                """));
        }

        await game.AssertHoldsAsync();
    }

    private static Task<string> PlayersOfAsync(TestDatabase db, long roundId) => db.ScalarAsync<string>(
        $"SELECT string_agg(returned || ' ' || rake, '|' ORDER BY player_id) FROM game.live_bet_player WHERE round_id = {roundId}");

    /// <summary>A gen-B live game over its own database: the world's Dealer and players and clock, the catalog's rules for the money.</summary>
    private sealed class GenBWorld
    {
        private readonly LiveLease _lease;

        private GenBWorld(LiveWorld world, LiveBetStore store, LiveLease lease)
        {
            World = world;
            Store = store;
            _lease = lease;
        }

        public LiveWorld World { get; }

        public LiveBetStore Store { get; }

        private static LiveRulesCatalog Catalog { get; } = new();

        public static async Task<GenBWorld> CreateAsync(TestDatabase db, short game)
        {
            var world = await LiveWorld.CreateAsync(db, Ct, game: game);
            var store = new LiveBetStore(db.App, db.Ledger, Catalog, TimeProvider.System);
            var lease = await store.TryAcquireLeaseAsync(game, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
                ?? throw new InvalidOperationException("The lease is held elsewhere.");
            return new GenBWorld(world, store, lease);
        }

        /// <summary>The Dealer opens round <paramref name="session"/> (a minute to bet) and ours opens on it.</summary>
        public async Task<LiveBetRoundRecord> OpenAsync(long session)
        {
            await World.DealerOpensAsync(session, TimeSpan.FromMinutes(1), Ct);
            return await Store.OpenNextAsync(_lease, Timing, Ct) ?? throw new InvalidOperationException("The round did not open.");
        }

        public Task<LiveBetBatchOutcome> BetAsync(long roundId, params LiveBetRequest[] requests) => Store.PostBetBatchAsync(Batch(roundId, requests), Ct);

        /// <summary>Closes the round (its window moved into the past), has the Dealer give <paramref name="raw"/>, and settles on it.</summary>
        public async Task SettleOnAsync(LiveBetRoundRecord round, string raw)
        {
            await World.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await Store.CloseDueAsync(_lease, Ct));
            Assert.Equal(LiveSettleResult.Settled, (await World.DealerResultAsync(round.SessionId, raw, Ct)).Result);
            Assert.True(await Store.SettleAsync(_lease, round.Id, Ct));
            Assert.Equal(0, await World.EscrowAsync(round.Id, Ct));
        }

        /// <summary>The ledger's invariants hold, and the reconciliation, settling every round again by the catalog's rules, finds nothing.</summary>
        public async Task AssertHoldsAsync()
        {
            var invariants = await LedgerInvariants.CheckAsync(World.Db, Ct);
            Assert.True(invariants.Accounts > 0);
            Assert.Empty(invariants.Violations);
            var report = await new LedgerReconciler(
                World.Db.App, new OutboxMonitor(World.Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance, null, Catalog).RunAsync(Ct);
            Assert.Empty(report.Violations);
        }
    }
}
