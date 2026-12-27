using System.Text.Json.Nodes;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Reconciliation;
using static Platform.Ledger.Tests.Live.Money.LiveWorld;

namespace Platform.Ledger.Tests.Live.Money;

/// <summary>
/// The portal's own jackpots of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (V811, <see cref="LiveBetStore.DecidePortalJackpotAsync"/>,
/// docs/THIET-KE-HU.md §13.10) on real PostgreSQL: a round adds to the pool once; an admin's ask pops it just before the settlement, each
/// player's share paid from the house's capital once, however often the step runs, wherever it died, and with the jackpot switched off since;
/// a round that will be refunded pops nothing; a round whose players were paid a pop is never refunded; the reconciliation holds all of it.
/// </summary>
public sealed class LiveGenBJackpotMoneyTests(PostgresFixture fixture)
{
    private const short TaiXiu = LiveJackpotAdmin.TaiXiuGameId;
    private const short XocDia = LiveJackpotAdmin.XocDiaGameId;
    private const long Funds = 100_000;
    private const long Seed = 50_000_000;

    /// <summary>Two names of the virtual table on gate 1, one on gate 2: 200,000 in all.</summary>
    private static readonly JackpotClose Guests = new(
        200_000,
        new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [1] = [new JackpotStake(7_000_000_001, "Thu Trang", 30_000), new JackpotStake(7_000_000_002, "Hoang Nam", 10_000)],
            [2] = [new JackpotStake(7_000_000_003, "Kim Ngan", 160_000)],
        });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_asked_pop_pays_the_players_on_its_gate_from_the_house_once_before_the_round_settles()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var (alice, bob) = (await game.World.Players.PlayerAsync(Funds, Ct), await game.World.Players.PlayerAsync(Funds, Ct));
        var round = await game.OpenAsync(1);
        Assert.Equal(1L, (long)(await AskAsync(db, TaiXiu, 1))["gn"]!);
        await game.BetAsync(round.Id, Request(alice, (1, 4_000)), Request(alice, (1, 6_000)), Request(bob, (2, 5_000)));
        await game.CloseOnAsync(round, "456");

        var pop = await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct);

        // 1 % of 15,000 of the players' and 200,000 of the guests'; alice's 10,000 of the gate's 50,000 is a fifth of it.
        const long amount = Seed + 2_150;
        const long won = amount / 5;
        Assert.Equal((JackpotPopStatus.Popped, 1, (long?)amount), (pop!.Status, pop.Gate, pop.Amount));
        Assert.Equal([4, 5, 6], pop.Results!);
        Assert.Equal("t", await db.ScalarAsync<string>($"SELECT left(jackpot_paid::text, 1) FROM game.live_bet_round WHERE id = {round.Id}"));
        Assert.Equal((Funds - 10_000 + won, Funds - 5_000), (await game.World.BalanceAsync(alice.Main, Ct), await game.World.BalanceAsync(bob.Main, Ct)));
        Assert.Equal(-won, await game.World.HouseCapitalAsync());
        Assert.Equal($"{Seed} {round.Id}", await PoolAsync(db, TaiXiu));

        // Run again before the settlement, as after a step whose outcome was not known, twice at once: decided already, paid already.
        Assert.All(
            await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct))),
            Assert.Null);
        // An operator's void comes too late: the stakes were paid a pop.
        Assert.False(await game.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));

        await game.SettleAsync(round);
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct));

        Assert.Equal(Funds - 10_000 + won + 19_700, await game.World.BalanceAsync(alice.Main, Ct));
        Assert.Equal(15_000 - 19_700 - won, await game.World.HouseCapitalAsync());
        Assert.Equal($"{Seed} {round.Id}", await PoolAsync(db, TaiXiu));
        Assert.Equal(1L, await PayoutsAsync(db));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task Every_round_adds_once_and_an_ask_nobody_stands_on_is_cancelled_with_the_pool_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, XocDia);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);

        // No ask: 0.5 % of 3,000 and 200,000, once however often the step runs.
        var first = await game.OpenAsync(1);
        await game.BetAsync(first.Id, Request(alice, (1, 1_000), (7, 2_000)));
        await game.CloseOnAsync(first, "2");
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, first.Id, new Shows(XocDia, Guests), Ct));
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, first.Id, new Shows(XocDia, Guests), Ct));
        Assert.Equal($"{Seed + 1_015} {first.Id}", await PoolAsync(db, XocDia));
        await game.SettleAsync(first);

        // An ask on 4 Trắng, which nobody holds: cancelled, the pool grown by the round's own, the round not marked.
        var second = await game.OpenAsync(2);
        await AskAsync(db, XocDia, 4);
        await game.BetAsync(second.Id, Request(alice, (3, 4_000)));
        await game.CloseOnAsync(second, "0");
        var ask = await game.Store.DecidePortalJackpotAsync(game.Lease, second.Id, new Shows(XocDia, JackpotClose.Nothing), Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, JackpotStore.Reasons.NobodyOnTheGate(2)), (ask!.Status, ask.Reason));
        Assert.Equal($"{Seed + 1_015 + 20} {second.Id}", await PoolAsync(db, XocDia));
        await game.SettleAsync(second);

        // The virtual table alone on the gate: popped, shown, nothing paid, the round not marked.
        var third = await game.OpenAsync(3);
        await AskAsync(db, XocDia, 2);
        await game.CloseOnAsync(third, "4");
        Assert.Equal(JackpotPopStatus.Popped, (await game.Store.DecidePortalJackpotAsync(game.Lease, third.Id, new Shows(XocDia, Guests), Ct))!.Status);
        await game.SettleAsync(third);
        Assert.Equal("f f f", await db.ScalarAsync<string>("SELECT string_agg(left(jackpot_paid::text, 1), ' ' ORDER BY id) FROM game.live_bet_round"));
        Assert.Equal(0L, await PayoutsAsync(db));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_pop_decided_but_not_paid_is_paid_by_the_next_turn_even_with_the_jackpot_off_and_the_round_never_voided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var round = await game.OpenAsync(1);
        await AskAsync(db, TaiXiu, 2);
        await game.BetAsync(round.Id, Request(alice, (2, 40_000)));
        await game.CloseOnAsync(round, "456");

        // The step dies between its two halves: the pop is written, the ledger out of reach.
        var broken = NpgsqlDataSource.Create(db.AppConnectionString);
        await broken.DisposeAsync();
        var dying = new LiveBetStore(db.App, TestDatabase.LedgerOver(broken), new LiveRulesCatalog(), TimeProvider.System);
        await Assert.ThrowsAnyAsync<ObjectDisposedException>(() => dying.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct));
        Assert.Equal(Funds - 40_000, await game.World.BalanceAsync(alice.Main, Ct));
        Assert.Equal("2 true", $"{await game.World.RoundAsync(round.Id, "status")} {await game.World.RoundAsync(round.Id, "jackpot_paid")}");
        Assert.False(await game.Store.VoidByOperatorAsync(round.Id, "the tests", Ct));

        // The host starts again with the jackpot switched off: nothing new is decided, and what was decided is paid.
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests) { Runs = false }, Ct));

        // 40,000 of the gate's 200,000.
        const long won = (Seed + 2_400) / 5;
        Assert.Equal(Funds - 40_000 + won, await game.World.BalanceAsync(alice.Main, Ct));
        await game.SettleAsync(round);
        Assert.Equal(Funds - 40_000 + won, await game.World.BalanceAsync(alice.Main, Ct));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_round_not_due_to_settle_decides_nothing_and_a_refunded_rounds_ask_is_cancelled_by_the_next()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var shows = new Shows(TaiXiu, Guests);

        // Open, then closed with no result yet, then with a result its rules cannot read: refunded in the end, so never popped.
        var refunded = await game.OpenAsync(1);
        await AskAsync(db, TaiXiu, 1);
        await game.BetAsync(refunded.Id, Request(alice, (1, 10_000)));
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, refunded.Id, shows, Ct));
        await game.CloseAsync(refunded);
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, refunded.Id, shows, Ct));
        await game.World.DealerResultAsync(1, "789", Ct);
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, refunded.Id, shows, Ct));
        Assert.Equal($"{Seed} 0", await PoolAsync(db, TaiXiu));
        Assert.True(await game.Store.FreezeAsync(game.Lease, refunded.Id, LiveVoidReason.UnreadableResult, Timing, "789", Ct));
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, refunded.Id, shows, Ct));
        Assert.True(await game.Store.RefundAsync(game.Lease, refunded.Id, Ct));
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, refunded.Id, shows, Ct));
        Assert.Equal(Funds, await game.World.BalanceAsync(alice.Main, Ct));

        // The next round: only the lease's holder decides it; the refunded round's ask goes, its own pool added.
        var next = await game.OpenAsync(2);
        await game.BetAsync(next.Id, Request(alice, (1, 10_000)));
        await game.CloseOnAsync(next, "456");
        var lost = game.Lease with { Epoch = game.Lease.Epoch + 1 };
        Assert.Null(await game.Store.DecidePortalJackpotAsync(lost, next.Id, shows, Ct));
        Assert.Equal($"{Seed} 0", await PoolAsync(db, TaiXiu));
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, next.Id, shows, Ct));
        Assert.Equal($"{Seed + 2_100} {next.Id}", await PoolAsync(db, TaiXiu));
        Assert.Equal("1 3", await db.ScalarAsync<string>("SELECT string_agg(gn || ' ' || status, ',') FROM game.jackpot_pop"));
        await game.SettleAsync(next);
        Assert.Equal(0L, await PayoutsAsync(db));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_result_that_comes_once_the_round_is_frozen_or_voided_pops_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var shows = new Shows(TaiXiu, Guests);
        foreach (var (session, voids) in new (int, Func<LiveBetRoundRecord, Task<bool>>)[]
                 {
                     (1, async round =>
                     {
                         // No result ten minutes after the close: frozen, its refund still to come.
                         await game.World.ShiftAsync(round.Id, TimeSpan.FromMinutes(11), Ct);
                         return await game.Store.FreezeAsync(game.Lease, round.Id, LiveVoidReason.NoResultInTime, Timing, null, Ct);
                     }),
                     (2, round => game.Store.VoidByOperatorAsync(round.Id, "the tests", Ct)),
                 })
        {
            var round = await game.OpenAsync(session);
            await AskAsync(db, TaiXiu, 1);
            await game.BetAsync(round.Id, Request(alice, (1, 10_000)));
            await game.CloseAsync(round);
            Assert.True(await voids(round));

            // The Dealer's result, one the rules read, too late for the round: its stakes are the players' again, never paid a pop.
            Assert.Equal(LiveSettleResult.Settled, (await game.World.DealerResultAsync(session, "456", Ct)).Result);
            Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, shows, Ct));
            await game.Store.RefundAsync(game.Lease, round.Id, Ct);
            Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, shows, Ct));
        }

        Assert.Equal(Funds, await game.World.BalanceAsync(alice.Main, Ct));
        Assert.Equal($"{Seed} 0", await PoolAsync(db, TaiXiu));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 1"));
        await game.AssertHoldsAsync();
    }

    [Fact]
    public async Task A_jackpot_off_or_a_table_the_host_cannot_tell_holds_no_round_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var session = 0;
        foreach (var jackpot in new[]
                 {
                     new Shows(TaiXiu, Guests) { Runs = false },
                     new Shows(TaiXiu, null),
                     new Shows(TaiXiu, null) { Throws = true },
                 })
        {
            var round = await game.OpenAsync(++session);
            await AskAsync(db, TaiXiu, 1);
            await game.BetAsync(round.Id, Request(alice, (1, 1_000)));
            await game.CloseOnAsync(round, "111");
            Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, jackpot, Ct));
            await game.SettleAsync(round);
        }

        Assert.Equal($"{Seed} 0", await PoolAsync(db, TaiXiu));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE status = 1"));
        await Assert.ThrowsAsync<ArgumentException>(() => game.Store.DecidePortalJackpotAsync(game.Lease, 1, new Shows(XocDia, Guests), Ct));
        await game.AssertHoldsAsync();
    }

    /// <summary>
    /// The table shows its source's jackpot (V812): the portal's own rests — nothing added, an ask from before cancelled, a new one refused —,
    /// the board tells the source's; and it goes on where it stood once the source has told none for its 200 rounds.
    /// </summary>
    [Fact]
    public async Task While_the_source_tells_its_jackpot_the_portals_own_rests_and_no_ask_pops_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, XocDia);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new LiveJackpotAdmin(backoffice);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var shows = new Shows(XocDia, Guests);
        Assert.Null(JsonNode.Parse(await admin.TableAsync(XocDia, Ct))!["source"]);

        var round = await game.OpenAsync(1);
        await AskAsync(db, XocDia, 1);
        await game.BetAsync(round.Id, Request(alice, (1, 10_000)));
        await new LiveRoundStore(db.App).RecordJackpotAsync(XocDia, 1, new LiveJackpotSighting(Amount: 900_000_000), Ct);
        await new LiveSourceJackpotStore(db.App).RecordAsync(new LiveSourcePop(XocDia, 1, 5, LiveSourceGates.GateOf(XocDia, 5), 880_000_000), Ct);
        Assert.Equal("source", (string)(await AskAsync(db, XocDia, 1))["refused"]!);
        await game.CloseOnAsync(round, "2");
        var ask = await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, shows, Ct);
        Assert.Equal((JackpotPopStatus.Cancelled, 1L), (ask!.Status, ask.Gn));
        await game.SettleAsync(round);
        Assert.Equal($"{Seed} 0", await PoolAsync(db, XocDia));
        Assert.Equal(0L, await PayoutsAsync(db));

        var source = JsonNode.Parse(await admin.TableAsync(XocDia, Ct))!["source"]!;
        Assert.Equal((900_000_000L, 1L, 1, 880_000_000L), ((long)source["amount"]!, (long)source["pops"]![0]!["gn"]!, (int)source["pops"]![0]!["gate"]!, (long)source["pops"]![0]!["amount"]!));

        // 199 rounds later it is still the source's; one more, and the portal's own is back.
        await RoundsAsync(2, 200);
        Assert.Equal(900_000_000, await new LiveSourceJackpotStore(db.App).ReadPoolAsync(XocDia, Ct));
        await RoundsAsync(201, 201);
        Assert.Null(await new LiveSourceJackpotStore(db.App).ReadPoolAsync(XocDia, Ct));
        var next = await game.OpenAsync(202);
        await game.BetAsync(next.Id, Request(alice, (1, 10_000)));
        await game.CloseOnAsync(next, "2");
        Assert.Null(await game.Store.DecidePortalJackpotAsync(game.Lease, next.Id, shows, Ct));
        Assert.Equal($"{Seed + 1_050} {next.Id}", await PoolAsync(db, XocDia));
        await game.SettleAsync(next);
        await game.AssertHoldsAsync();

        async Task RoundsAsync(int from, int to)
        {
            await using var command = db.App.CreateCommand(
                "INSERT INTO game.live_round (game_id, session_id, phase, result_raw, result_at, result_recorded_at) SELECT 2306, n, 2, '2', now(), now() FROM generate_series($1, $2) AS n");
            command.Parameters.AddWithValue(from);
            command.Parameters.AddWithValue(to);
            await command.ExecuteNonQueryAsync(Ct);
        }
    }

    /// <summary>What only an owner's hand could write: a share of another stake, a round's mark taken away or put on without a pop.</summary>
    [Fact]
    public async Task The_reconciliation_reports_a_pop_that_does_not_stand_on_its_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        var round = await game.OpenAsync(1);
        await AskAsync(db, TaiXiu, 1);
        await game.BetAsync(round.Id, Request(alice, (1, 10_000)));
        await game.CloseOnAsync(round, "456");
        var pop = await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct);
        await game.SettleAsync(round);
        Assert.Empty((await game.ReconcileAsync()).Violations);

        await AssertBrokenAsync($"UPDATE game.live_bet_round SET jackpot_paid = false WHERE id = {round.Id}", $"UPDATE game.live_bet_round SET jackpot_paid = true WHERE id = {round.Id}");
        await AssertBrokenAsync($"UPDATE game.live_bet SET gate = 2 WHERE round_id = {round.Id}", $"UPDATE game.live_bet SET gate = 1 WHERE round_id = {round.Id}");

        async Task AssertBrokenAsync(string breaks, string mends)
        {
            await AsOwnerAsync(db, breaks);
            var told = (await game.ReconcileAsync()).Violations;
            Assert.Contains(told, violation => violation.Check == ReconciliationCheck.LivePortalPopSharedEveryWalletOnItsGate && violation.Subject == pop!.Id);
            await AsOwnerAsync(db, mends);
            Assert.Empty((await game.ReconcileAsync()).Violations);
        }
    }

    [Fact]
    public async Task The_ask_takes_the_two_games_gates_a_round_taking_bets_and_one_ask_a_round_and_the_board_tells_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var game = await LiveGenBWorld.CreateAsync(db, TaiXiu);
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var admin = new LiveJackpotAdmin(backoffice);
        var alice = await game.World.Players.PlayerAsync(Funds, Ct);
        foreach (var (gid, gate, refused) in new[] { (TaiXiu, 1, "closed"), (TaiXiu, 0, "gate"), (TaiXiu, 3, "gate"), (XocDia, 8, "gate"), (XocDia, 7, "closed"), ((short)321, 1, "no_pool"), ((short)100, 1, "no_pool") })
        {
            Assert.Equal((gid, gate, refused), (gid, gate, (string)(await AskAsync(db, gid, gate))["refused"]!));
        }

        Assert.Null(JsonNode.Parse(await admin.TableAsync(TaiXiu, Ct))!["round"]);
        var round = await game.OpenAsync(7);
        await game.BetAsync(round.Id, Request(alice, (1, 10_000)));
        Assert.Equal(7L, (long)(await AskAsync(db, TaiXiu, 1))["gn"]!);
        Assert.Equal("standing", (string)(await AskAsync(db, TaiXiu, 2))["refused"]!);

        // The Dealer's result is in, ours not settled: the board does not tell it yet.
        await game.CloseOnAsync(round, "456");
        Assert.Equal("closed", (string)(await AskAsync(db, TaiXiu, 2))["refused"]!);
        var closed = JsonNode.Parse(await admin.TableAsync(TaiXiu, Ct))!;
        Assert.Equal((7L, 2), ((long)closed["round"]!["gn"]!, (int)closed["round"]!["status"]!));
        Assert.Null(closed["round"]!["result"]);
        Assert.Equal((1, 10_000L, 1L), ((int)closed["gates"]![0]!["gate"]!, (long)closed["gates"]![0]!["stake"]!, (long)closed["gates"]![0]!["players"]!));
        Assert.Equal((alice.Id, 10_000L), ((long)closed["bettors"]![0]!["id"]!, (long)closed["bettors"]![0]!["gates"]![0]!["stake"]!));
        Assert.Equal(1, (int)closed["jackpot"]!["asks"]![0]!["status"]!);

        await game.Store.DecidePortalJackpotAsync(game.Lease, round.Id, new Shows(TaiXiu, Guests), Ct);
        await game.SettleAsync(round);
        var settled = JsonNode.Parse(await admin.TableAsync(TaiXiu, Ct))!;
        Assert.Equal("456", (string)settled["round"]!["result"]!);
        var asked = settled["jackpot"]!["asks"]![0]!;
        Assert.Equal((2, 1L, (Seed + 2_100) / 5), ((int)asked["status"]!, (long)asked["realShares"]!, (long)asked["realPaid"]!));
        Assert.Equal((Seed, 100), ((long)settled["jackpot"]!["amount"]!, (int)settled["jackpot"]!["contributionBps"]!));
        Assert.Equal((Seed, 50), await db.ScalarAsync<string>($"SELECT amount || ' ' || contribution_bps FROM game.jackpot_pool WHERE game_id = {XocDia}") is { } words
            ? (long.Parse(words.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(words.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture))
            : default);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.TableAsync(321, Ct));
    }

    /// <summary>The admin's ask, as the admin host makes it: backoffice_app through the game's narrow function.</summary>
    private static async Task<JsonNode> AskAsync(TestDatabase db, short game, int gate)
    {
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var ask = backoffice.CreateCommand("SELECT game.admin_ask_live_jackpot($1, $2, 'admin:tests', NULL)::text");
        ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = game });
        ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
        return JsonNode.Parse((string)(await ask.ExecuteScalarAsync(Ct))!)!;
    }

    private static Task<string> PoolAsync(TestDatabase db, short game) =>
        db.ScalarAsync<string>($"SELECT amount || ' ' || last_round_id FROM game.jackpot_pool WHERE game_id = {game}");

    private static Task<long> PayoutsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}");

    /// <summary>Rewrites one row as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var command = new NpgsqlCommand($"SET session_replication_role = replica; {sql}; RESET session_replication_role", connection);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>A host whose table showed <paramref name="shown"/>: null, it cannot say.</summary>
    private sealed class Shows(short game, JackpotClose? shown) : ILivePortalJackpot
    {
        public short GameId => game;

        public bool Runs { get; init; } = true;

        public bool Throws { get; init; }

        public JackpotClose? AtClose(LiveBetRoundRecord round) => Throws ? throw new InvalidOperationException("The host's table failed.") : shown;
    }
}
