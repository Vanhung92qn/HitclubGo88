using Games.Plinko;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Plinko;

/// <summary>
/// One spin and one "Thử Vận May" as ONE ledger transaction each, on real PostgreSQL through the RUNTIME role
/// (docs/cong/go88/HOP-DONG-PLINKO.md §7): to the coin on every account; nothing written when refused; one spin however often the
/// order is asked; the meter spent once however often the button is pressed.
/// </summary>
public sealed class PlinkoSpinStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;

    private const long Stake = 100;

    private const int Balls = 10;

    /// <summary>The balls of an ordered pop: every one in the middle bin, which is what fills the Spin Bonus bar (V891).</summary>
    private static readonly int[] AllMiddle = [.. Enumerable.Repeat(Board.Middle, Balls)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Plinko_comes_in_closed_with_its_five_pools_and_their_account_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.game_switch WHERE game_id = 608 AND NOT open"));
        Assert.Equal(5L, await db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_pool WHERE game_id = 608 AND seed = 5000 * stake AND contribution_bp = 100"));
        Assert.Equal("plinko_jackpot", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 80"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 80"));
    }

    [Fact]
    public async Task A_spin_moves_the_coin_on_every_account_and_the_books_stay_level()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        var seed = PlinkoGame.JackpotSeedStakes * Stake;

        // A loss: ten balls in the 0.2× pair, none in the middle, so no lucky wheel and no mini game. The pool is brought to its seed
        // by the house on its very first spin, so what a player is shown is what a pop would pay.
        await world.OrderAsync(player, PlinkoWorld.TenSmall, Ct);
        var lost = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        var contribution = Stake * Balls * PlinkoGame.JackpotContributionBp / PayRates.Scale;
        Assert.Equal(OutcomeSource.Forced, await SourceAsync(db, lost.SpinId));
        Assert.Equal(Balls * Board.Pay(1, Stake), lost.Paid);
        Assert.Equal(Funds - (Stake * Balls) + lost.Paid, await world.MainAsync(player, Ct));
        Assert.Equal(seed + contribution, await world.PoolAsync(Stake, Ct));
        Assert.Equal((Stake * Balls) - contribution - lost.Paid - seed, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());

        // A win: the same spin with one ball in the 150× pair. The pool is at its seed already, so the house tops it up no further.
        var before = await world.MainAsync(player, Ct);
        var house = await world.HouseAsync(Ct);
        await world.OrderAsync(player, PlinkoWorld.TenWithA150, Ct);
        var won = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        Assert.Equal(Board.Pay(6, Stake) + (9 * Board.Pay(1, Stake)), won.Paid);
        Assert.Equal(before - (Stake * Balls) + won.Paid, await world.MainAsync(player, Ct));
        Assert.Equal(seed + (2 * contribution), await world.PoolAsync(Stake, Ct));
        Assert.Equal(house + (Stake * Balls) - contribution - won.Paid, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(2L, await world.SpinCountAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(won.SpinId));
    }

    [Fact]
    public async Task One_order_is_one_spin_however_often_it_is_asked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, PlinkoWorld.TenWithA150, Ct);
        var order = await world.SpinOrderAsync(player, Stake, Balls, Ct);

        var first = (await world.Store.SpinAsync(order, Ct)).Taken!;
        var main = await world.MainAsync(player, Ct);
        var again = (await world.Store.SpinAsync(order, Ct)).Taken!;

        // The second asking is the first spin read back, not a second one: the same balls, the same pay, no money moved.
        Assert.Equal(first.SpinId, again.SpinId);
        Assert.Equal(first.Paid, again.Paid);
        Assert.Equal([.. first.Falls], again.Falls);
        Assert.Equal(main, await world.MainAsync(player, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(first.SpinId));

        // And the order it applied is consumed: the next spin is the board's own.
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.plinko_force WHERE status = 2 AND applied_spin_id = {first.SpinId}"));
    }

    /// <summary>
    /// An operator's ordered pop (V891, docs/cong/go88/HOP-DONG-PLINKO.md §14): every ball in the middle bin, so the Spin Bonus bar
    /// fills; the wheel is then held on BONUS, the mini game it opens pops, and the pool of THAT bet level pays all it holds, this
    /// spin's contribution with it — in the spin's one transaction, with the house bringing the pool back to its seed in the same
    /// breath. The books stay at zero; the player's wallet grows by exactly what the spin paid, less what it bet.
    /// </summary>
    [Fact]
    public async Task An_ordered_pop_pays_the_pool_of_its_bet_level_and_the_house_puts_the_seed_back_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // One spin first, so the pool holds more than its seed and a pop has something of the players' in it.
        await world.OrderAsync(player, PlinkoWorld.TenSmall, Ct);
        await world.SpinAsync(player, Stake, Balls, Ct);
        var pool = await world.PoolAsync(Stake, Ct);
        var other = await world.PoolAsync(500, Ct);
        var seed = await db.ScalarAsync<long>($"SELECT seed FROM game.plinko_pool WHERE game_id = 608 AND stake = {Stake}");
        Assert.True(pool > seed);

        var walletBefore = await world.MainAsync(player, Ct);
        var booksBefore = await world.BooksAsync();

        await world.OrderAsync(player, AllMiddle, Ct, pop: true, stake: Stake);
        var taken = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        // It popped, and it paid the pool as it stood plus this spin's own contribution.
        var contribution = await db.ScalarAsync<long>($"SELECT contribution FROM game.plinko_spin WHERE id = {taken.SpinId}");
        Assert.True(taken.Jackpot);
        Assert.Equal(pool + contribution, taken.JackpotWon);
        Assert.Equal(taken.JackpotWon, await db.ScalarAsync<long>($"SELECT jackpot_won FROM game.plinko_spin WHERE id = {taken.SpinId}"));

        // The wheel was held on BONUS - the one slice that opens the mini game - and the mini game is written with it.
        Assert.Equal(LuckyWheel.BonusBp, await db.ScalarAsync<int>($"SELECT wheel_bp FROM game.plinko_spin WHERE id = {taken.SpinId}"));
        Assert.True(taken.MiniGame!.Jackpot);
        Assert.Equal((short)OutcomeSource.Forced, await db.ScalarAsync<short>($"SELECT outcome_from FROM game.plinko_spin WHERE id = {taken.SpinId}"));

        // The pool is back to its seed, the other level's is untouched, the wallet moved by the spin's net, the books are level.
        Assert.Equal(seed, await world.PoolAsync(Stake, Ct));
        Assert.Equal(other, await world.PoolAsync(500, Ct));
        Assert.Equal(walletBefore + taken.Paid - taken.TotalBet, await world.MainAsync(player, Ct));
        Assert.Equal(booksBefore, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(taken.SpinId));
        Assert.Equal(1L, await world.AppliedOrdersAsync(taken.SpinId));
    }

    /// <summary>An order of a bet level is for that level alone: a spin at another level leaves it waiting and is drawn.</summary>
    [Fact]
    public async Task An_order_of_one_bet_level_is_not_an_order_for_a_spin_of_another()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, AllMiddle, Ct, pop: true, stake: 500);

        var taken = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        Assert.False(taken.Jackpot);
        Assert.Equal(0L, await world.AppliedOrdersAsync(taken.SpinId));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.plinko_force WHERE status = 1"));
    }

    [Theory]
    [InlineData(100, 11)]
    [InlineData(300, 10)]
    public async Task A_bet_the_game_does_not_offer_is_refused_and_writes_nothing(long stake, int balls)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var refused = await world.SpinAsync(player, stake, balls, Ct);

        Assert.Equal(PlinkoRefusal.InvalidBet, refused.Refusal);
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
    }

    [Fact]
    public async Task A_spin_of_a_closed_game_or_beyond_the_wallet_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var poor = await world.Players.PlayerAsync(999, Ct);
        var books = await world.BooksAsync();

        Assert.Equal(PlinkoRefusal.InsufficientFunds, (await world.SpinAsync(poor, Stake, Balls, Ct)).Refusal);

        await world.CloseAsync(Ct);
        var rich = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(PlinkoRefusal.GameClosed, (await world.SpinAsync(rich, Stake, Balls, Ct)).Refusal);

        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(999, await world.MainAsync(poor, Ct));
        Assert.Equal(Funds, await world.MainAsync(rich, Ct));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_won_try_pays_its_mini_game_once_and_wipes_the_meter()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The first roll is 0, which is below any meter: the press wins. Everything after it is the real source.
        var world = await PlinkoWorld.CreateAsync(db, Ct, new ScriptedRandom(0));
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SetMeterAsync(player, Stake, Meter.Total / 2, Ct);
        var books = await world.BooksAsync();
        var order = await world.TryOrderAsync(player, Stake, Ct);

        var won = (await world.Store.TryAsync(order, Ct)).Taken!;

        var opened = won.Opened!;
        Assert.True(won.Won);
        Assert.Equal(Meter.Total / 2, won.SpentPoints);
        Assert.Equal(Meter.Total, won.TotalPoints);
        // A mini game always pays something: one that paid nothing would move no money and so have no transaction to live in.
        Assert.True(opened.MiniWon > 0, $"a mini game paid {opened.MiniWon}");
        Assert.Equal(0, opened.Balls);
        Assert.Equal(0, opened.TotalBet);
        Assert.Equal(Funds + opened.Paid, await world.MainAsync(player, Ct));
        Assert.Equal(0, await world.MeterAsync(player, Stake));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(opened.SpinId));
        Assert.Equal(2, await KindAsync(db, opened.SpinId));

        // The same press asked again pays nothing more and spends no meter: its own row says what it did.
        var main = await world.MainAsync(player, Ct);
        var again = (await world.Store.TryAsync(order, Ct)).Taken!;

        Assert.True(again.Won);
        Assert.Equal(opened.Paid, again.Opened!.Paid);
        Assert.Equal(main, await world.MainAsync(player, Ct));
        Assert.Equal(1L, await world.SpinCountAsync());
        Assert.Equal(1L, await world.TryCountAsync());
    }

    [Fact]
    public async Task A_lost_try_wipes_the_meter_and_moves_no_money_and_a_meter_under_one_per_cent_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // The first roll is the highest there is: the press loses at any meter but a full one.
        var world = await PlinkoWorld.CreateAsync(db, Ct, new ScriptedRandom(Meter.Total - 1));
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SetMeterAsync(player, Stake, Meter.Total - 1_000, Ct);
        var books = await world.BooksAsync();
        var order = await world.TryOrderAsync(player, Stake, Ct);

        var lost = (await world.Store.TryAsync(order, Ct)).Taken!;

        Assert.False(lost.Won);
        Assert.Null(lost.Opened);
        Assert.Equal(Meter.Total - 1_000, lost.SpentPoints);
        Assert.Equal(0, await world.MeterAsync(player, Stake));
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(0L, await world.SpinCountAsync());
        Assert.Equal(1L, await world.TryCountAsync());

        // Asked again: still one press.
        Assert.False((await world.Store.TryAsync(order, Ct)).Taken!.Won);
        Assert.Equal(1L, await world.TryCountAsync());

        // And a meter the client's own button would not let be pressed is refused, with nothing written.
        await world.SetMeterAsync(player, Stake, 100, Ct);
        Assert.Equal(PlinkoRefusal.NotEnoughPoints, (await world.Store.TryAsync(await world.TryOrderAsync(player, Stake, Ct), Ct)).Refusal);
        Assert.Equal(100, await world.MeterAsync(player, Stake));
        Assert.Equal(1L, await world.TryCountAsync());
    }

    [Fact]
    public async Task The_runtime_role_cannot_rewrite_or_delete_a_spin_and_nothing_writes_one_of_a_closed_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var taken = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        foreach (var statement in new[] { $"UPDATE game.plinko_spin SET bins_won = 1 WHERE id = {taken.SpinId}", $"DELETE FROM game.plinko_spin WHERE id = {taken.SpinId}" })
        {
            await using var write = db.App.CreateCommand(statement);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        await world.CloseAsync(Ct);
        await using var insert = db.App.CreateCommand(
            $"""
            INSERT INTO game.plinko_spin (id, request_id, kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet, steps,
                                          wheel_bp, mini, bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won, meter_points, outcome_from)
            SELECT nextval('game.plinko_spin_id_seq'), gen_random_uuid(), kind, game_id, player_id, login_id, pool_id, stake, balls, total_bet, steps,
                   wheel_bp, mini, bins_won, wheel_won, mini_won, contribution, top_up, jackpot_won, meter_points, outcome_from
              FROM game.plinko_spin WHERE id = {taken.SpinId}
            """);
        var closed = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.CheckViolation, closed.SqlState);
        Assert.Equal("plinko_spin_while_open", closed.ConstraintName);
    }

    /// <summary>
    /// Spins drawn by the real board, so wheels and mini games fall where they fall: the books stay level through every one of them, and
    /// the reconciliation — which pays each spin again by the game's rules — finds nothing.
    /// </summary>
    [Fact]
    public async Task Spins_drawn_by_the_board_keep_the_books_level_and_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await PlinkoWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();

        foreach (var balls in PlinkoGame.BallCounts)
        {
            for (var spin = 0; spin < 12; spin++)
            {
                Assert.NotNull((await world.SpinAsync(player, Stake, balls, Ct)).Taken);
                Assert.Equal(books, await world.BooksAsync());
            }
        }

        // A press at a full meter always wins: the mini game of a won try goes through the books too.
        await world.SetMeterAsync(player, Stake, Meter.Total, Ct);
        Assert.True((await world.Store.TryAsync(await world.TryOrderAsync(player, Stake, Ct), Ct)).Taken!.Won);
        Assert.Equal(books, await world.BooksAsync());

        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(violation => $"{violation.Check} {violation.Subject}: {violation.Detail}")));
        Assert.Equal(37L, await world.SpinCountAsync());
    }

    [Fact]
    public async Task A_pop_pays_the_whole_pool_and_the_house_puts_its_seed_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        // A source of nothing but zero: the press wins, and inside the mini game every roll takes the first branch — a second
        // level, a level wheel, the jackpot (JackpotBp 20 of 10,000: 0 is under it) and a second round.
        var world = await PlinkoWorld.CreateAsync(db, Ct, new AlwaysZero());
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.SetMeterAsync(player, Stake, Meter.Total, Ct);
        var books = await world.BooksAsync();
        var seed = PlinkoGame.JackpotSeedStakes * Stake;

        var won = (await world.Store.TryAsync(await world.TryOrderAsync(player, Stake, Ct), Ct)).Taken!;

        var opened = won.Opened!;
        // The pool had never been paid into, so the whole of what it showed is the house's seed, and the house puts it back.
        Assert.True(opened.Jackpot, "the mini game did not pop");
        Assert.Equal(seed, opened.JackpotWon);
        Assert.Equal(seed, await world.PoolAsync(Stake, Ct));
        Assert.Equal(Funds + opened.Paid, await world.MainAsync(player, Ct));
        Assert.Equal(opened.MiniWon + seed, opened.Paid);
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(1L, await world.LedgerTransactionsAsync(opened.SpinId));
        Assert.Equal(seed, await db.ScalarAsync<long>($"SELECT jackpot_won FROM game.plinko_spin WHERE id = {opened.SpinId}"));

        // The spin after the pop finds the pool at its seed again and pays its one per cent into it.
        await world.OrderAsync(player, PlinkoWorld.TenSmall, Ct);
        var after = (await world.SpinAsync(player, Stake, Balls, Ct)).Taken!;

        Assert.Equal(0, after.JackpotWon);
        Assert.Equal(seed + (Stake * Balls * PlinkoGame.JackpotContributionBp / PayRates.Scale), await world.PoolAsync(Stake, Ct));
        Assert.Equal(books, await world.BooksAsync());

        // The checks that read a pool - what it holds against what its spins left it, and its seed - over books that hold one.
        var log = new RecordingLogger<LedgerReconciler>();
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), log);
        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(violation => $"{violation.Check} {violation.Subject}: {violation.Detail}")));
    }

    private static Task<short> KindAsync(TestDatabase db, long spinId) =>
        db.ScalarAsync<short>($"SELECT kind FROM game.plinko_spin WHERE id = {spinId}");

    private static async Task<OutcomeSource> SourceAsync(TestDatabase db, long spinId) =>
        (OutcomeSource)await db.ScalarAsync<short>($"SELECT outcome_from FROM game.plinko_spin WHERE id = {spinId}");
}
