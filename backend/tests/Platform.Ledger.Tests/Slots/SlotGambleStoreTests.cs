using Games.Slots;
using Games.Slots.MiniPoker;
using Games.Slots.ThanTai.Classic;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Slots;

/// <summary>
/// X2 on real PostgreSQL through the RUNTIME role (docs/THIET-KE-SLOT-LON.md §5.2, §7): the escrow holds exactly the credit after
/// every pick; a loss hands it to the house, a stop or the ceiling pays it into the wallet, once; a click twice is one pick;
/// nothing to gamble without a fresh win; killed at any point and asked again; a pick racing a stop ends one way only.
/// </summary>
public sealed class SlotGambleStoreTests(PostgresFixture fixture)
{
    private const long Funds = 10_000_000;
    private const short Game = ThanTaiClassicMachine.Gid;

    /// <summary>The win of the forced spin: five Aces on line 1 at stake 100.</summary>
    private const long Win = 15_000;

    private static readonly int[] EveryLine = [.. Enumerable.Range(0, 25)];
    private static readonly short[] Aces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];
    private static readonly short[] Blank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_winning_first_pick_moves_the_win_to_an_escrow_that_holds_the_new_credit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, picks) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var house = await world.HouseAsync(Ct);
        var books = await world.BooksAsync();

        var picked = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;

        Assert.Equal((1, true, 29_700L, false), (picked.Step, picked.Won, picked.Credit, picked.Collected));
        Assert.Equal(wallet - Win, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(29_700, await EscrowAsync(db, picked.GambleId));
        Assert.Equal(house - 14_700, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal("15000|29700|1|2|1", await GambleRowAsync(db, picked.GambleId));
        Assert.Equal("t|15000|29700|f", await StepAsync(db, picked.GambleId, 1));
        Assert.Equal(1L, await TransactionsAsync(db, picked.GambleId));
        Assert.Equal(new SlotGamblePlaying(picked.GambleId, 29_700, 1), await gambles.ReadPlayingAsync(player.Id, Game, Ct));
    }

    [Fact]
    public async Task A_losing_first_pick_hands_the_win_to_the_house_and_ends_the_gamble()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, picks) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var house = await world.HouseAsync(Ct);
        picks.Lose();

        var picked = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;

        Assert.Equal((false, 0L), (picked.Won, picked.Credit));
        Assert.Equal(wallet - Win, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + Win, await world.HouseAsync(Ct));
        Assert.Equal(0, await EscrowAsync(db, picked.GambleId));
        Assert.StartsWith("15000|0|1|4", await GambleRowAsync(db, picked.GambleId), StringComparison.Ordinal);
        Assert.Null(await gambles.ReadPlayingAsync(player.Id, Game, Ct));
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
    }

    [Fact]
    public async Task Each_win_grows_the_escrow_by_what_the_house_adds_and_a_loss_empties_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, picks) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var house = await world.HouseAsync(Ct);
        var books = await world.BooksAsync();

        var first = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        var second = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        Assert.Equal((2, 58_806L), (second.Step, second.Credit));
        Assert.Equal(58_806, await EscrowAsync(db, first.GambleId));

        picks.Lose();
        var third = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;

        Assert.Equal((3, false, 0L), (third.Step, third.Won, third.Credit));
        Assert.Equal(0, await EscrowAsync(db, first.GambleId));
        Assert.Equal(wallet - Win, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + Win, await world.HouseAsync(Ct));
        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(3L, await TransactionsAsync(db, first.GambleId));
        Assert.Equal("t|29700|58806|f", await StepAsync(db, first.GambleId, 2));
    }

    [Fact]
    public async Task A_stop_pays_the_escrow_into_the_wallet_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var picked = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;

        Assert.Equal(29_700, await gambles.CollectAsync(player.Id, Game, SlotGambleCollector.Player, Ct));
        Assert.Null(await gambles.CollectAsync(player.Id, Game, SlotGambleCollector.Player, Ct));

        Assert.Equal(wallet - Win + 29_700, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await EscrowAsync(db, picked.GambleId));
        Assert.StartsWith("15000|29700|1|3|1", await GambleRowAsync(db, picked.GambleId), StringComparison.Ordinal);
        Assert.Equal(2L, await TransactionsAsync(db, picked.GambleId));
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
    }

    [Fact]
    public async Task The_fifth_win_is_paid_out_on_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        long[] credits = [29_700, 58_806, 116_435, 230_541, 456_471];
        SlotGamblePicked? last = null;
        foreach (var credit in credits)
        {
            last = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
            Assert.Equal(credit, last.Credit);
            Assert.Equal(credit == credits[^1], last.Collected);
        }

        Assert.Equal(wallet - Win + 456_471, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await EscrowAsync(db, last!.GambleId));
        Assert.Equal("15000|456471|5|3|4", await GambleRowAsync(db, last.GambleId));
        Assert.Null(await gambles.ReadPlayingAsync(player.Id, Game, Ct));
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
    }

    [Fact]
    public async Task A_second_click_within_the_window_is_dropped_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, picks) = await WorldAsync(db);
        var gambles = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, picks, SlotWorld.SignUpClosed);
        var player = await WinnerAsync(world);

        var first = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        Assert.Equal(SlotGambleRefusal.TooSoon, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.slot_gamble_step WHERE gamble_id = {first.GambleId}"));

        // A loss ends the gamble; the same click again finds it ended a moment ago, and is still the same click.
        var other = await WinnerAsync(world);
        picks.Lose();
        Assert.False((await gambles.PickAsync(await OrderAsync(gambles, other), Ct)).Picked!.Won);
        Assert.Equal(SlotGambleRefusal.TooSoon, (await gambles.PickAsync(await OrderAsync(gambles, other), Ct)).Refusal);
    }

    [Fact]
    public async Task Nothing_is_gambled_without_a_fresh_win()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);

        await world.OrderAsync(player, Game, Blank, Ct);
        await world.SpinAsync(player, Game, 100, EveryLine, Ct);
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);

        // A pop is not gambled.
        await world.OrderAsync(player, Game, null, Ct);
        Assert.True((await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!.Jackpot);
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);

        // A win followed by a spin that wins nothing: the latest spin is the one gambled.
        await world.OrderAsync(player, Game, Aces, Ct);
        await world.SpinAsync(player, Game, 100, EveryLine, Ct);
        await world.OrderAsync(player, Game, Blank, Ct);
        await world.SpinAsync(player, Game, 100, EveryLine, Ct);
        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
    }

    [Fact]
    public async Task The_first_pick_needs_the_win_in_the_wallet_and_writes_nothing_without_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(2_500, Ct);
        await world.OrderAsync(player, Game, Aces, Ct);
        await world.SpinAsync(player, Game, 100, EveryLine, Ct);

        // Spent on another game since: the win is no longer all in the wallet.
        await world.OrderAsync(player, MiniPokerMachine.Gid, SlotWorld.NothingHand, Ct);
        Assert.NotNull((await world.SpinAsync(player, MiniPokerMachine.Gid, 10_000, SlotWorld.OneLine, Ct)).Taken);
        Assert.Equal(5_000, await world.Players.BalanceAsync(player.Main, Ct));

        Assert.Equal(SlotGambleRefusal.InsufficientFunds, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.SlotGambleEscrow}"));
        Assert.Equal(5_000, await world.Players.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_closed_game_refuses_a_first_pick_and_lets_a_playing_gamble_play_on_and_an_ended_login_picks_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var switches = new GameSwitchStore(db.App);
        var player = await WinnerAsync(world);

        await switches.SetAsync(Game, open: false, "the tests", null, Ct);
        Assert.Equal(SlotGambleRefusal.GameClosed, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));

        await switches.SetAsync(Game, open: true, "the tests", null, Ct);
        var first = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        await switches.SetAsync(Game, open: false, "the tests", null, Ct);
        Assert.Equal(2, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!.Step);

        await world.Players.RevokeAsync(player.LoginId, Ct);
        Assert.Equal(SlotGambleRefusal.SessionEnded, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(2, (await gambles.ReadPlayingAsync(player.Id, Game, Ct))!.Step);
        Assert.Equal(58_806, await EscrowAsync(db, first.GambleId));
    }

    [Theory]
    [MemberData(nameof(SlotSpinStoreTests.EveryFaultPoint), MemberType = typeof(SlotSpinStoreTests))]
    public async Task Killed_at_any_point_a_pick_is_whole_or_not_at_all_and_the_same_order_settles_it(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var first = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        var books = await world.BooksAsync();
        var order = await OrderAsync(gambles, player);
        var terminated = false;
        var fault = new OneShotFault(point, async (connection, ct) => terminated = await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var error = await Record.ExceptionAsync(() => gambles.PickAsync(order, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        Assert.True(terminated);
        Assert.True(error is LedgerOutcomeUnknownException or LedgerUnavailableException, $"Not an outcome to ask again about: {error}");
        Assert.Equal(new SlotGamblePlaying(first.GambleId, 29_700, 1), await gambles.ReadPlayingAsync(player.Id, Game, Ct));
        Assert.Equal(29_700, await EscrowAsync(db, first.GambleId));

        var picked = (await gambles.PickAsync(order, Ct)).Picked!;
        Assert.Equal((2, 58_806L), (picked.Step, picked.Credit));
        Assert.Equal(58_806, await EscrowAsync(db, first.GambleId));
        Assert.Equal(2L, await TransactionsAsync(db, first.GambleId));
        Assert.Equal(books, await world.BooksAsync());
    }

    [Fact]
    public async Task A_first_pick_killed_at_its_commit_writes_nothing_and_the_same_order_starts_the_gamble()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var order = await OrderAsync(gambles, player);
        var fault = new OneShotFault(LedgerFaultPoint.BeforeCommit, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        await Record.ExceptionAsync(() => gambles.PickAsync(order, Ct));

        db.Ledger.FaultInjector = null;
        Assert.True(fault.Fired);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
        var picked = (await gambles.PickAsync(order, Ct)).Picked!;
        Assert.Equal((order.NewGambleId, 1), (picked.GambleId, picked.Step));
        Assert.Equal(29_700, await EscrowAsync(db, picked.GambleId));
    }

    [Fact]
    public async Task A_pick_and_two_stops_racing_end_the_gamble_one_way_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var books = await world.BooksAsync();
        for (var round = 0; round < 25; round++)
        {
            await world.OrderAsync(player, Game, Aces, Ct);
            await world.SpinAsync(player, Game, 100, EveryLine, Ct);
            var first = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
            var wallet = await world.Players.BalanceAsync(player.Main, Ct);
            var order = await OrderAsync(gambles, player);

            var pick = Task.Run(() => gambles.PickAsync(order, Ct), Ct);
            var stop = Task.Run(() => gambles.CollectAsync(player.Id, Game, SlotGambleCollector.Player, Ct), Ct);
            var spin = Task.Run(() => gambles.CollectAsync(player.Id, Game, SlotGambleCollector.NextSpin, Ct), Ct);
            var collected = (await Task.WhenAll(stop, spin)).Where(paid => paid is not null).ToArray();
            await pick;
            Assert.True(collected.Length <= 1, $"Round {round}: collected {collected.Length} times.");
            var playing = await gambles.ReadPlayingAsync(player.Id, Game, Ct);
            if (playing is not null)
            {
                // The pick won the race and the stops came too late or read it before: it plays on, held by the escrow.
                Assert.Empty(collected);
                Assert.Equal(playing.Credit, await EscrowAsync(db, first.GambleId));
                Assert.Equal(wallet, await world.Players.BalanceAsync(player.Main, Ct));
                await gambles.CollectAsync(player.Id, Game, SlotGambleCollector.Player, Ct);
            }
            else
            {
                Assert.Single(collected);
                Assert.Equal(0, await EscrowAsync(db, first.GambleId));
                Assert.Equal(wallet + collected[0]!.Value, await world.Players.BalanceAsync(player.Main, Ct));
            }
        }

        Assert.Equal(books, await world.BooksAsync());
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = {(short)AccountKind.SlotGambleEscrow}"));
    }

    [Fact]
    public async Task The_sweeper_pays_out_a_gamble_left_idle()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        var picked = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;

        Assert.Equal(0, await gambles.CollectIdleAsync(TimeSpan.FromMinutes(2), 10, Ct));
        Assert.Equal(1, await gambles.CollectIdleAsync(TimeSpan.Zero, 10, Ct));

        Assert.Equal(wallet - Win + 29_700, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal("15000|29700|1|3|3", await GambleRowAsync(db, picked.GambleId));
        Assert.Equal(0, await gambles.CollectIdleAsync(TimeSpan.Zero, 10, Ct));
    }

    [Fact]
    public async Task The_lever_loses_a_pick_and_marks_it_and_only_with_sign_up_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        await using (var lever = db.Admin.CreateCommand(
            "INSERT INTO game.slot_lever (game_id, gamble_lose_bp, changed_by) VALUES ($1, 10000, 'the tests') ON CONFLICT (game_id) DO UPDATE SET gamble_lose_bp = 10000"))
        {
            lever.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = Game });
            await lever.ExecuteNonQueryAsync(Ct);
        }

        var player = await WinnerAsync(world);
        var lost = (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!;
        Assert.False(lost.Won);
        Assert.Equal("f|15000|0|t", await StepAsync(db, lost.GambleId, 1));

        var open = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "true" }).Build();
        var lab = new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, new Picks(), open, TimeSpan.Zero);
        var other = await WinnerAsync(world);
        Assert.True((await lab.PickAsync(await OrderAsync(lab, other), Ct)).Picked!.Won);
    }

    /// <summary>
    /// A click's answer lost after its COMMIT (an outcome not known), the click asked again as the command does: with the aim it
    /// took when it came. It tells what it made - the pick it aimed at, read back - and picks nothing more: no further step, no
    /// further transaction, not a coin moved. Read again at each attempt, the state would be what the first attempt left, and
    /// the retry a pick nobody asked for (review of B9).
    /// </summary>
    [Fact]
    public async Task A_click_asked_again_after_its_answer_was_lost_tells_what_it_made_and_picks_nothing_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, picks) = await WorldAsync(db);
        var player = await WinnerAsync(world);

        // A first pick that won.
        var start = await gambles.AimAsync(await OrderAsync(gambles, player), Ct);
        var first = (await gambles.PickAsync(start, Ct)).Picked!;
        var books = await world.BooksAsync();
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        Assert.Equal(first, (await gambles.PickAsync(start, Ct)).Picked);
        Assert.Equal((1, true, 29_700L), (first.Step, first.Won, first.Credit));
        Assert.Equal("15000|29700|1|2|1", await GambleRowAsync(db, first.GambleId));
        Assert.Equal(1L, await TransactionsAsync(db, first.GambleId));

        // A further pick, asked three times: one step, one transaction.
        var on = await gambles.AimAsync(await OrderAsync(gambles, player), Ct);
        var second = (await gambles.PickAsync(on, Ct)).Picked!;
        Assert.Equal(second, (await gambles.PickAsync(on, Ct)).Picked);
        Assert.Equal(second, (await gambles.PickAsync(on, Ct)).Picked);
        Assert.Equal((2, 58_806L), (second.Step, second.Credit));
        Assert.Equal(2L, await TransactionsAsync(db, first.GambleId));
        Assert.Equal(58_806, await EscrowAsync(db, first.GambleId));
        Assert.Equal(wallet, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(books, await world.BooksAsync());

        // A first pick that lost, asked again: the loss, not "nothing to gamble".
        var loser = await WinnerAsync(world);
        var before = await world.Players.BalanceAsync(loser.Main, Ct);
        picks.Lose();
        var aimedAtLoss = await gambles.AimAsync(await OrderAsync(gambles, loser), Ct);
        var lost = (await gambles.PickAsync(aimedAtLoss, Ct)).Picked!;
        Assert.False(lost.Won);
        Assert.Equal(lost, (await gambles.PickAsync(aimedAtLoss, Ct)).Picked);
        Assert.Equal(before - Win, await world.Players.BalanceAsync(loser.Main, Ct));
        Assert.Equal(1L, await TransactionsAsync(db, lost.GambleId));
    }

    /// <summary>
    /// A win is gambled only within a day of its spin (<see cref="SlotGambleStore.OfferLife"/>): the client offers X2 at the spin,
    /// and a spin the compaction keeps past its gamble must never be gambled again. Nothing is written.
    /// </summary>
    [Fact]
    public async Task A_win_older_than_a_day_is_not_gambled_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, gambles, _) = await WorldAsync(db);
        var player = await WinnerAsync(world);
        var wallet = await world.Players.BalanceAsync(player.Main, Ct);
        await using (var age = db.Admin.CreateCommand($"UPDATE game.slot_spin SET created_at = created_at - interval '1 day 1 minute' WHERE player_id = {player.Id}"))
        {
            Assert.Equal(1, await age.ExecuteNonQueryAsync(Ct));
        }

        Assert.Equal(SlotGambleRefusal.NothingToGamble, (await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Refusal);
        Assert.Equal(wallet, await world.Players.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));

        // A day less a minute: still offered.
        await using (var younger = db.Admin.CreateCommand($"UPDATE game.slot_spin SET created_at = created_at + interval '2 minutes' WHERE player_id = {player.Id}"))
        {
            Assert.Equal(1, await younger.ExecuteNonQueryAsync(Ct));
        }

        Assert.True((await gambles.PickAsync(await OrderAsync(gambles, player), Ct)).Picked!.Won);
    }

    private static async Task<(SlotWorld World, SlotGambleStore Gambles, Picks Picks)> WorldAsync(TestDatabase db)
    {
        var world = await SlotWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(Game, open: true, "the tests", "open for the tests", Ct));
        var picks = new Picks();
        return (world, new SlotGambleStore(db.App, db.Ledger, TimeProvider.System, picks, SlotWorld.SignUpClosed, TimeSpan.Zero), picks);
    }

    /// <summary>A player whose latest Than Tai spin won <see cref="Win"/>.</summary>
    private static async Task<TestPlayer> WinnerAsync(SlotWorld world)
    {
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.OrderAsync(player, Game, Aces, Ct);
        Assert.Equal(Win, (await world.SpinAsync(player, Game, 100, EveryLine, Ct)).Taken!.Paid);
        return player;
    }

    private static async Task<SlotGambleOrder> OrderAsync(SlotGambleStore gambles, TestPlayer player) =>
        new(await gambles.NextGambleIdAsync(Ct), player.Id, player.LoginId, Game);

    private static async Task<long> EscrowAsync(TestDatabase db, long gambleId) =>
        await db.Ledger.FindBalanceAsync(AccountKind.SlotGambleEscrow, gambleId, Ct) ?? 0;

    /// <summary>base|credit|step|status|collected_by (1 when none, for the first test's shape).</summary>
    private static Task<string> GambleRowAsync(TestDatabase db, long id) => db.ScalarAsync<string>(
        $"SELECT base || '|' || credit || '|' || step || '|' || status || '|' || coalesce(collected_by, 1) FROM game.slot_gamble WHERE id = {id}");

    /// <summary>won|credit_before|credit_after|steered of a pick, booleans as t or f.</summary>
    private static Task<string> StepAsync(TestDatabase db, long id, int step) => db.ScalarAsync<string>(
        $"SELECT (CASE WHEN won THEN 't' ELSE 'f' END) || '|' || credit_before || '|' || credit_after || '|' || (CASE WHEN steered THEN 't' ELSE 'f' END) FROM game.slot_gamble_step WHERE gamble_id = {id} AND step = {step}");

    private static Task<long> TransactionsAsync(TestDatabase db, long id) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.SlotGamble} AND reference_id = {id}");

    /// <summary>The picks' draws: a win unless a loss was asked for. Thread-safe: picks race in one test.</summary>
    private sealed class Picks : IRandomSource
    {
        private readonly Queue<int> _draws = new();
        private readonly Lock _gate = new();

        public void Lose()
        {
            lock (_gate)
            {
                _draws.Enqueue(1);
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_gate)
            {
                return _draws.TryDequeue(out var draw) ? draw % exclusiveMax : 0;
            }
        }
    }
}
