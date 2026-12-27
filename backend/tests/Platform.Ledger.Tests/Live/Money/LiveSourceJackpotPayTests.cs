using System.Text.Json.Nodes;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The pops of HITCLUB's jackpot shared at our Live tables (V813, LiveBetStore.SourceJackpot, docs/THIET-KE-HU.md §13.10) on real PostgreSQL:
/// a pop told whole with its round's result is paid before the settlement, one told by the source's history alone is paid after it, and a round
/// pays once whichever comes first, however often it is told, whatever died in between; nothing is paid before the start is set, nor on a word
/// the source did not give.
/// </summary>
public sealed class LiveSourceJackpotPayTests(PostgresFixture fixture)
{
    private const short TaiXiu = LiveJackpotAdmin.TaiXiuGameId;
    private const short XocDia = LiveJackpotAdmin.XocDiaGameId;
    private const long Funds = 100_000;

    /// <summary>The jackpot told with the result of the round before.</summary>
    private const long Shown = 900_000_000;

    /// <summary>Two names of the virtual table on gate 1 — 40,000 — and one on gate 2.</summary>
    private static readonly JackpotClose Guests = new(
        200_000,
        new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [1] = [new JackpotStake(7_000_000_001, "Thu Trang", 30_000), new JackpotStake(7_000_000_002, "Hoang Nam", 10_000)],
            [2] = [new JackpotStake(7_000_000_003, "Kim Ngan", 160_000)],
        });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Chẵn, the rules' gate 1 at Live Xóc Đĩa; Tài at Live Tài Xỉu is 1 for both.</summary>
    private static int EidOf(short game) => game == XocDia ? 5 : 1;

    [Fact]
    public async Task A_pop_told_with_the_result_pays_once_before_the_settlement_of_the_jackpot_shown_whenever_and_however_often_the_history_comes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var (alice, bob) = (await game.PlayerAsync(), await game.PlayerAsync());
        var round = await game.RoundAsync(2, Request(alice, (1, 10_000)), Request(bob, (2, 5_000)));
        await game.PopAsync(2, amount: null);
        await game.ResultAsync(round);

        // Two turns at once, the second waiting for the first: one decides.
        var decided = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => game.Store.ShareSourcePopAsync(game.Lease, round.Id, game.Shows, Ct)));
        var decision = Assert.Single(decided.OfType<LiveSourcePopDecision>());
        Assert.Equal((false, Shown, 1), (decision.Late, decision.Pop!.Amount!.Value, decision.Pop.Gate));
        Assert.Equal([2], decision.Pop.Results!);

        // alice's 10,000 of the gate's 50,000; bob stands on another gate.
        const long won = Shown / 5;
        var paid = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => game.Store.PaySourcePopsAsync(XocDia, round.Id, Ct)));
        Assert.Contains(paid.SelectMany(tries => tries), payment => payment is { Failure: null, Paid: { Late: false } shares } && shares.Players.Single() is { Stake: 10_000, Won: won });
        Assert.Equal((Funds - 10_000 + won, Funds - 5_000), (await game.BalanceAsync(alice), await game.BalanceAsync(bob)));
        Assert.Equal("2 true", $"{await game.World.RoundAsync(round.Id, "status")} {await game.World.RoundAsync(round.Id, "jackpot_paid")}");
        // The portal's own step, and an operator's void, find nothing of theirs to do on the round.
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, game.Shows, Ct));
        Assert.False(await game.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));
        await game.SettleAsync(round);
        var balance = await game.BalanceAsync(alice);

        // The history, once as it was shown and once more; then told of another amount: compared, no money follows it.
        await game.PopAsync(2, Shown);
        await game.PopAsync(2, Shown);
        Assert.Null(await game.LateAsync());
        await game.PopAsync(2, Shown + 1);
        Assert.Null(await game.LateAsync());
        Assert.Empty(await game.Store.PaySourcePopsAsync(XocDia, null, Ct));
        Assert.Equal(Shown, await game.Source.ReadSharedAsync(XocDia, 2, Ct));

        Assert.Equal((balance, 1L), (await game.BalanceAsync(alice), await game.PayoutsAsync()));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_history_in_before_the_settlement_gives_the_amount_and_guests_alone_share_a_pop_nobody_is_paid_for()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var alice = await game.PlayerAsync();
        var round = await game.RoundAsync(2, Request(alice, (1, 10_000)));
        await game.PopAsync(2, amount: null);
        await game.PopAsync(2, 500_000_000);
        await game.JackpotAsync(2, 10_000_000);
        await game.ResultAsync(round);
        Assert.Equal(500_000_000, (await game.Store.ShareSourcePopAsync(game.Lease, round.Id, game.Shows, Ct))!.Pop!.Amount);
        Assert.Equal(100_000_000, Assert.Single(await game.Store.PaySourcePopsAsync(XocDia, round.Id, Ct)).Paid!.Players.Single().Won);
        await game.SettleAsync(round);

        // Nobody of ours bet: no guest is kept, the pop is the table's to show, and no money moves.
        var bare = await game.RoundAsync(3);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        await game.PopAsync(3, amount: null);
        await game.ResultAsync(bare);
        Assert.Equal(10_000_000, (await game.Store.ShareSourcePopAsync(game.Lease, bare.Id, game.Shows, Ct))!.Pop!.Amount);
        Assert.Null(Assert.Single(await game.Store.PaySourcePopsAsync(XocDia, bare.Id, Ct)).Paid);
        await game.SettleAsync(bare);
        Assert.Equal((false, 1L), (bool.Parse(await game.World.RoundAsync(bare.Id, "jackpot_paid")), await game.PayoutsAsync()));
        await game.AssertHoldsAsync();
    }

    /// <summary>
    /// Live Tài Xỉu's result names no gate, and neither table knows the amount when the jackpot was not heard at the round before: the round
    /// settles without a word of the pop, and the history pays it, on the guests kept at the close.
    /// </summary>
    [Theory]
    [InlineData(TaiXiu)]
    [InlineData(XocDia)]
    public async Task A_pop_the_result_did_not_tell_whole_is_paid_once_the_history_does(short gid)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, gid, before: gid == XocDia ? null : Shown);
        var alice = await game.PlayerAsync();
        var round = await game.RoundAsync(2, Request(alice, (1, 10_000)));
        await game.Source.RecordAsync(new LiveSourcePop(gid, 2, gid == XocDia ? EidOf(gid) : null, gid == XocDia ? (short)1 : null, null), Ct);
        await game.ResultAsync(round);
        Assert.Null(await game.Store.ShareSourcePopAsync(game.Lease, round.Id, game.Shows, Ct));
        Assert.Empty(await game.Store.PaySourcePopsAsync(gid, round.Id, Ct));
        await game.SettleAsync(round);
        Assert.Null(await game.LateAsync());
        var balance = await game.BalanceAsync(alice);

        // By now this host's table would say another thing of the round: what was kept at its close counts.
        await game.PopAsync(2, 700_000_000);
        var late = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => game.Store.ShareLateSourcePopAsync(game.Lease, new Shows(gid, null), Ct)));
        var decision = Assert.Single(late.OfType<LiveSourcePopDecision>());
        Assert.Equal((true, 700_000_000L), (decision.Late, decision.Pop!.Amount!.Value));
        var paid = Assert.Single(await game.Store.PaySourcePopsAsync(gid, null, Ct)).Paid!;
        Assert.Equal((true, (short)1, 2L, 140_000_000L), (paid.Late, paid.Gate, paid.SessionId, paid.Players.Single().Won));
        await game.PopAsync(2, 700_000_000);
        Assert.Null(await game.LateAsync());
        Assert.Empty(await game.Store.PaySourcePopsAsync(gid, null, Ct));

        Assert.Equal((balance + 140_000_000, 1L), (await game.BalanceAsync(alice), await game.PayoutsAsync()));
        Assert.Equal("false", await game.World.RoundAsync(round.Id, "jackpot_paid"));
        await game.AssertHoldsAsync();
    }

    /// <summary>The host dies with the pop decided and its payment failed; the round settles, and the host after it pays, once.</summary>
    [Fact]
    public async Task A_payment_that_fails_holds_no_settlement_and_the_next_host_makes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var alice = await game.PlayerAsync();
        var round = await game.RoundAsync(2, Request(alice, (1, 10_000)));
        await game.PopAsync(2, amount: null);
        await game.ResultAsync(round);

        var broken = NpgsqlDataSource.Create(db.AppConnectionString);
        await broken.DisposeAsync();
        var dying = new LiveBetStore(db.App, TestDatabase.LedgerOver(broken), new LiveRulesCatalog(), TimeProvider.System);
        Assert.NotNull(await dying.ShareSourcePopAsync(game.Lease, round.Id, game.Shows, Ct));
        Assert.IsType<ObjectDisposedException>(Assert.Single(await dying.PaySourcePopsAsync(XocDia, round.Id, Ct)).Failure);
        Assert.StartsWith("ObjectDisposedException", await db.ScalarAsync<string>("SELECT pay_error FROM game.live_source_pop_outcome"), StringComparison.Ordinal);

        // The other host takes the game over: the first may decide nothing more, and the round settles there.
        Assert.True(await game.Store.OfferLeaseAsync(game.Lease, Ct));
        var next = await game.Store.TryAcquireLeaseAsync(XocDia, "host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        await game.Store.DecidePortalJackpotAsync(next!, round.Id, game.Shows, Ct);
        Assert.Null(await game.Store.ShareSourcePopAsync(next!, round.Id, game.Shows, Ct));
        Assert.True(await game.Store.SettleAsync(next!, round.Id, Ct));
        Assert.Equal(0L, await game.PayoutsAsync());
        var balance = await game.BalanceAsync(alice);

        // Not tried again before its minute, then paid with the jackpot's switch off or not, and by no other key.
        await game.PopAsync(2, Shown);
        Assert.Null(await game.Store.ShareLateSourcePopAsync(next!, game.Shows, Ct));
        Assert.Empty(await game.Store.PaySourcePopsAsync(XocDia, null, Ct));
        await AsOwnerAsync(db, "UPDATE game.live_source_pop_outcome SET pay_tried_at = pay_tried_at - interval '61 seconds'");
        Assert.NotNull(Assert.Single(await game.Store.PaySourcePopsAsync(XocDia, null, Ct)).Paid);
        Assert.Empty(await game.Store.PaySourcePopsAsync(XocDia, null, Ct));
        Assert.Equal((balance + (Shown / 5), 1L), (await game.BalanceAsync(alice), await game.PayoutsAsync()));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_pop_that_cannot_be_shared_pays_nothing_and_says_why()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var alice = await game.PlayerAsync();

        // Refunded: no Dealer result ever came.
        var voided = await game.RoundAsync(2, Request(alice, (1, 1_000)));
        Assert.True(await game.Store.VoidByOperatorAsync(voided.Id, "the tests", Ct));
        // Another gate than alice's; a gate that is none of the game's; a table that could not say what it showed.
        await EndAsync(3, game.Shows);
        await EndAsync(4, game.Shows);
        await EndAsync(5, new Shows(XocDia, null));
        await game.PopAsync(2, 1_000_000);
        await game.Source.RecordAsync(new LiveSourcePop(XocDia, 3, 6, LiveSourceGates.GateOf(XocDia, 6), 1_000_000), Ct);
        await game.Source.RecordAsync(new LiveSourcePop(XocDia, 4, 9, null, 1_000_000), Ct);
        await game.PopAsync(5, 1_000_000);

        var reasons = new List<LiveSourcePopUnshared?>();
        while (await game.LateAsync() is { } decision)
        {
            Assert.Null(decision.Pop);
            reasons.Add(decision.Reason);
        }

        Assert.Equal([LiveSourcePopUnshared.RoundVoided, LiveSourcePopUnshared.NoPlayer, LiveSourcePopUnshared.GateUnknown, LiveSourcePopUnshared.GuestsUnknown], reasons);
        Assert.Empty(await game.Store.PaySourcePopsAsync(XocDia, null, Ct));
        Assert.Equal(0L, await game.PayoutsAsync());
        await game.AssertHoldsAsync();

        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var source = JsonNode.Parse(await new LiveJackpotAdmin(backoffice).TableAsync(XocDia, Ct))!["source"]!;
        Assert.NotNull(source["paidSince"]);
        Assert.Equal([4, 2, 3, 1], source["pops"]!.AsArray().Select(pop => (int)pop!["reason"]!));

        async Task EndAsync(int session, Shows shows)
        {
            var round = await game.RoundAsync(session, shows, Request(alice, (1, 1_000)));
            await game.ResultAsync(round);
            await game.SettleAsync(round);
        }
    }

    /// <summary>🔴 Nothing is paid until the database's owner says from when, and the runtime role neither says it nor pops what no source told.</summary>
    [Fact]
    public async Task Nothing_is_shared_before_the_start_nor_popped_that_the_source_did_not_tell()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia, starts: false);
        Assert.Equal("2305=infinity,2306=infinity", await db.ScalarAsync<string>("SELECT string_agg(game_id || '=' || since::text, ',' ORDER BY game_id) FROM game.live_source_pay"));
        await RefusedAsync(db, "UPDATE game.live_source_pay SET since = now()", "42501");

        var alice = await game.PlayerAsync();
        var before = await game.RoundAsync(2, Request(alice, (1, 10_000)));
        await game.PopAsync(2, Shown);
        await game.ResultAsync(before);
        Assert.Null(await game.Store.ShareSourcePopAsync(game.Lease, before.Id, game.Shows, Ct));
        await RefusedAsync(db, Pop(before.Id, 2, Shown), "GAM02");
        await game.SettleAsync(before);
        Assert.Null(await game.LateAsync());

        // Started: a round opened before it stays unpaid, and one after it pops what was told, no other amount, gate or round.
        await AsOwnerAsync(db, "UPDATE game.live_source_pay SET since = now()");
        Assert.Null(await game.LateAsync());
        await AsOwnerAsync(db, "UPDATE game.live_source_pay SET since = now() - interval '1 hour'");
        await RefusedAsync(db, Pop(before.Id, 2, Shown + 1), "GAM02");
        await RefusedAsync(db, Pop(before.Id, 3, Shown), "GAM02");
        await RefusedAsync(db, Pop(before.Id, 2, Shown, gate: 2), "GAM02");
        await RefusedAsync(db, Pop(before.Id, 2, Shown, gid: 2009), "GAM02");
        Assert.Equal(0L, await game.PayoutsAsync());

        static string Pop(long round, long session, long amount, int gate = 1, short gid = XocDia) =>
            $"""
             INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status, decided_at, amount, results, origin)
             VALUES ({gid}, {round}, {session}, {gate}, now(), 'source', 2, now(), {amount}, ARRAY[2]::smallint[], 3)
             """;
    }

    [Fact]
    public async Task The_reconciliation_reports_a_players_pop_nothing_came_of_and_an_outcome_the_round_does_not_bear_out()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var alice = await game.PlayerAsync();
        var round = await game.RoundAsync(2, Request(alice, (1, 10_000)));
        await game.PopAsync(2, Shown);
        await game.ResultAsync(round);
        Assert.NotNull(await game.Store.ShareSourcePopAsync(game.Lease, round.Id, game.Shows, Ct));
        await game.Store.PaySourcePopsAsync(XocDia, round.Id, Ct);
        await game.SettleAsync(round);
        await game.AssertHoldsAsync();

        // Its outcome lost, a pop called the source's that nothing holds — and, ten minutes on, a player owed.
        await AsOwnerAsync(db, "DELETE FROM game.live_source_pop_outcome");
        await AssertToldAsync(1);
        await AsOwnerAsync(
            db,
            "UPDATE game.live_source_pop SET amount_told_at = amount_told_at - interval '11 minutes'; UPDATE game.live_bet_round SET settled_at = settled_at - interval '11 minutes'");
        await AssertToldAsync(2);

        // Said to have no player, or refunded.
        foreach (var reason in new[] { 3, 1 })
        {
            await AsOwnerAsync(db, $"DELETE FROM game.live_source_pop_outcome; INSERT INTO game.live_source_pop_outcome (game_id, session_id, round_id, late, reason) VALUES (2306, 2, {round.Id}, false, {reason})");
            await AssertToldAsync(2);
        }

        async Task AssertToldAsync(int times) => Assert.Equal(
            times, (await game.ReconcileAsync()).Violations.Count(violation => violation.Check == ReconciliationCheck.LiveSourcePopCameToSomething && violation.Subject == 2));
    }

    [Fact]
    public async Task What_a_table_showed_is_let_go_after_a_day_but_on_a_round_whose_pop_is_still_to_decide()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await Table.CreateAsync(db, XocDia);
        var alice = await game.PlayerAsync();
        for (var session = 2; session <= 4; session++)
        {
            var round = await game.RoundAsync(session, Request(alice, (1, 1_000)));
            await game.ResultAsync(round);
            await game.SettleAsync(round);
        }

        await game.PopAsync(2, amount: null);
        await AsOwnerAsync(db, "UPDATE game.live_guest_close SET closed_at = closed_at - interval '25 hours' WHERE session_id IN (2, 3)");
        Assert.Equal(1, await game.Store.ForgetOldGuestsAsync(XocDia, Ct));
        Assert.Equal("2,4", await db.ScalarAsync<string>("SELECT string_agg(session_id::text, ',' ORDER BY session_id) FROM game.live_guest_close"));
        await game.PopAsync(2, 5_000_000);
        Assert.Equal(5_000_000, (await game.LateAsync())!.Pop!.Amount);
    }

    /// <summary>Rewrites rows as the database's owner, triggers off.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var command = new NpgsqlCommand($"SET session_replication_role = replica; {sql}; RESET session_replication_role", connection);
        Assert.NotEqual(0, await command.ExecuteNonQueryAsync(Ct));
    }

    private static async Task RefusedAsync(TestDatabase db, string sql, string state)
    {
        await using var command = db.App.CreateCommand(sql);
        Assert.Equal(state, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    /// <summary>A Live table whose source's round 1 ended with a jackpot of <see cref="Shown"/> told, its own rounds from 2 on.</summary>
    private sealed class Table(LiveGenBWorld inner, TestDatabase db, short game)
    {
        public LiveWorld World => inner.World;

        public LiveBetStore Store => inner.Store;

        public LiveLease Lease => inner.Lease;

        public LiveSourceJackpotStore Source { get; } = new(db.App);

        public Shows Shows { get; } = new(game, Guests);

        public static async Task<Table> CreateAsync(TestDatabase db, short game, bool starts = true, long? before = Shown)
        {
            var table = new Table(await LiveGenBWorld.CreateAsync(db, game), db, game);
            if (starts)
            {
                await AsOwnerAsync(db, $"UPDATE game.live_source_pay SET since = now() - interval '1 hour' WHERE game_id = {game}");
            }

            // The source tells a jackpot at the table; its round 1's own is the one a pop of round 2 is of.
            await table.ExecuteAsync($"INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at, jackpot_amount, jackpot_amount_at_result) VALUES ({game}, 1, 2, '{ResultOf(game)}', now(), now(), 899000000, {before?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL"})");
            return table;
        }

        public Task<TestPlayer> PlayerAsync() => World.Players.PlayerAsync(Funds, Ct);

        public Task<long> BalanceAsync(TestPlayer player) => World.BalanceAsync(player.Main, Ct);

        public Task<LiveBetRoundRecord> RoundAsync(long session, params LiveBetRequest[] requests) => RoundAsync(session, Shows, requests);

        /// <summary>Our round on the source's, bet on and closed, what <paramref name="shows"/> showed of its guests kept.</summary>
        public async Task<LiveBetRoundRecord> RoundAsync(long session, Shows shows, params LiveBetRequest[] requests)
        {
            var round = await inner.OpenAsync(session);
            if (requests.Length > 0)
            {
                await inner.BetAsync(round.Id, requests);
            }

            await World.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await Store.CloseDueKeepingTableAsync(Lease, shows, Ct));
            return round;
        }

        /// <summary>The source says its round popped on Chẵn or Tài, the rules' gate 1.</summary>
        public Task<(LiveSourcePop Stands, bool Written)> PopAsync(long session, long? amount) =>
            Source.RecordAsync(new LiveSourcePop(game, session, EidOf(game), 1, amount), Ct);

        /// <summary>The jackpot told with a round's result: what a pop of the round after it is of.</summary>
        public Task JackpotAsync(long session, long amount) =>
            new LiveRoundStore(db.App).RecordJackpotAsync(game, session, new LiveJackpotSighting(AmountAtResult: amount), Ct);

        public async Task ResultAsync(LiveBetRoundRecord round) =>
            Assert.Equal(LiveSettleResult.Settled, (await World.DealerResultAsync(round.SessionId, ResultOf(game), Ct)).Result);

        public Task SettleAsync(LiveBetRoundRecord round) => inner.SettleAsync(round);

        public Task<LiveSourcePopDecision?> LateAsync() => Store.ShareLateSourcePopAsync(Lease, Shows, Ct);

        public Task<long> PayoutsAsync() => db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}");

        public Task<ReconciliationReport> ReconcileAsync() => inner.ReconcileAsync();

        public Task AssertHoldsAsync() => inner.AssertHoldsAsync();

        private static string ResultOf(short game) => game == XocDia ? "2" : "456";

        private async Task ExecuteAsync(string sql)
        {
            await using var command = db.App.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    /// <summary>A host whose table showed <paramref name="shown"/>: null, it cannot say.</summary>
    private sealed class Shows(short game, JackpotClose? shown) : ILivePortalJackpot
    {
        public short GameId => game;

        public bool Runs => true;

        public JackpotClose? AtClose(LiveBetRoundRecord round) => shown;
    }
}
