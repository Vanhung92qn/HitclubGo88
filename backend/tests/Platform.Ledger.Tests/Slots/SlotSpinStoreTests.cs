using System.Diagnostics;
using Games.Slots.DragonBall;
using Games.Slots.KimCuong.Classic;
using Games.Slots.MiniPoker;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// One spin as one ledger transaction, on real PostgreSQL through the RUNTIME role (docs/THIET-KE-MINI-SLOT.md §5): to the
/// coin on every account; nothing written when refused; one spin however often it is asked; killed at its COMMIT and asked
/// again with the same order; many at once on one jackpot, pops included.
/// </summary>
public sealed class SlotSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_games_come_in_closed_with_their_nine_pools_and_their_account_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch WHERE game_id IN (199, 202, 219) AND NOT open"));
        Assert.Equal(9L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_pool WHERE game_id IN (199, 202, 219) AND seed = 5000 * stake AND contribution_bp = 100"));
        Assert.Equal("slot_jackpot", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 28"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 28"));
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_or_delete_a_spin_and_nothing_writes_one_of_a_closed_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;

        foreach (var statement in new[] { $"UPDATE game.slot_spin SET won = 1 WHERE id = {taken.SpinId}", $"DELETE FROM game.slot_spin WHERE id = {taken.SpinId}" })
        {
            await using var write = db.App.CreateCommand(statement);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        await new GameSwitchStore(db.App).SetAsync(MiniPokerMachine.Gid, open: false, "the tests", null, Ct);
        await using var insert = db.App.CreateCommand(
            $"""
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines, contribution, top_up, won, jackpot_won, outcome_from)
            SELECT nextval('game.slot_spin_id_seq'), gen_random_uuid(), game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines, contribution, top_up, won, jackpot_won, outcome_from
              FROM game.slot_spin WHERE id = {taken.SpinId}
            """);
        var closed = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, closed.SqlState);
        Assert.Equal("slot_spin_while_open", closed.ConstraintName);
    }

    [Fact]
    public async Task A_request_is_one_spin_whoever_writes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;
        await using var insert = db.App.CreateCommand(
            $"""
            INSERT INTO game.slot_spin (id, request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines, contribution, top_up, won, jackpot_won, outcome_from)
            SELECT nextval('game.slot_spin_id_seq'), request_id, game_id, player_id, login_id, pool_id, stake, lines, total_bet, symbols, paid_lines, contribution, top_up, won, jackpot_won, outcome_from
              FROM game.slot_spin WHERE id = {taken.SpinId}
            """);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, refused.SqlState);
    }

    [Fact]
    public async Task A_spin_that_pays_nothing_takes_the_stake_and_seeds_the_pool_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);

        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 1_000, SlotWorld.OneLine, Ct)).Taken!;

        Assert.Equal(0, taken.Paid);
        Assert.Equal(SlotWorld.NothingHand, taken.Symbols);
        Assert.Equal(Funds - 1_000, await world.Players.BalanceAsync(player.Main, Ct));

        // 1% of 1,000 goes in; the house brings the empty pool to its seed of 5,000 stakes, and keeps the rest of the stake.
        Assert.Equal(5_000_000 + 10, await world.PoolAsync(MiniPokerMachine.Gid, 1_000, Ct));
        Assert.Equal(house + 990 - 5_000_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
        Assert.Equal(5_000_000L, await db.ScalarAsync<long>($"SELECT top_up FROM game.slot_spin WHERE id = {taken.SpinId}"));
        Assert.Equal(10L, await db.ScalarAsync<long>($"SELECT contribution FROM game.slot_spin WHERE id = {taken.SpinId}"));
        Assert.Equal((short)2, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task A_second_spin_tops_nothing_up_and_a_win_pays_on_top_of_the_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var pool = await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct);
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.QueensHand, Ct);

        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;

        Assert.Equal(250, taken.Paid);
        Assert.Equal(balance - 100 + 250, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(pool + 1, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));
        Assert.Equal(house + 99 - 250, await world.HouseAsync(Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT top_up FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Kim_cuong_costs_a_stake_a_line_and_pays_the_sample_of_its_popup()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, KimCuongClassicMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);

        var taken = (await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct)).Taken!;

        Assert.Equal(2_000, taken.TotalBet);
        Assert.Equal(80, taken.Paid);
        Assert.Equal([2, 14], taken.Lines.Select(line => line.Line));
        Assert.Equal(Funds - 2_000 + 80, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(new short[] { 2, 14 }, await db.ScalarAsync<short[]>($"SELECT paid_lines FROM game.slot_spin WHERE id = {taken.SpinId}"));
    }

    [Fact]
    public async Task Dragon_ball_costs_the_stake_whatever_its_27_lines()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var taken = (await world.SpinAsync(player, DragonBallMachine.Gid, 100, SlotWorld.TwentySevenLines, Ct)).Taken!;

        Assert.Equal(100, taken.TotalBet);
        Assert.Equal(15, taken.Symbols.Count);
        Assert.Equal(Funds - 100 + taken.Paid, await world.Players.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_pop_on_a_first_spin_pays_the_seed_and_the_contribution_and_leaves_the_seed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.PopHand, Ct);

        var taken = (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;

        Assert.True(taken.Jackpot);
        Assert.Equal(500_000 + 1, taken.JackpotWon);
        Assert.Equal(Funds - 100 + 500_001, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000, await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct));

        // The house's part: the stake less its 1%, less the seed twice (the one shown, the one it leaves).
        Assert.Equal(house + 99 - 1_000_000, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_pop_pays_all_the_pool_has_grown_to()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        for (var i = 0; i < 5; i++)
        {
            await world.OrderAsync(player, KimCuongClassicMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);
            await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);
        }

        var grown = await world.PoolAsync(KimCuongClassicMachine.Gid, 100, Ct);
        Assert.Equal(500_000 + (5 * 20), grown);

        // A forced pop lands on a line played, wherever it may be.
        await world.OrderAsync(player, KimCuongClassicMachine.Gid, null, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var taken = (await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct)).Taken!;

        Assert.True(taken.Jackpot);
        Assert.Single(taken.Lines, line => line.Jackpot);
        Assert.Equal(grown + 20, taken.JackpotWon);
        Assert.Equal(balance - 2_000 + taken.Paid, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(500_000, await world.PoolAsync(KimCuongClassicMachine.Gid, 100, Ct));
    }

    [Theory]
    [InlineData(150L, new[] { 0 })]
    [InlineData(100L, new[] { 1 })]
    [InlineData(100L, new int[0])]
    public async Task A_stake_or_a_line_the_version_does_not_take_writes_nothing(long stake, int[] lines)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var result = await world.SpinAsync(player, MiniPokerMachine.Gid, stake, lines, Ct);

        Assert.Equal(SlotSpinRefusal.InvalidBet, result.Refusal);
        await AssertNothingAsync(world, player);
    }

    [Fact]
    public async Task A_player_who_cannot_cover_the_whole_bet_is_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);

        // The first line alone costs what it has; twenty do not.
        var player = await world.Players.PlayerAsync(1_999, Ct);

        var result = await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);

        Assert.Equal(SlotSpinRefusal.InsufficientFunds, result.Refusal);
        Assert.Equal(1_999, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.SpinCountAsync());
    }

    [Fact]
    public async Task A_closed_game_and_an_ended_login_are_refused_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await new GameSwitchStore(db.App).SetAsync(MiniPokerMachine.Gid, open: false, "the tests", null, Ct);
        Assert.Equal(SlotSpinRefusal.GameClosed, (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Refusal);
        await AssertNothingAsync(world, player);

        await new GameSwitchStore(db.App).SetAsync(MiniPokerMachine.Gid, open: true, "the tests", null, Ct);
        await world.Players.RevokeAsync(player.LoginId, Ct);
        Assert.Equal(SlotSpinRefusal.SessionEnded, (await world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct)).Refusal);
        await AssertNothingAsync(world, player);
    }

    [Fact]
    public async Task Asked_again_with_the_same_order_a_spin_is_read_back_and_never_taken_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, KimCuongClassicMachine.Gid, SlotWorld.TwoPurpleGrid, Ct);
        var order = await world.SpinOrderAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct);

        var first = (await world.Store.SpinAsync(order, Ct)).Taken!;
        var balance = await world.Players.BalanceAsync(player.Main, Ct);
        var second = (await world.Store.SpinAsync(order, Ct)).Taken!;

        Assert.Equal(first.SpinId, second.SpinId);
        Assert.Equal(first.Symbols, second.Symbols);
        Assert.Equal(first.Lines, second.Lines);
        Assert.Equal(first.Paid, second.Paid);
        Assert.Equal(balance, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(order.SpinId));
    }

    [Fact]
    public async Task The_same_request_for_another_bet_is_a_conflict_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var order = await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        await world.Store.SpinAsync(order, Ct);
        var balance = await world.Players.BalanceAsync(player.Main, Ct);

        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.SpinAsync(order with { Stake = 1_000 }, Ct));

        Assert.Equal(balance, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task Killed_at_any_point_a_spin_is_whole_or_not_at_all_and_the_same_order_settles_it(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.PopHand, Ct);
        var order = await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => world.Store.SpinAsync(order, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated);
        Assert.True(error is LedgerOutcomeUnknownException or LedgerUnavailableException, $"Not an outcome to ask again about: {error}");
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(Funds, await world.Players.BalanceAsync(player.Main, Ct));

        // The order was rolled back with the spin: the same order finds it waiting, and pops.
        var taken = (await world.Store.SpinAsync(order, Ct)).Taken!;
        Assert.True(taken.Jackpot);
        Assert.Equal(Funds - 100 + taken.JackpotWon, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(1L, await world.LedgerTransactionsAsync(order.SpinId));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(2, await db.ScalarAsync<short>("SELECT status FROM game.slot_force"));
    }

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint()
    {
        var points = new TheoryData<LedgerFaultPoint>();
        foreach (var point in new[] { LedgerFaultPoint.AfterKeyClaimed, LedgerFaultPoint.AfterPostingsResolved, LedgerFaultPoint.AfterEntriesInserted, LedgerFaultPoint.BeforeCommit })
        {
            points.Add(point);
        }

        return points;
    }

    [Fact]
    public async Task Many_spins_at_once_on_one_pool_lose_no_coin_pops_included()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 6; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds, Ct));
        }

        var books = await world.BooksAsync();
        foreach (var popper in players.Take(3))
        {
            await world.OrderAsync(popper, MiniPokerMachine.Gid, SlotWorld.PopHand, Ct);
        }

        var clock = Stopwatch.StartNew();
        var results = await Task.WhenAll(players.SelectMany(player => Enumerable.Range(0, 20).Select(_ => Task.Run(() => world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), Ct))));
        clock.Stop();
        var measured = $"{results.Length} spins on one pool, 6 players at once: {results.Length / clock.Elapsed.TotalSeconds:N0} a second";
        TestContext.Current.SendDiagnosticMessage(measured);
        if (Environment.GetEnvironmentVariable("SLOTS_RTP_REPORT") is { Length: > 0 } file)
        {
            await File.AppendAllTextAsync(file, measured + Environment.NewLine, Ct);
        }

        Assert.All(results, result => Assert.NotNull(result.Taken));
        var pops = results.Count(result => result.Taken!.Jackpot);
        Assert.InRange(pops, 3, results.Length);
        Assert.Equal(books, await world.BooksAsync());

        // The pool holds its seed at the least, and what every spin left in it.
        var row = await db.ScalarAsync<long>("SELECT coalesce(sum(contribution + top_up - jackpot_won), 0)::bigint FROM game.slot_spin");
        var pool = await world.PoolAsync(MiniPokerMachine.Gid, 100, Ct);
        Assert.Equal(row, pool);
        Assert.True(pool >= 500_000, $"The pool came down to {pool}.");

        // Read under the lock, so one spin at a time sees the pool as the last one left it: the house seeds it once for the
        // first spin and once for each pop, and every pop leaves it at exactly its seed. A balance read outside the lock
        // keeps the books balanced and pays a winner less than the pool holds; only this tells them apart.
        Assert.Equal(500_000 * (1L + pops), await db.ScalarAsync<long>("SELECT sum(top_up)::bigint FROM game.slot_spin"));
        // A pop straight after a pop nets the pool to nothing and leaves it no entry; any pop that left one left the seed.
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"""
            SELECT count(*)
              FROM game.slot_spin AS s
              JOIN ledger.transaction AS t ON t.reference_kind = {LedgerReferenceKind.SlotSpin} AND t.reference_id = s.id
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = {(short)AccountKind.SlotJackpot}
             WHERE s.jackpot_won > 0 AND e.balance_after <> 500000
            """));
        foreach (var player in players)
        {
            var paid = await db.ScalarAsync<long>($"SELECT coalesce(sum(won + jackpot_won - total_bet), 0)::bigint FROM game.slot_spin WHERE player_id = {player.Id}");
            Assert.Equal(Funds + paid, await world.Players.BalanceAsync(player.Main, Ct));
        }
    }

    [Fact]
    public async Task An_order_is_one_spin_s_and_only_its_own_player_s_and_its_own_game_s()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.PopHand, Ct);

        // Another player's spin and this player's other game leave it waiting.
        await world.SpinAsync(other, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct);
        var inKim = (await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.OneLine, Ct)).Taken!;
        Assert.Equal((short)1, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {inKim.SpinId}"));
        Assert.Equal((short)1, await db.ScalarAsync<short>("SELECT status FROM game.slot_force"));

        // Many spins at once: exactly one applies it.
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => world.SpinAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), Ct)));
        Assert.All(results, result => Assert.NotNull(result.Taken));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE outcome_from = 2"));
        Assert.Equal((short)2, await db.ScalarAsync<short>("SELECT status FROM game.slot_force"));
    }

    [Fact]
    public async Task The_auto_lose_pays_nothing_and_says_where_the_result_came_from()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SetAutoLoseAsync(KimCuongClassicMachine.Gid, 10_000, Ct);

        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(0, (await world.SpinAsync(player, KimCuongClassicMachine.Gid, 100, SlotWorld.TwentyLines, Ct)).Taken!.Paid);
        }

        Assert.Equal(25L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin WHERE outcome_from = 3"));
    }

    [Fact]
    public async Task With_public_sign_up_open_no_lever_applies_and_an_order_keeps_waiting()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SlotWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.PopHand, Ct);
        await world.SetAutoLoseAsync(MiniPokerMachine.Gid, 10_000, Ct);
        var open = new SlotSpinStore(
            db.App,
            db.Ledger,
            TimeProvider.System,
            new Games.Slots.CryptoRandomSource(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build());

        var taken = (await open.SpinAsync(await world.SpinOrderAsync(player, MiniPokerMachine.Gid, 100, SlotWorld.OneLine, Ct), Ct)).Taken!;

        Assert.Equal((short)1, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.slot_spin WHERE id = {taken.SpinId}"));
        Assert.Equal((short)1, await db.ScalarAsync<short>("SELECT status FROM game.slot_force"));
    }

    private static async Task AssertNothingAsync(SlotWorld world, TestPlayer player)
    {
        Assert.Equal(Funds, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(0L, await world.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotSpin}"));
    }
}
