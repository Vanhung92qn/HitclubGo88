using Games.TrenDuoi;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TrenDuoi;

/// <summary>
/// A session's money and its row, on real PostgreSQL through the runtime role, with every way it can go wrong that
/// docs/THIET-KE-TREN-DUOI.md §7 lists. After every test the ledger's own invariants hold.
/// </summary>
public sealed class TrenDuoiSessionStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 1_000;

    // Codes (MauBinh_CardLib.ts:49-52): value 9 of spades is 32, the rules image's card; 14 is an ace.
    private const int NineOfSpades = 32;
    private const int NineOfHearts = 35;
    private const int TenOfSpades = 36;
    private const int EightOfSpades = 28;
    private const int KingOfSpades = 48;
    private const int AceOfSpades = 0;
    private const int AceOfHearts = 3;
    private const int AceOfClubs = 1;
    private const int TwoOfSpades = 4;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertLedgerHoldsAsync(TestDatabase db)
    {
        var report = await LedgerInvariants.CheckAsync(db, Ct);
        Assert.True(report.Accounts > 0);
        Assert.Empty(report.Violations);
    }

    [Fact]
    public async Task The_game_comes_in_closed_and_a_closed_game_opens_no_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.False(await db.ScalarAsync<bool>("SELECT open FROM game.game_switch WHERE game_id = 206"));
        Assert.Equal("tren_duoi_session_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 29"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 29"));
        Assert.Equal(5L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_jackpot"));

        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(TrenDuoiOptions.GameId, open: false, "the tests", "closed", Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var open = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Guid.NewGuid(), Ct);

        Assert.Equal(TrenDuoiOpenRefusal.Closed, open.Refusal);
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
    }

    [Fact]
    public async Task Opening_takes_the_stake_into_the_escrow_and_adds_to_the_jackpot()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);

        var (player, _, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        Assert.Equal(NineOfSpades, session.Card);
        Assert.Equal(2_350, session.Up);
        Assert.Equal(1_679, session.Down);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(Stake, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(20_000 + 10, await world.PoolAsync(Stake, Ct));
        Assert.Equal(Stake, await world.RowAsync<long>(session.SessionId, "credit"));
        await AssertLedgerHoldsAsync(db);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(2_000)]
    public async Task Only_a_chip_opens_a_session(long stake)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(TrenDuoiOpenRefusal.NotAStake, (await world.Store.OpenAsync(player.Id, player.LoginId, stake, Guid.NewGuid(), Ct)).Refusal);
        Assert.Equal(Funds, await world.MainAsync(player, Ct));
    }

    [Fact]
    public async Task A_stake_the_player_cannot_cover_opens_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(999, Ct);

        Assert.Equal(TrenDuoiOpenRefusal.InsufficientFunds, (await world.Store.OpenAsync(player.Id, player.LoginId, Stake, Guid.NewGuid(), Ct)).Refusal);

        Assert.Equal(999, await world.MainAsync(player, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.TrenDuoiSessionEscrow}"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Double_start_opens_one_session()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            Task.Run(() => world.Store.OpenAsync(player.Id, player.LoginId, Stake, Guid.NewGuid(), Ct), Ct)));

        Assert.Single(answers, answer => answer.Session is not null);
        Assert.All(answers.Where(answer => answer.Session is null), answer => Assert.Equal(TrenDuoiOpenRefusal.AlreadyOpen, answer.Refusal));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_same_start_frame_twice_is_told_it_repeats()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct, new TrenDuoiOptions { Quiet = TimeSpan.FromMinutes(1) });
        var (player, watch, _) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        var again = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, watch, Ct);

        Assert.Equal(TrenDuoiOpenRefusal.Repeated, again.Refusal);
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
    }

    [Fact]
    public async Task A_right_guess_moves_the_difference_into_the_escrow_and_the_stored_card_shows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var house = await world.HouseAsync(Ct);

        var guess = await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);

        var step = Assert.IsType<TrenDuoiStep>(guess.Step);
        Assert.Equal(TenOfSpades, step.Card);
        Assert.Equal(2_350, step.Credit);
        Assert.False(step.Lost);
        Assert.Equal(1, step.Number);
        Assert.Equal(2_350, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house - 1_350, await world.HouseAsync(Ct));
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        Assert.Equal(TenOfSpades, await world.RowAsync<short>(session.SessionId, "current_card"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Escrow_holds_the_credit_after_every_step_and_the_stop_pays_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        world.Cards.Next(KingOfSpades, TenOfSpades, TwoOfSpades);
        long credit = Stake;
        foreach (var direction in new[] { Direction.Up, Direction.Up, Direction.Down })
        {
            var step = (await world.GuessAsync(session.SessionId, player.Id, watch, direction, Ct)).Step!;
            credit = step.Credit;
            Assert.Equal(credit, await world.EscrowAsync(session.SessionId, Ct));
            Assert.Equal(credit, await world.RowAsync<long>(session.SessionId, "credit"));
        }

        var stop = await world.StopAsync(session.SessionId, player.Id, watch, Ct);

        Assert.Equal(credit, stop.Paid);
        Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(Funds - Stake + credit, await world.MainAsync(player, Ct));
        Assert.Equal((short)TrenDuoiStatus.Stopped, await world.RowAsync<short>(session.SessionId, "status"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_wrong_guess_gives_the_escrow_to_the_house()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, EightOfSpades, Ct);
        var house = await world.HouseAsync(Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;

        Assert.True(step.Lost);
        Assert.Equal(0, step.Credit);
        Assert.Equal(0, step.Up);
        Assert.Equal(EightOfSpades, step.Card);
        Assert.Equal(0, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house + Stake, await world.HouseAsync(Ct));
        Assert.Equal((short)TrenDuoiStatus.Lost, await world.RowAsync<short>(session.SessionId, "status"));

        var open = await world.Store.OpenAsync(player.Id, player.LoginId, Stake, watch, Ct);
        Assert.NotNull(open.Session);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_tie_holds_the_credit_and_moves_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, NineOfHearts, Ct);
        var before = await world.TransactionsAsync(session.SessionId);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;

        Assert.False(step.Lost);
        Assert.Equal(Stake, step.Credit);
        Assert.Equal(NineOfHearts, step.Card);
        Assert.Equal(before, await world.TransactionsAsync(session.SessionId));
        Assert.Equal(Stake, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(1, await world.RowAsync<int>(session.SessionId, "step"));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_guess_that_cannot_lose_pays_less_and_gives_the_difference_to_the_house()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, AceOfSpades, KingOfSpades, Ct);
        var house = await world.HouseAsync(Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;

        Assert.Equal(979, step.Credit);
        Assert.Equal(979, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(house + 21, await world.HouseAsync(Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Guesses_the_card_does_not_allow_move_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, AceOfSpades, KingOfSpades, Ct);

        Assert.Equal(TrenDuoiUnserved.NotAllowed, (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Unserved);
        Assert.Equal(TrenDuoiUnserved.NotAllowed, (await world.StopAsync(session.SessionId, player.Id, watch, Ct)).Unserved);

        Assert.Equal(0, await world.RowAsync<int>(session.SessionId, "step"));
    }

    [Fact]
    public async Task The_third_ace_pays_the_jackpot_and_seeds_it_again_in_the_same_step_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, AceOfSpades, AceOfHearts, Ct);
        world.Cards.Next(AceOfClubs, KingOfSpades);
        var pool = await world.PoolAsync(Stake, Ct);
        Assert.Equal(20_010, pool);

        var second = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;
        Assert.Null(second.Jackpot);
        Assert.Equal(Stake, second.Credit);

        var third = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;

        Assert.Equal(pool, third.Jackpot);
        Assert.Equal(Funds - Stake + pool, await world.MainAsync(player, Ct));
        Assert.Equal(20_000, await world.PoolAsync(Stake, Ct));
        Assert.Equal(Stake, await world.EscrowAsync(session.SessionId, Ct));
        Assert.Equal(pool, await world.RowAsync<long>(session.SessionId, "jackpot_won"));

        // The fourth ace of the session pays nothing more.
        world.Cards.Next(AceOfSpades);
        var kingStep = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, Ct)).Step!;
        Assert.Null(kingStep.Jackpot);
        var fourth = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;
        Assert.Null(fourth.Jackpot);
        Assert.Equal(AceOfSpades, fourth.Card);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_same_guess_frame_twice_moves_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct, new TrenDuoiOptions { Quiet = TimeSpan.FromSeconds(30) });
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await using (var settle = db.Admin.CreateCommand("SELECT 1"))
        {
            await settle.ExecuteScalarAsync(Ct);
        }

        // The session opened just now: the first guess is itself within the quiet time.
        Assert.Equal(TrenDuoiUnserved.Repeated, (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Unserved);
        Assert.Equal(0, await world.RowAsync<int>(session.SessionId, "step"));
    }

    [Fact]
    public async Task A_second_guess_right_after_a_step_does_not_guess_on_the_card_unseen()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var quiet = TimeSpan.FromSeconds(3);
        var world = await TrenDuoiWorld.CreateAsync(db, Ct, new TrenDuoiOptions { Quiet = quiet });
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await Task.Delay(quiet + TimeSpan.FromMilliseconds(100), Ct);

        var first = await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);
        var second = await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);

        Assert.NotNull(first.Step);
        Assert.Equal(TrenDuoiUnserved.Repeated, second.Unserved);
        Assert.Equal(1, await world.RowAsync<int>(session.SessionId, "step"));
        Assert.Equal(2_350, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task The_same_stop_twice_pays_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);

        var first = await world.StopAsync(session.SessionId, player.Id, watch, Ct);
        var second = await world.StopAsync(session.SessionId, player.Id, watch, Ct);

        Assert.Equal(2_350, first.Paid);
        Assert.Null(second.Paid);
        Assert.Equal(TrenDuoiUnserved.Repeated, second.Unserved);
        Assert.Equal(Funds - Stake + 2_350, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_socket_that_does_not_hold_the_session_moves_nothing_until_it_is_shown_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        world.Cards.Next(KingOfSpades);
        var other = Guid.NewGuid();

        Assert.Equal(TrenDuoiUnserved.Stale, (await world.GuessAsync(session.SessionId, player.Id, other, Direction.Up, Ct)).Unserved);
        Assert.Equal(0, await world.RowAsync<int>(session.SessionId, "step"));

        // The other tab asks for the game: it holds the session from now on, and the first tab no longer does.
        var shown = await world.Store.ClaimAsync(player.Id, other, Ct);
        Assert.Equal(session.SessionId, shown!.SessionId);

        Assert.Equal(TrenDuoiUnserved.Stale, (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Unserved);
        Assert.Equal(TrenDuoiUnserved.Stale, (await world.StopAsync(session.SessionId, player.Id, watch, Ct)).Unserved);
        Assert.NotNull((await world.GuessAsync(session.SessionId, player.Id, other, Direction.Up, Ct)).Step);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Another_players_session_is_no_ones_to_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (_, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var stranger = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(TrenDuoiUnserved.Stale, (await world.GuessAsync(session.SessionId, stranger.Id, watch, Direction.Up, Ct)).Unserved);
        Assert.Equal(TrenDuoiUnserved.Stale, (await world.StopAsync(session.SessionId, stranger.Id, watch, Ct)).Unserved);
    }

    [Fact]
    public async Task Resuming_shows_every_card_the_time_left_and_never_the_next_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        world.Cards.Next(KingOfSpades);
        await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);

        var view = await world.Store.ClaimAsync(player.Id, Guid.NewGuid(), Ct);

        Assert.Equal([NineOfSpades, TenOfSpades], view!.Cards);
        Assert.Equal(2_350, view.Credit);
        Assert.Equal(Stake, view.Stake);
        Assert.Equal(Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Up), view.Up);
        Assert.Equal(Paytable.Paid(2_350, new Card(TenOfSpades), Direction.Down), view.Down);
        Assert.InRange(view.RemainingMilliseconds, 100_000, 120_000);
        Assert.DoesNotContain(view.Cards, card => card == KingOfSpades);

        Assert.Null(await world.Store.ClaimAsync((await world.Players.PlayerAsync(Funds, Ct)).Id, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task When_the_time_runs_out_the_game_makes_the_stored_guess_on_the_stored_card()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, _, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        Assert.Empty(await world.Store.ReadDueAsync(10, Ct));
        Assert.False(await world.Store.TimeOutAsync(session.SessionId, Ct));

        await world.MakeDueAsync(session.SessionId, Ct);
        Assert.Equal([session.SessionId], await world.Store.ReadDueAsync(10, Ct));

        Assert.True(await world.Store.TimeOutAsync(session.SessionId, Ct));

        // ScriptedCards: the game's guess is up when it has the choice.
        Assert.Equal(TenOfSpades, await world.RowAsync<short>(session.SessionId, "current_card"));
        Assert.Equal(2_350, await world.EscrowAsync(session.SessionId, Ct));
        Assert.True(await db.ScalarAsync<bool>($"SELECT auto FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT deadline_at > now() FROM game.trenduoi_session WHERE id = {session.SessionId}"));
        Assert.Equal(Funds - Stake, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Theory]
    [InlineData(AceOfSpades, -1)]
    [InlineData(TwoOfSpades, 1)]
    public async Task On_an_ace_or_a_two_the_game_makes_the_only_guess_there_is(int card, short direction)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (_, _, session) = await world.OpenAsync(Funds, Stake, card, KingOfSpades, Ct);

        Assert.Equal(direction, await world.RowAsync<short>(session.SessionId, "auto_dir"));
    }

    [Fact]
    public async Task At_the_ceiling_a_guess_is_refused_and_the_time_running_out_pays_the_credit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct, new TrenDuoiOptions { Quiet = TimeSpan.Zero, MaxCredit = 5_000 });
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;

        // 2,350 on a ten pays 6,905 up: over the ceiling.
        Assert.True(step.AtCeiling);
        Assert.Equal(TrenDuoiUnserved.AtCeiling, (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Unserved);

        await world.MakeDueAsync(session.SessionId, Ct);
        Assert.True(await world.Store.TimeOutAsync(session.SessionId, Ct));

        Assert.Equal((short)TrenDuoiStatus.Stopped, await world.RowAsync<short>(session.SessionId, "status"));
        Assert.Equal(Funds - Stake + 2_350, await world.MainAsync(player, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_stop_racing_the_game_has_one_ending_and_the_money_is_right()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var stopsWon = 0;
        var gameWon = 0;
        for (var i = 0; i < 25; i++)
        {
            // A next card that loses the guess: whoever is first decides the player's money.
            var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
            await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct);
            world.Cards.Next(EightOfSpades);
            await world.MakeDueAsync(session.SessionId, Ct);

            var stop = Task.Run(() => world.Store.StopAsync(session.SessionId, player.Id, watch, 1, Ct), Ct);
            var game = Task.Run(() => world.Store.TimeOutAsync(session.SessionId, Ct), Ct);
            var stopped = await stop;
            var moved = await game;

            var main = await world.MainAsync(player, Ct);
            var status = (TrenDuoiStatus)await world.RowAsync<short>(session.SessionId, "status");
            Assert.Equal(0, status == TrenDuoiStatus.Open ? await world.EscrowAsync(session.SessionId, Ct) - await world.RowAsync<long>(session.SessionId, "credit") : await world.EscrowAsync(session.SessionId, Ct));
            if (stopped.Paid is { } paid)
            {
                stopsWon++;
                Assert.Equal(2_350, paid);
                Assert.Equal(TrenDuoiStatus.Stopped, status);
                Assert.Equal(Funds - Stake + paid, main);
            }
            else
            {
                gameWon++;
                Assert.True(moved);
                Assert.Equal(TrenDuoiUnserved.Stale, stopped.Unserved);
                Assert.Equal(Funds - Stake, main);
                Assert.Equal(2, await world.RowAsync<int>(session.SessionId, "step"));
            }
        }

        Assert.Equal(25, stopsWon + gameWon);
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_guess_racing_the_game_takes_one_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        for (var i = 0; i < 25; i++)
        {
            var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
            await world.MakeDueAsync(session.SessionId, Ct);

            // The player guesses down, the game up: the card, ten, loses the one and wins the other.
            var guess = Task.Run(() => world.Store.GuessAsync(session.SessionId, player.Id, watch, Direction.Down, 0, Ct), Ct);
            var game = Task.Run(() => world.Store.TimeOutAsync(session.SessionId, Ct), Ct);
            var guessed = await guess;
            var moved = await game;

            Assert.Equal(1, await world.RowAsync<int>(session.SessionId, "step"));
            Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.trenduoi_step WHERE session_id = {session.SessionId} AND step = 1"));
            Assert.NotEqual(guessed.Step is not null, moved);
            var lost = guessed.Step is not null;
            Assert.Equal(lost ? 0 : 2_350, await world.EscrowAsync(session.SessionId, Ct));
            if (!lost)
            {
                await world.StopAsync(session.SessionId, player.Id, watch, Ct);
            }
        }

        await AssertLedgerHoldsAsync(db);
    }

    [Theory]
    [InlineData(LedgerFaultPoint.AfterKeyClaimed)]
    [InlineData(LedgerFaultPoint.AfterEntriesInserted)]
    public async Task A_session_killed_inside_a_step_keeps_its_next_card(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        // Whatever the attempt said, the row decides: it never reached COMMIT.
        var stopped = await Record.ExceptionAsync(() => world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct));
        Assert.True(fault.Fired);
        Assert.True(terminated);
        _ = stopped;
        db.Ledger.FaultInjector = null;

        // The store's retry under the same key may have taken the step. Only if it did not does the player guess again, on the same card.
        if (await world.RowAsync<int>(session.SessionId, "step") == 0)
        {
            var step = (await world.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, Ct)).Step!;
            Assert.Equal(TenOfSpades, step.Card);
        }

        Assert.Equal(1, await world.RowAsync<int>(session.SessionId, "step"));
        Assert.Equal(TenOfSpades, await world.RowAsync<short>(session.SessionId, "current_card"));
        Assert.Equal(2_350, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task Neither_host_nor_bug_can_change_the_next_card_without_a_step()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var id = session.SessionId;

        foreach (var write in new[]
        {
            $"UPDATE game.trenduoi_session SET next_card = 0 WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET auto_dir = -auto_dir WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET credit = credit + 1 WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET current_card = 0 WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET aces = 3 WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET deadline_at = now() + interval '1 hour' WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET step = step + 2 WHERE id = {id}",
            $"UPDATE game.trenduoi_session SET status = 3, credit = 0, ended_at = now() WHERE id = {id}",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(write));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        Assert.Equal(TenOfSpades, await world.RowAsync<short>(id, "next_card"));

        await world.GuessAsync(id, player.Id, watch, Direction.Up, Ct);
        await world.StopAsync(id, player.Id, watch, Ct);
        var ended = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync($"UPDATE game.trenduoi_session SET watch_token = gen_random_uuid() WHERE id = {id}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ended.SqlState);
    }

    [Fact]
    public async Task A_click_sent_as_the_game_guessed_lands_on_no_card_the_player_has_not_seen()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await world.MakeDueAsync(session.SessionId, Ct);
        Assert.True(await world.Store.TimeOutAsync(session.SessionId, Ct));

        // The socket still shows the nine: step 0.
        Assert.Equal(TrenDuoiUnserved.Stale, (await world.Store.GuessAsync(session.SessionId, player.Id, watch, Direction.Up, 0, Ct)).Unserved);
        Assert.Equal(TrenDuoiUnserved.Stale, (await world.Store.StopAsync(session.SessionId, player.Id, watch, 0, Ct)).Unserved);

        Assert.Equal(1, await world.RowAsync<int>(session.SessionId, "step"));
        Assert.Equal(2_350, await world.EscrowAsync(session.SessionId, Ct));
        await AssertLedgerHoldsAsync(db);
    }

    [Fact]
    public async Task A_step_shows_the_card_stored_for_it_unless_it_says_it_was_steered()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (_, _, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        var id = session.SessionId;

        var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(
            $"INSERT INTO game.trenduoi_step (session_id, step, direction, drawn_card, card, credit_before, credit_after) VALUES ({id}, 1, 1, 36, 40, 1000, 2350)"));

        Assert.Equal("ck_trenduoi_step_card_is_the_stored_one", refused.ConstraintName);
    }

    [Fact]
    public async Task The_runtime_role_rewrites_and_deletes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (_, _, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        foreach (var write in new[]
        {
            $"DELETE FROM game.trenduoi_session WHERE id = {session.SessionId}",
            $"DELETE FROM game.trenduoi_step WHERE session_id = {session.SessionId}",
            $"UPDATE game.trenduoi_step SET card = 1 WHERE session_id = {session.SessionId}",
            "UPDATE game.trenduoi_jackpot SET seed = 1",
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => world.ExecuteAsAppAsync(write));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }
    }

    [Fact]
    public async Task The_pools_read_all_five_in_order_seeded_or_not()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);

        var pools = await world.Store.ReadPoolsAsync(Ct);

        Assert.Equal(
            [
                new TrenDuoiPool(1_000, 20_010),
                new TrenDuoiPool(10_000, 200_000),
                new TrenDuoiPool(50_000, 1_000_000),
                new TrenDuoiPool(100_000, 2_000_000),
                new TrenDuoiPool(500_000, 10_000_000),
            ],
            pools);
    }

    [Fact]
    public async Task A_host_reads_where_the_sessions_of_its_sockets_stand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);
        var (player, watch, session) = await world.OpenAsync(Funds, Stake, NineOfSpades, EightOfSpades, Ct);
        await world.MakeDueAsync(session.SessionId, Ct);
        await world.Store.TimeOutAsync(session.SessionId, Ct);

        var position = Assert.Single(await world.Store.ReadPositionsAsync([watch], TimeSpan.FromMinutes(1), Ct));

        Assert.Equal(player.Id, position.PlayerId);
        Assert.Equal(TrenDuoiStatus.Lost, position.Status);
        Assert.Equal(1, position.Step);
        Assert.True(position.LastStep!.Lost);
        Assert.Equal(EightOfSpades, position.LastStep.Card);
        Assert.Empty(await world.Store.ReadPositionsAsync([Guid.NewGuid()], TimeSpan.FromMinutes(1), Ct));
    }
}
