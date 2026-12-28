using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Core.Live;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Persistence;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Slots;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// Sunwin's jackpot shared on our tables (docs/THIET-KE-LIVE.md §5.14, live-core-4; the owner's answers of 2026-11-13). On a real
/// PostgreSQL, as the runtime role: the guests the table showed are kept by the close itself; a pop shares the WHOLE amount the Dealer's round
/// opened with among players and guests on the popped gates, by stake, to the coin; the house pays the players in ONE transfer referenced to
/// the round (34), before the settlement, once whatever is asked again or wherever the connection dies; every brake pays nothing and says why;
/// the reconciliation sees each wrong.
/// </summary>
public sealed class LiveJackpotTests(PostgresFixture fixture)
{
    private const short Game = 327;
    private const short A = 1;
    private const short B = 2;
    private const short Tie = 3;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pop_shares_the_whole_jackpot_among_players_and_guests_by_stake_and_the_house_pays_the_players_in_one_transfer()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var bob = await world.Players.PlayerAsync(1_000_000, Ct);
        var carol = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(41, jackpot: 1_000_001);
        await world.BetAsync(round.Id, (alice, A, 300_000), (bob, B, 100_000), (carol, Tie, 200_000));
        var house = await world.HouseCapitalAsync();

        // The table showed two guests on the popping gates (one in two lines) and one beside them.
        await world.CloseAsync(round.Id, [new(7, "khach7", A, 50_000), new(8, "khach8", B, 30_000), new(8, "khach8", B, 20_000), new(9, "khach9", Tie, 1_000_000)]);
        Assert.Equal("true 3", await db.ScalarAsync<string>($"SELECT g.known::text || ' ' || (SELECT count(*) FROM game.live_guest_stake AS s WHERE s.round_id = g.round_id) FROM game.live_guest_close AS g WHERE g.round_id = {round.Id}"));
        await world.DealerAsync(41, "T", "3,3", 1_000_001);

        var pop = Assert.IsType<LiveJackpotPop>(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        // T pops on A and B: 300 000 + 100 000 of players, 50 000 + 50 000 of guests. 1 000 001 by stake, floored, the one coin left to the
        // largest remainder (alice's .6).
        Assert.Equal((LiveJackpotReason.Shared, 1_000_001L, 500_000L, 800_001L), (pop.Reason, pop.Jackpot!.Value, pop.Staked, pop.Paid));
        Assert.Equal([A, B], pop.Gates);
        Assert.Equal(
            [(true, alice.Id, 300_000L, 600_001L), (true, bob.Id, 100_000L, 200_000L), (false, 7L, 50_000L, 100_000L), (false, 8L, 50_000L, 100_000L)],
            pop.Shares.Select(s => (s.Wallet, s.PersonId, s.Stake, s.Won)).OrderByDescending(s => s.Wallet).ThenBy(s => s.PersonId).ToList());
        Assert.Equal(["khach7", "khach8"], pop.Shares.Where(s => !s.Wallet).Select(s => s.Name).Order());

        // ONE transfer: the house's capital pays exactly the players' shares, referenced to the round, keyed by it; the guests are let go.
        Assert.Equal(house - 800_001, await world.HouseCapitalAsync());
        Assert.Equal(1_000_000 - 300_000 + 600_001, await world.Balance(alice));
        Assert.Equal(1_000_000 - 100_000 + 200_000, await world.Balance(bob));
        Assert.Equal(1_000_000 - 200_000, await world.Balance(carol));
        Assert.Equal(
            $"1 3 {LiveJackpotStore.KeyOf(round.Id)}",
            await db.ScalarAsync<string>($"SELECT count(*) || ' ' || min((SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = t.id)) || ' ' || min(t.idempotency_key) FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.LiveJackpotPop} AND t.reference_id = {round.Id}"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));

        // The jackpot's own ranking: every share of it, the guests' too, most first, equal ones by id.
        var reader = new LiveWinnersReader(db.App);
        var took = await reader.ReadJackpotsAsync(Game, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct);
        Assert.Equal([(alice.Id, 600_001L), (bob.Id, 200_000L), (7L, 100_000L), (8L, 100_000L)], took.Select(w => (w.PlayerId, w.Amount)));
        Assert.Equal(["khach7", "khach8"], took.Skip(2).Select(w => w.DisplayName));

        // Then the round settles as any: T pays Tie 9 to 1 and gives A and B back.
        Assert.True(await world.Store.SettleAsync(world.Lease, round.Id, Ct));
        Assert.Equal(1_000_000 + 600_001, await world.Balance(alice));
        Assert.Equal(1_000_000 - 200_000 + 2_000_000, await world.Balance(carol));
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// The day's top winners of a live game (live-core-6, 1960 "BET" of Tài Xỉu Live): what came back less what was put on it over the rounds
    /// settled in the day, with a pop's wallet shares of those rounds; only those ahead, most first; test accounts left out.
    /// </summary>
    [Fact]
    public async Task The_days_top_winners_count_their_rounds_and_their_jackpot_shares_and_leave_out_losers_test_accounts_and_other_days()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var bob = await world.Players.PlayerAsync(1_000_000, Ct);
        var carol = await world.Players.PlayerAsync(1_000_000, Ct);
        var tester = await world.Players.PlayerAsync(1_000_000, Ct);
        await using (var mark = db.Admin.CreateCommand($"UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id}"))
        {
            Assert.Equal(1, await mark.ExecuteNonQueryAsync(Ct));
        }

        // 51 pops 600 000 on A, shared by stake on A (500 000): alice 120 000, bob 360 000, the tester 120 000; then A pays 1.95.
        var popped = await world.PopAsync(51, (alice, A, 100_000), (bob, A, 300_000), (tester, A, 100_000), (carol, B, 50_000));
        Assert.True(await world.Store.SettleAsync(world.Lease, popped.Id, Ct));
        // 52 pops nothing: B pays 2 — carol +10 000, alice −20 000.
        var plain = await world.OpenAsync(52, jackpot: 600_000);
        await world.BetAsync(plain.Id, (carol, B, 10_000), (alice, A, 20_000));
        await world.CloseAsync(plain.Id, []);
        await world.DealerAsync(52, "B", "1,2", 600_000);
        await world.Jackpot.DecideAsync(world.Lease, plain.Id, Ct);
        Assert.True(await world.Store.SettleAsync(world.Lease, plain.Id, Ct));
        // 53 still in play: what it holds counts for nobody yet.
        var open = await world.OpenAsync(53, jackpot: 600_000);
        await world.BetAsync(open.Id, (carol, B, 900_000));

        var day = await world.Store.ReadTopWinnersAsync(Game, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct);

        // bob: 285 000 + 360 000; alice: 95 000 + 120 000 − 20 000; carol behind (−40 000); the tester ahead but a test account.
        var name = (TestPlayer p) => db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {p.Id}");
        Assert.Equal([(bob.Id, await name(bob), 645_000L), (alice.Id, await name(alice), 195_000L)], day.Select(w => (w.PlayerId, w.DisplayName, w.Amount)));
        Assert.Equal([bob.Id], (await world.Store.ReadTopWinnersAsync(Game, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 1, Ct)).Select(w => w.PlayerId));
        // Another day, another game: nobody.
        Assert.Empty(await world.Store.ReadTopWinnersAsync(Game, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1), 10, Ct));
        Assert.Empty(await world.Store.ReadTopWinnersAsync(324, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => world.Store.ReadTopWinnersAsync(Game, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, LiveBetStore.MostWinners + 1, Ct));

        // The jackpot's own ranking: its shares alone, the test account's left out; another day, another game: nobody.
        var reader = new LiveWinnersReader(db.App);
        var took = await reader.ReadJackpotsAsync(Game, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct);
        Assert.Equal([(bob.Id, 360_000L), (alice.Id, 120_000L)], took.Select(w => (w.PlayerId, w.Amount)));
        Assert.Empty(await reader.ReadJackpotsAsync(Game, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1), 10, Ct));
        Assert.Empty(await reader.ReadJackpotsAsync(324, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct));
    }

    [Fact]
    public async Task A_pop_is_decided_once_asked_again_or_on_another_host_and_a_settled_round_is_never_decided_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(42, jackpot: 500_000);
        await world.BetAsync(round.Id, (alice, A, 100_000));
        await world.CloseAsync(round.Id, []);
        await world.DealerAsync(42, "A", "3,3", 500_000);

        var first = await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct);
        var again = await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct);
        var elsewhere = await new LiveJackpotStore(db.App, db.Ledger, world.Catalog).DecideAsync(world.Lease, round.Id, Ct);

        Assert.Equal(500_000, first!.Paid);
        Assert.Equal(first.Shares, again!.Shares);
        Assert.Equal(first.Shares, elsewhere!.Shares);
        Assert.Equal(1_000_000 - 100_000 + 500_000, await world.Balance(alice));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveJackpotPop}"));

        // A round settled before it was decided (before live-core-4 ran) is not paid late.
        var late = await world.OpenAsync(43, jackpot: 500_000);
        await world.BetAsync(late.Id, (alice, A, 100_000));
        await world.CloseAsync(late.Id, []);
        await world.DealerAsync(43, "A", "3,3", 500_000);
        Assert.True(await world.Store.SettleAsync(world.Lease, late.Id, Ct));
        Assert.Null(await world.Jackpot.DecideAsync(world.Lease, late.Id, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
    }

    [Fact]
    public async Task Two_hosts_deciding_the_same_pops_at_once_pay_each_one_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(10_000_000, Ct);
        var rounds = new List<long>();
        for (var session = 60; session < 68; session++)
        {
            var round = await world.OpenAsync(session, jackpot: 100_000);
            await world.BetAsync(round.Id, (alice, A, 10_000));
            await world.CloseAsync(round.Id, []);
            await world.DealerAsync(session, "A", "3,3", 100_000);
            rounds.Add(round.Id);
        }

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hostA = new LiveJackpotStore(db.App, db.Ledger, world.Catalog);
        var hostB = new LiveJackpotStore(db.App, db.Ledger, world.Catalog);
        var deciding = rounds.SelectMany(id => new[] { hostA, hostB }.Select(async host =>
        {
            await go.Task;
            return await host.DecideAsync(world.Lease, id, Ct);
        })).ToList();
        go.SetResult();
        var pops = await Task.WhenAll(deciding);

        Assert.All(pops, pop => Assert.Equal(100_000, pop!.Paid));
        Assert.Equal(8, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveJackpotPop}"));
        Assert.Equal(10_000_000 - (8 * 10_000) + (8 * 100_000), await world.Balance(alice));
        await AssertCleanAsync(world);
    }

    [Theory]
    [MemberData(nameof(SlotSpinStoreTests.EveryFaultPoint), MemberType = typeof(SlotSpinStoreTests))]
    public async Task Killed_at_any_point_a_pop_is_whole_or_not_at_all_and_deciding_it_again_pays_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(44, jackpot: 777_777);
        await world.BetAsync(round.Id, (alice, B, 100_000));
        await world.CloseAsync(round.Id, [new(5, "khach5", B, 100_000)]);
        await world.DealerAsync(44, "B", "3,3", 777_777);
        var house = await world.HouseCapitalAsync();
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated);
        Assert.True(error is LedgerOutcomeUnknownException or LedgerUnavailableException, $"Not an outcome to decide again: {error}");
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));

        // 777 777 on two equal stakes: one coin left over, the tie going to the player, never to the guest.
        var pop = await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct);
        Assert.Equal((388_889L, 388_888L), (pop!.Paid, pop.Shares.Single(s => !s.Wallet).Won));
        Assert.Equal(house - 388_889, await world.HouseCapitalAsync());
        Assert.Equal(1_000_000 - 100_000 + 388_889, await world.Balance(alice));
        await AssertCleanAsync(world);
    }

    [Theory]
    [InlineData("disagree")]
    [InlineData("no amount")]
    [InlineData("no amount at result")]
    [InlineData("guests unknown")]
    [InlineData("guests never kept")]
    [InlineData("nobody")]
    [InlineData("voided")]
    public async Task A_brake_records_the_pop_and_pays_nothing(string brake)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(45, jackpot: brake == "no amount" ? null : 900_000);
        if (brake != "nobody")
        {
            await world.BetAsync(round.Id, (alice, A, 100_000));
        }

        await world.CloseAsync(round.Id, brake switch { "guests unknown" => null, _ => [] }, keepGuests: brake != "guests never kept");
        await world.DealerAsync(45, "A", "3,3", brake switch { "disagree" => 900_001, "no amount at result" => null, _ => 900_000 });
        if (brake == "voided")
        {
            await Exec(db.Admin, $"UPDATE game.live_bet_round SET status = {(short)LiveBetRoundStatus.Voiding}, void_reason = 1 WHERE id = {round.Id}");
        }

        var house = await world.HouseCapitalAsync();
        var pop = await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct);

        Assert.Equal(
            brake switch
            {
                "disagree" => LiveJackpotReason.AmountsDisagree,
                "no amount" or "no amount at result" => LiveJackpotReason.NoAmount,
                "guests unknown" or "guests never kept" => LiveJackpotReason.GuestsUnknown,
                "nobody" => LiveJackpotReason.Nobody,
                _ => LiveJackpotReason.RoundVoided,
            },
            pop!.Reason);
        Assert.Equal((0L, 0), (pop.Paid, pop.Shares.Count));
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(0, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.LiveJackpotPop}"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        await AssertCleanAsync(world);
    }

    [Theory]
    [InlineData("1,2")]
    [InlineData("x")]
    public async Task A_round_that_did_not_pop_or_cannot_be_read_records_nothing_and_lets_its_guests_go(string jackpotRaw)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(46, jackpot: 900_000);
        await world.BetAsync(round.Id, (alice, A, 100_000));
        await world.CloseAsync(round.Id, [new(7, "khach7", A, 50_000)]);
        await world.DealerAsync(46, "A", jackpotRaw, 900_000);

        Assert.Null(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        await AssertCleanAsync(world);
    }

    /// <summary>
    /// The rules say WHICH gates, Sunwin says WHETHER (live-core-8; prod 13/11, Xóc Đĩa 2586621: four alike faces, Sunwin did not pop): a round
    /// the rules call a pop that Sunwin did not pop decides nothing, pays nothing, records nothing for the history — and the reconciliation is
    /// clean; a pop written on such a round anyway, of our table or for the history, is named.
    /// </summary>
    [Fact]
    public async Task A_round_the_rules_call_a_pop_but_Sunwin_did_not_pop_pays_and_records_nothing_and_a_pop_on_it_is_named()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(57, jackpot: 600_000);
        await world.BetAsync(round.Id, (alice, A, 100_000));
        await world.CloseAsync(round.Id, [new(7, "khach7", A, 50_000)]);
        await world.DealerAsync(57, "A", "3,3", 600_000, sunwinPopped: false);
        var house = await world.HouseCapitalAsync();

        Assert.Null(await world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));
        // The house paid no jackpot (the settlement after pays A's win as any round).
        Assert.Equal(house, await world.HouseCapitalAsync());
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        Assert.Equal(0, await world.RecorderRecordAsync());
        Assert.True(await world.Store.SettleAsync(world.Lease, round.Id, Ct));
        await AssertCleanAsync(world);

        // What the old reading wrote: a pop of our table (paid nothing) and one for the history, on a round Sunwin did not pop.
        await Exec(db.Admin, $"INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason) VALUES (327, 57, {round.Id}, '{{1}}', 'A', '3,3', 600000, 0, 0, 5)");
        await Exec(db.Admin, "INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, result_raw, jackpot_raw, gates) VALUES (327, 57, now(), 'A', '3,3', '{1}')");
        var report = await world.ReconcileAsync();
        Assert.Equal(new long?[] { 57, round.Id }.Order(), Of(report, ReconciliationCheck.LivestreamJackpotOnSunwinsWord));
        Assert.Equal([round.Id], Of(report, ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay));
    }

    /// <summary>
    /// Sunwin's word and the rules apart, either way, are noticed — not violations (live-core-9): Sunwin popped but the rules name no gate, or
    /// its jackpot result was never recorded (the rule narrower than Sunwin's); the rules name gates but Sunwin did not pop (wider). Where they
    /// agree — a pop both say, a round neither does — nothing is said.
    /// </summary>
    [Fact]
    public async Task The_reconciliation_notices_where_sunwin_and_the_rules_part_either_way()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        // 61 Sunwin's pop, no gate by the rules · 62 Sunwin's pop, no jackpot result · 63 the rules' pop, Sunwin's no · 64 both pop · 65 neither.
        await Exec(db.Admin,
            """
            INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at, jackpot_raw, is_jackpot)
            VALUES (327, 61, 2, 'A', now(), now(), '1,2', true),
                   (327, 62, 2, 'A', now(), now(), NULL, true),
                   (327, 63, 2, 'A', now(), now(), '3,3', false),
                   (327, 64, 2, 'A', now(), now(), '3,3', true),
                   (327, 65, 2, 'B', now(), now(), '1,2', false)
            """);

        var report = await world.ReconcileAsync();

        Assert.Empty(report.Violations);
        var apart = report.Notices.Where(n => n.Detail.Contains("Sunwin", StringComparison.Ordinal)).ToList();
        Assert.Equal([61L, 62L, 63L], apart.Select(n => n.Subject));
        Assert.Contains("narrower than Sunwin's", apart[0].Detail, StringComparison.Ordinal);
        Assert.Contains("never recorded", apart[1].Detail, StringComparison.Ordinal);
        Assert.Contains("wider than Sunwin's", apart[2].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// V431 (live-core-8) takes away what the old reading wrote on rounds Sunwin did not pop — a pop of our table that paid nothing with its
    /// shares, a pop recorded for the history — and leaves every pop Sunwin did pop; a pop that PAID on such a round stops it whole.
    /// </summary>
    [Fact]
    public async Task V431_removes_the_pops_on_rounds_Sunwin_did_not_pop_and_stops_on_one_that_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        // 58: the rules' pop, Sunwin's no — the old reading shared it on a guest (paid nothing). 59: a real pop, paid.
        var wrong = await world.OpenAsync(58, jackpot: 600_000);
        await world.CloseAsync(wrong.Id, []);
        await world.DealerAsync(58, "A", "3,3", 600_000, sunwinPopped: false);
        await Exec(db.Admin, $"INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason) VALUES (327, 58, {wrong.Id}, '{{1}}', 'A', '3,3', 600000, 50000, 0, 0)");
        await Exec(db.Admin, "INSERT INTO game.live_jackpot_share (game_id, session_id, wallet, person_id, name, stake, won) VALUES (327, 58, false, 7, 'khach7', 50000, 600000)");
        var real = await world.PopAsync(59, (alice, A, 100_000));
        Assert.Equal(1, await world.RecorderRecordAsync());
        await Exec(db.Admin, "INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, result_raw, jackpot_raw, gates) VALUES (327, 58, now(), 'A', '3,3', '{1}')");

        await Exec(db.Admin, EmbeddedSql.Read("V431_live_jackpot_sunwins_word.sql"));

        Assert.Equal($"{real.Id}", await db.ScalarAsync<string>("SELECT string_agg(round_id::text, ',') FROM game.live_jackpot_pop"));
        Assert.Equal("327:59", await db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || session_id, ',') FROM game.live_sunwin_pop"));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_share WHERE session_id = 58"));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_share WHERE session_id = 59"));

        // A pop that PAID on a round Sunwin did not pop: nothing is removed, it stops.
        var paid = await world.OpenAsync(60, jackpot: 600_000);
        await world.CloseAsync(paid.Id, []);
        await world.DealerAsync(60, "A", "3,3", 600_000, sunwinPopped: false);
        await Exec(db.Admin, $"INSERT INTO game.live_jackpot_pop (game_id, session_id, round_id, gates, result_raw, jackpot_raw, jackpot, staked, paid, reason) VALUES (327, 60, {paid.Id}, '{{1}}', 'A', '3,3', 600000, 100000, 1000, 0)");
        await Exec(db.Admin, "INSERT INTO game.live_sunwin_pop (game_id, session_id, popped_at, result_raw, jackpot_raw, gates) VALUES (327, 60, now(), 'A', '3,3', '{1}')");
        var stopped = await Assert.ThrowsAsync<PostgresException>(() => Exec(db.Admin, EmbeddedSql.Read("V431_live_jackpot_sunwins_word.sql")));
        Assert.Equal("GAM02", stopped.SqlState);
        Assert.Equal(2, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
        Assert.Equal(2, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_sunwin_pop"));
    }

    [Fact]
    public async Task The_guests_are_written_only_by_the_close_and_a_table_that_says_something_unsound_is_not_known()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var round = await world.OpenAsync(47, jackpot: 900_000);

        // Still open, its close not due: nothing of its guests may be written; nor once closed.
        var early = await Assert.ThrowsAsync<PostgresException>(() => Exec(db.App, $"INSERT INTO game.live_guest_close (round_id, game_id, session_id, known) VALUES ({round.Id}, 327, 47, true)"));
        Assert.Equal("GAM02", early.SqlState);
        await world.CloseAsync(round.Id, [new(7, "khach7", A, 0)]);
        Assert.Equal("false", await db.ScalarAsync<string>($"SELECT known::text FROM game.live_guest_close WHERE round_id = {round.Id}"));
        var late = await Assert.ThrowsAsync<PostgresException>(() => Exec(db.App, $"INSERT INTO game.live_guest_stake (round_id, guest_id, name, gate, amount) VALUES ({round.Id}, 9, 'late', 1, 1000)"));
        Assert.Equal("GAM02", late.SqlState);
        var changed = await Assert.ThrowsAsync<PostgresException>(() => Exec(db.App, $"UPDATE game.live_guest_close SET known = true WHERE round_id = {round.Id}"));
        Assert.Equal("42501", changed.SqlState);

        Assert.Null(LiveBetStore.Sound([new(1, "a", A, 1), new(1, "", A, 1)]));
        Assert.Null(LiveBetStore.Sound([new(1, "a", 1000, 1)]));
        Assert.Null(LiveBetStore.Sound([new(1, "a", A, MoneyLimits.MaxAbsoluteAmount), new(2, "b", B, 1)]));
        Assert.Null(LiveBetStore.Sound([new(-1, "a", A, 1)]));
        Assert.Null(LiveBetStore.Sound([new(MoneyLimits.MaxAbsoluteAmount + 1, "a", A, 1)]));
        Assert.Null(LiveBetStore.Sound([new(1, "a\u0000b", A, 1)]));
        var cut = Assert.Single(LiveBetStore.Sound([new(1, new string('a', 99) + "\U0001F600", A, 1)])!);
        Assert.Equal(new string('a', 99), cut.Name);
        Assert.Equal([new LiveShownStake(1, "a", A, 3)], LiveBetStore.Sound([new(1, " a ", A, 1), new(1, "a", A, 2)]));
    }

    [Fact]
    public async Task The_reconciliation_names_a_pop_paid_twice_a_share_off_its_part_a_share_off_its_bets_and_a_pop_the_rules_do_not_give()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var bob = await world.Players.PlayerAsync(1_000_000, Ct);
        var twice = await world.PopAsync(48, (alice, A, 100_000));
        // Shown only, two guests: no transfer, so only the share-out's own check can see it.
        var off = await world.OpenAsync(49, jackpot: 600_000);
        await world.CloseAsync(off.Id, [new(7, "khach7", A, 100_000), new(8, "khach8", A, 100_000)]);
        await world.DealerAsync(49, "A", "3,3", 600_000);
        Assert.Equal(LiveJackpotReason.Shared, (await world.Jackpot.DecideAsync(world.Lease, off.Id, Ct))!.Reason);
        var bets = await world.PopAsync(50, (alice, A, 100_000), (bob, A, 100_000));
        var missed = await world.OpenAsync(51, jackpot: 600_000);
        await world.BetAsync(missed.Id, (alice, A, 100_000));
        await world.CloseAsync(missed.Id, []);
        await world.DealerAsync(51, "A", "3,3", 600_000);
        await AssertCleanAsync(world);

        // The very same transfer again under the round: only "once" can tell it.
        var house = await db.ScalarAsync<long>("SELECT id FROM ledger.account WHERE kind = 31");
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:second-pop"),
                TransactionKind.Transfer,
                [new Posting(new AccountId(house), -600_000), new Posting(alice.Main, 600_000)],
                new LedgerReference(LedgerReferenceKind.LiveJackpotPop, twice.Id)),
            Ct);
        // Two coins moved from one guest's share to the other's, still adding up: both off their part.
        await Exec(db.Admin, "UPDATE game.live_jackpot_share SET won = won + 2 WHERE game_id = 327 AND session_id = 49 AND person_id = 7");
        await Exec(db.Admin, "UPDATE game.live_jackpot_share SET won = won - 2 WHERE game_id = 327 AND session_id = 49 AND person_id = 8");
        // Bob's share taken from the pop, alice given all of it: the sums hold, the bets do not.
        await Exec(db.Admin, "DELETE FROM game.live_jackpot_share WHERE game_id = 327 AND session_id = 50 AND person_id = " + bob.Id.ToString(CultureInfo.InvariantCulture));
        await Exec(db.Admin, "UPDATE game.live_jackpot_share SET stake = 200000, won = 600000 WHERE game_id = 327 AND session_id = 50");
        await Exec(db.Admin, "UPDATE game.live_jackpot_pop SET paid = 600000 WHERE game_id = 327 AND session_id = 50");
        // Settled undecided: its rules say it popped, there is no pop.
        Assert.True(await world.Store.SettleAsync(world.Lease, missed.Id, Ct));

        var report = await world.ReconcileAsync();
        Assert.Equal([(long?)twice.Id, twice.Id, bets.Id], Of(report, ReconciliationCheck.LivestreamJackpotPopPaidItsShares));
        Assert.Equal([(long?)off.Id], Of(report, ReconciliationCheck.LivestreamJackpotSharedAsItsAmountSays));
        // Two wrongs, one line each: bob has no share for his bet, alice a share on a stake she did not bet.
        Assert.Equal([(long?)bets.Id, bets.Id], Of(report, ReconciliationCheck.LivestreamJackpotSharesAreItsRoundsBets));
        Assert.Equal([(long?)missed.Id], Of(report, ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay));
    }

    [Fact]
    public async Task A_round_whose_players_were_paid_a_pop_is_never_voided_and_one_voided_by_hand_is_named()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.PopAsync(52, (alice, A, 100_000));
        Assert.Equal("true", await db.ScalarAsync<string>($"SELECT jackpot_paid::text FROM game.live_bet_round WHERE id = {round.Id}"));

        // The operator's void and the driver's freeze both leave it as it is: it is settled, its pop paid on its stakes.
        Assert.False(await world.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));
        Assert.False(await world.Store.FreezeAsync(world.Lease, round.Id, LiveVoidReason.UnreadableResult, LiveRoundTiming.Default, "A", Ct));
        Assert.Equal("2", await db.ScalarAsync<string>($"SELECT status::text FROM game.live_bet_round WHERE id = {round.Id}"));
        await AssertCleanAsync(world);

        // Voided by hand all the same (as the owner, the triggers off): the reconciliation names it.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var voided = new NpgsqlCommand(
                $"UPDATE game.live_bet_round SET status = {(short)LiveBetRoundStatus.Voided}, void_reason = 4, voided_at = now() WHERE id = {round.Id}",
                connection,
                transaction))
            {
                await voided.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        Assert.Equal([(long?)round.Id], Of(await world.ReconcileAsync(), ReconciliationCheck.LivestreamJackpotSharesAreItsRoundsBets));
    }

    [Fact]
    public async Task A_decision_under_a_lease_no_longer_held_writes_nothing_and_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);
        var round = await world.OpenAsync(53, jackpot: 600_000);
        await world.BetAsync(round.Id, (alice, A, 100_000));
        await world.CloseAsync(round.Id, []);
        await world.DealerAsync(53, "A", "3,3", 600_000);
        await Exec(db.Admin, "UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = 327");

        await Assert.ThrowsAnyAsync<Exception>(() => world.Jackpot.DecideAsync(world.Lease, round.Id, Ct));

        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_jackpot_pop"));
        Assert.Equal(1_000_000 - 100_000, await world.Balance(alice));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
    }

    [Fact]
    public async Task A_close_whose_lease_ran_out_keeps_nothing_and_closes_on_the_next_turn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var round = await world.OpenAsync(54, jackpot: 600_000);
        await world.ShiftAsync(round.Id);

        // The table is asked inside the close; the lease runs out right then (another connection, as a slow turn would see it).
        var expiring = new Expiring(db.Admin);
        Assert.Equal(0, await world.Store.CloseDueAsync(world.Lease, expiring, Ct));
        Assert.True(expiring.Asked);
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_close"));
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT status::text FROM game.live_bet_round WHERE id = {round.Id}"));

        await Exec(db.Admin, "UPDATE game.lease SET expires_at = now() + interval '5 minutes' WHERE game_id = 327");
        Assert.Equal(1, await world.Store.CloseDueAsync(world.Lease, new JackpotWorld.Shown([new(7, "khach7", A, 1_000)]), Ct));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_guest_stake"));
    }

    [Fact]
    public async Task A_close_after_the_jackpot_is_out_keeps_the_guests_not_known_and_an_escrow_short_pays_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await JackpotWorld.CreateAsync(db);
        var alice = await world.Players.PlayerAsync(1_000_000, Ct);

        // 1962 came before our close: what the table shows then is not what it showed before it.
        var late = await world.OpenAsync(55, jackpot: 600_000);
        await world.BetAsync(late.Id, (alice, A, 100_000));
        await world.Mirror.RecordJackpotAsync(Game, 55, new LiveJackpotSighting(Raw: "3,3"), Ct);
        await world.CloseAsync(late.Id, [new(7, "khach7", A, 1_000)]);
        Assert.Equal("false 0", await db.ScalarAsync<string>($"SELECT g.known::text || ' ' || (SELECT count(*) FROM game.live_guest_stake) FROM game.live_guest_close AS g WHERE g.round_id = {late.Id}"));
        var refused = await Assert.ThrowsAsync<PostgresException>(() => Exec(db.App, $"INSERT INTO game.live_guest_stake (round_id, guest_id, name, gate, amount) VALUES ({late.Id}, 9, 'late', 1, 1000)"));
        Assert.Equal("GAM02", refused.SqlState);
        await world.DealerAsync(55, "A", "3,3", 600_000);
        Assert.Equal(LiveJackpotReason.GuestsUnknown, (await world.Jackpot.DecideAsync(world.Lease, late.Id, Ct))!.Reason);

        // An escrow that does not hold the round's stakes: the settlement's brake, and no pop on them.
        var shortRound = await world.OpenAsync(56, jackpot: 600_000);
        await world.BetAsync(shortRound.Id, (alice, A, 100_000));
        await world.CloseAsync(shortRound.Id, []);
        await world.DealerAsync(56, "A", "3,3", 600_000);
        var escrow = await db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = 73 AND owner_id = {shortRound.Id}");
        var house = await world.HouseCapitalAsync();
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("test:escrow-short"),
                TransactionKind.Transfer,
                [new Posting(new AccountId(escrow), -1), new Posting(alice.Main, 1)]),
            Ct);
        var pop = await world.Jackpot.DecideAsync(world.Lease, shortRound.Id, Ct);
        Assert.Equal((LiveJackpotReason.EscrowShort, 0L), (pop!.Reason, pop.Paid));
        Assert.Equal(house, await world.HouseCapitalAsync());
    }

    private static async Task AssertCleanAsync(JackpotWorld world, bool ignoreRules = false)
    {
        var report = await world.ReconcileAsync();
        Assert.Empty(Of(report, ReconciliationCheck.LivestreamJackpotPopPaidItsShares));
        Assert.Empty(Of(report, ReconciliationCheck.LivestreamJackpotSharedAsItsAmountSays));
        if (!ignoreRules)
        {
            Assert.Empty(Of(report, ReconciliationCheck.LivestreamJackpotPoppedAsItsRulesSay));
        }
    }

    private static long?[] Of(ReconciliationReport report, ReconciliationCheck check) =>
        [.. report.Violations.Where(v => v.Check == check).Select(v => v.Subject).Order()];

    private static async Task Exec(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>
    /// Game 327 over a real database as the runtime role: the tests' jackpot rules, its switch open, a lease, the Dealer's rounds written as
    /// the feed writes them (with their jackpot), our rounds opened, bet, closed with what the table showed, as the driver does.
    /// </summary>
    private sealed class JackpotWorld
    {
        private readonly LiveWorld _time;

        private JackpotWorld(TestDatabase db, LiveWorld time, LiveLease lease)
        {
            Db = db;
            _time = time;
            Lease = lease;
        }

        public TestDatabase Db { get; }

        public static JackpotRules Rules { get; } = new();

        public LiveWorld.TestCatalog Catalog { get; } = new(Rules);

        public LiveBetStore Store => new(Db.App, Db.Ledger, Catalog, TimeProvider.System);

        public LiveJackpotStore Jackpot => new(Db.App, Db.Ledger, Catalog);

        public LiveRoundStore Mirror => new(Db.App);

        public TaiXiuWorld Players => _time.Players;

        public LiveLease Lease { get; }

        public static async Task<JackpotWorld> CreateAsync(TestDatabase db)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
            var time = await LiveWorld.CreateAsync(db, Ct);
            var store = new LiveBetStore(db.App, db.Ledger, new LiveWorld.TestCatalog(Rules), TimeProvider.System);
            var lease = await store.TryAcquireLeaseAsync(Game, "host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct)
                ?? throw new InvalidOperationException("The lease is held elsewhere.");
            return new JackpotWorld(db, time, lease);
        }

        /// <summary>The Dealer opens round <paramref name="session"/> with its jackpot (1955), and our round opens on it.</summary>
        public async Task<LiveBetRoundRecord> OpenAsync(long session, long? jackpot)
        {
            await Exec(Db.Admin, string.Create(CultureInfo.InvariantCulture,
                $"INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet) VALUES (327, {session}, 1, clock_timestamp(), clock_timestamp() + interval '1 minute', 60)"));
            if (jackpot is { } amount)
            {
                await Mirror.RecordJackpotAsync(Game, session, new LiveJackpotSighting(Amount: amount), Ct);
            }

            return await Store.OpenNextAsync(Lease, LiveRoundTiming.Default, Ct) ?? throw new InvalidOperationException("The round did not open.");
        }

        public async Task BetAsync(long roundId, params (TestPlayer Player, short Gate, long Amount)[] bets)
        {
            var outcome = await Store.PostBetBatchAsync(
                LiveWorld.Batch(roundId, [.. bets.Select(bet => LiveWorld.Request(bet.Player, (bet.Gate, bet.Amount)))]), Ct);
            Assert.NotNull(outcome);
        }

        /// <summary>A round opened with a jackpot of 600 000, the bets placed, closed with no guest, its Dealer popping "A" on "3,3", decided.</summary>
        public async Task<LiveBetRoundRecord> PopAsync(long session, params (TestPlayer Player, short Gate, long Amount)[] bets)
        {
            var round = await OpenAsync(session, jackpot: 600_000);
            await BetAsync(round.Id, bets);
            await CloseAsync(round.Id, []);
            await DealerAsync(session, "A", "3,3", 600_000);
            Assert.Equal(LiveJackpotReason.Shared, (await Jackpot.DecideAsync(Lease, round.Id, Ct))!.Reason);
            return round;
        }

        public Task ShiftAsync(long roundId) => _time.ShiftAsync(roundId, TimeSpan.FromMinutes(2), Ct);

        /// <summary>Closes the round as the driver does, the table saying <paramref name="guests"/> (null: it cannot say).</summary>
        public async Task CloseAsync(long roundId, IReadOnlyList<LiveShownStake>? guests, bool keepGuests = true)
        {
            await _time.ShiftAsync(roundId, TimeSpan.FromMinutes(2), Ct);
            Assert.Equal(1, await Store.CloseDueAsync(Lease, keepGuests ? new Shown(guests) : null, Ct));
        }

        /// <summary>
        /// The Dealer's result with its jackpot result (1962), its amount at result (1956) and Sunwin's own word on whether it popped
        /// (1956's isJackpot; by default what the tests' rules say, as Sunwin's own does — live-core-8), as the feed writes them.
        /// </summary>
        public async Task DealerAsync(long session, string result, string jackpotRaw, long? amountAtResult, bool? sunwinPopped = null)
        {
            await Mirror.RecordJackpotAsync(Game, session, new LiveJackpotSighting(AmountAtResult: amountAtResult, Raw: jackpotRaw), Ct);
            var popped = sunwinPopped ?? Rules.PoppedGates(result, jackpotRaw) is { Count: > 0 };
            Assert.Equal(LiveSettleResult.Settled, (await Mirror.SettleAsync(Game, session, result, null, null, jackpotRaw, popped, DateTimeOffset.UtcNow, Ct)).Result);
        }

        public Task<long> HouseCapitalAsync() => _time.HouseCapitalAsync();

        /// <summary>One pass of the worker's recorder of Sunwin's pops (live-core-7), over this game's rules.</summary>
        public Task<int> RecorderRecordAsync() =>
            new LiveSunwinPopRecorder(Db.App, Catalog, TimeProvider.System, NullLogger<LiveSunwinPopRecorder>.Instance).RecordAsync(Ct);

        public Task<long> Balance(TestPlayer player) => Db.Ledger.GetBalanceAsync(player.Main, Ct);

        public Task<ReconciliationReport> ReconcileAsync() =>
            new LedgerReconciler(
                Db.App, new OutboxMonitor(Db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                NullLogger<LedgerReconciler>.Instance, null, Catalog).RunAsync(Ct);

        public sealed class Shown(IReadOnlyList<LiveShownStake>? guests) : ILiveShownStakes
        {
            public short GameId => Game;

            public IReadOnlyList<LiveShownStake>? AtClose(long sessionId) => guests;
        }
    }

    /// <summary>A table that, asked at the close, lets the game's lease run out first (on another connection).</summary>
    private sealed class Expiring(NpgsqlDataSource admin) : ILiveShownStakes
    {
        public bool Asked { get; private set; }

        public short GameId => Game;

        public IReadOnlyList<LiveShownStake>? AtClose(long sessionId)
        {
            Asked = true;
            using var command = admin.CreateCommand("UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = 327");
            command.ExecuteNonQuery();
            return [new(7, "khach7", A, 1_000)];
        }
    }

    /// <summary>
    /// The tests' rules of 327: gates A, B and Tie as LiveWorld's ("A" pays A at 1.95, "B" pays B at 2, "T" pays Tie at 9 and gives A and B
    /// back), none exclusive; the jackpot pops on "3,3" — on the winning gate, on A and B for "T" — and on no other pair; anything else is
    /// unreadable.
    /// </summary>
    internal sealed class JackpotRules : ILiveRules, ILiveJackpotRules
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

        public string GateWords(short gate) => gate.ToString(CultureInfo.InvariantCulture);

        public string ResultWords(string resultRaw) => resultRaw;
    }
}
