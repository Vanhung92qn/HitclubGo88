using Games.Chan;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Chan.ChanWorld;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// Chắn's store on a real PostgreSQL (docs/THIET-KE-CHAN.md §12 step 6): the lobby V320 seeds, seats, the deal's hold, moves applied
/// once per command and in turn under the round's lock, the clock's moves, the settlement and the void — each money move one ledger
/// transaction that balances.
/// </summary>
public sealed class ChanStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    // Five same pairs, four rank pairs, Nhị Vạn twice: a win as dealt (a heaven win with a lone wait); Chi Chi first, so the drawer deals himself.
    private static readonly int[] HeavenHand = [24, 24, 9, 9, 10, 10, 12, 12, 14, 14, 1, 17, 2, 18, 5, 21, 15, 23, 0, 0];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_lobby_is_seeded_as_the_owner_chose_and_the_game_comes_in_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct, open: false);

        var halls = await world.Store.ReadHallsAsync(Ct);
        Assert.Equal(6, halls.Count);
        Assert.All(halls.Where(hall => hall.DenLang == 1), hall => Assert.Equal([WinRule.Free, WinRule.FourEleven], hall.Rules.Select(rule => rule.Rule).Distinct()));
        Assert.All(halls.Where(hall => hall.DenLang == 2), hall => Assert.Equal([WinRule.Free, WinRule.Plain, WinRule.FourSeven], hall.Rules.Select(rule => rule.Rule).Distinct()));
        Assert.Equal([1000L, 2000, 5000], halls.Single(hall => hall.Id == 1).Stakes);
        Assert.Equal([100_000L, 200_000, 500_000], halls.Single(hall => hall.Id == 6).Stakes);
        Assert.All(halls.SelectMany(hall => hall.Rules), rule => Assert.Equal(20, rule.MostPoints));
        Assert.Equal(90, (await world.Store.ReadGroupsAsync(Ct)).Count);

        var group = await world.GroupAsync(2, WinRule.Free, 2, 1000, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(ChanRefusal.GameClosed, (await world.Store.JoinGroupAsync(group.Id, player.Id, Funds, Ct)).Refusal);
    }

    [Fact]
    public async Task A_group_fills_its_tables_then_makes_another_and_checks_the_wallet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var group = await world.GroupAsync(2, WinRule.Free, 2, 1000, Ct);

        var (_, first) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (_, second) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (_, third) = await world.SeatedAsync(group.Id, Funds, Ct);
        Assert.Equal(first, second);
        Assert.NotEqual(first, third);

        var poor = await world.Players.PlayerAsync(9_999, Ct);
        Assert.Equal(ChanRefusal.NotEnoughMoney, (await world.Store.JoinGroupAsync(group.Id, poor.Id, 9_999, Ct)).Refusal);

        var read = await world.Store.ReadTableAsync(first, Ct);
        Assert.Equal([(short)1, (short)2], read!.Seats.Select(seat => seat.SeatNo));
        Assert.Equal(ChanRefusal.TableFull, (await world.Store.JoinTableAsync(first, poor.Id, Funds, Ct)).Refusal);
    }

    [Fact]
    public async Task A_private_table_is_joined_by_its_code_and_a_player_sits_at_one_table()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var maker = await world.Players.PlayerAsync(Funds, Ct);
        var made = await world.Store.CreatePrivateAsync(1, WinRule.FourEleven, 4, 2000, maker.Id, Funds, new CryptoRandomSource(), Ct);
        Assert.True(made.Done);
        var table = (await world.Store.ReadTableAsync(made.TableId!.Value, Ct))!.Table;
        Assert.Equal(ChanTableRow.Private, table.Kind);
        Assert.Matches("^[0-9]{4}$", table.Code);

        var friend = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(table.Id, (await world.Store.JoinCodeAsync(table.Code!, friend.Id, Funds, Ct)).TableId);
        Assert.Equal(ChanRefusal.NoTable, (await world.Store.JoinCodeAsync(table.Code == "0000" ? "0001" : "0000", friend.Id, Funds, Ct)).Refusal);

        var group = await world.GroupAsync(1, WinRule.Free, 4, 1000, Ct);
        Assert.Equal(ChanRefusal.SeatedElsewhere, (await world.Store.JoinGroupAsync(group.Id, friend.Id, Funds, Ct)).Refusal);
        Assert.Equal(ChanRefusal.BadRequest, (await world.Store.CreatePrivateAsync(1, WinRule.Plain, 4, 1000, friend.Id, Funds, new CryptoRandomSource(), Ct)).Refusal);
    }

    [Fact]
    public async Task Only_the_owner_starts_with_the_others_ready_and_the_deal_holds_each_wallet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var group = await world.GroupAsync(2, WinRule.Free, 2, 1000, Ct);
        var (owner, table) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (other, _) = await world.SeatedAsync(group.Id, 15_000, Ct);

        Assert.Equal(ChanRefusal.CannotStart, (await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct)).Answer.Refusal);
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        Assert.Equal(ChanRefusal.CannotStart, (await world.Store.StartAsync(table, other.Id, new CryptoRandomSource(), Ct)).Answer.Refusal);

        var (answer, roundId) = await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct);
        Assert.True(answer.Done);

        // The cap: the smaller wallet (15K) within [10K, 20K]; each holds min(wallet, 1 × 15K).
        var read = (await world.Store.ReadTableAsync(table, Ct))!;
        Assert.Equal(15_000, read.Round!.Cap);
        Assert.Equal([15_000L, 15_000], read.Round.Holds);
        Assert.Equal(30_000, await world.EscrowAsync(roundId!.Value, Ct));
        Assert.Equal(Funds - 15_000, await world.BalanceAsync(owner, Ct));
        Assert.Equal(0, await world.BalanceAsync(other, Ct));
        Assert.All(read.Seats, seat => Assert.False(seat.Ready));
        Assert.Equal(Stage.DealerDraw, read.Round.Round.Stage);

        // Dealt players stay for the round, and are not ready during it; a second start is refused.
        Assert.Equal(ChanRefusal.InRound, (await world.Store.LeaveAsync(other.Id, Ct)).Refusal);
        Assert.Equal(ChanRefusal.InRound, (await world.Store.ReadyAsync(other.Id, Ct)).Refusal);
        Assert.Equal(ChanRefusal.CannotStart, (await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct)).Answer.Refusal);
    }

    [Fact]
    public async Task A_command_is_applied_once_a_refused_move_writes_nothing_and_strangers_do_not_play()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, other, table, roundId) = await StartedAsync(world, new CryptoRandomSource());

        var command = Guid.NewGuid().ToString();
        Assert.Equal(ChanMoveOutcome.Applied, (await world.MoveAsync(table, owner, new Move.ChooseStock(1), command, Ct)).Outcome);
        Assert.Equal(ChanMoveOutcome.AlreadyApplied, (await world.MoveAsync(table, owner, new Move.ChooseStock(1), command, Ct)).Outcome);
        Assert.Equal(1, (await world.RoundRowAsync(roundId, Ct)).Moves);

        var refused = await world.MoveAsync(table, other, new Move.ChooseFlip(2), cancellationToken: Ct);
        Assert.Equal((ChanMoveOutcome.Refused, Refusal.NotYourTurn), (refused.Outcome, refused.Refusal));
        Assert.Equal(1, (await world.RoundRowAsync(roundId, Ct)).Moves);

        var stranger = await world.Players.PlayerAsync(Funds, Ct);
        Assert.Equal(ChanMoveOutcome.NotPlaying, (await world.MoveAsync(table, stranger, new Move.Draw(), cancellationToken: Ct)).Outcome);
    }

    [Fact]
    public async Task Two_moves_at_once_on_one_round_one_wins_and_one_command_twice_applies_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, _, table, roundId) = await StartedAsync(world, new CryptoRandomSource());

        var outcomes = await Task.WhenAll(Enumerable.Range(1, 6).Select(group =>
            world.MoveAsync(table, owner, new Move.ChooseStock(group % 5 + 1), cancellationToken: Ct)));
        Assert.Equal(1, outcomes.Count(outcome => outcome.Outcome == ChanMoveOutcome.Applied));
        Assert.Equal(1, (await world.RoundRowAsync(roundId, Ct)).Moves);

        var command = Guid.NewGuid().ToString();
        var same = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => world.MoveAsync(table, owner, new Move.ChooseFlip(5), command, Ct)));
        Assert.Equal(1, same.Count(outcome => outcome.Outcome == ChanMoveOutcome.Applied));
        Assert.Equal(2, (await world.RoundRowAsync(roundId, Ct)).Moves);
    }

    [Fact]
    public async Task A_heaven_win_settles_once_paying_the_winner_less_the_rake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, other, table, roundId) = await StartedAsync(world, new StackedShuffle(StackedShuffle.TwoSeats(HeavenHand)));
        var houseBefore = await world.HouseRakeAsync(Ct) ?? 0;

        await world.MoveAsync(table, owner, new Move.ChooseStock(1), cancellationToken: Ct);
        await world.MoveAsync(table, owner, new Move.ChooseFlip(2), cancellationToken: Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(6), Ct);
        Assert.Equal((true, false), await world.Store.TickAsync(roundId, Ct));
        Assert.Equal(Stage.Opening, (await world.Store.ReadTableAsync(table, Ct))!.Round!.Round.Stage);

        Assert.Equal(ChanMoveOutcome.Applied, (await world.MoveAsync(table, owner, new Move.DeclareWin(), cancellationToken: Ct)).Outcome);
        var called = await world.MoveAsync(table, owner, new Move.CallOut(PatternTally.Of((Pattern.HeavenWin, 1))), cancellationToken: Ct);
        Assert.True(called.Ended);
        Assert.Contains(roundId, await world.Store.ReadDueAsync(Ct));

        Assert.True(await world.Store.SettleAsync(roundId, Ct));
        Assert.False(await world.Store.SettleAsync(roundId, Ct));

        // Thiên Ù called alone (its lone wait may stay uncalled): 4 points × 1K; cap 20K; rake 2 % of 4,000.
        var row = await world.RoundRowAsync(roundId, Ct);
        Assert.Equal((short)2, row.Status);
        Assert.Equal(new long[] { 3_920, -4_000 }, row.Nets!);
        Assert.Equal(new long[] { 80, 0 }, row.Rakes!);
        Assert.Equal(Funds + 3_920, await world.BalanceAsync(owner, Ct));
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(other, Ct));
        Assert.Equal(0, await world.EscrowAsync(roundId, Ct));
        Assert.Equal(houseBefore + 80, await world.HouseRakeAsync(Ct));
        Assert.Empty(await world.Store.ReadDueAsync(Ct));

        // The results show first (the client's phases 10–13): no next round before they are over.
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        Assert.Equal(ChanRefusal.CannotStart, (await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct)).Answer.Refusal);
        await world.ShiftAsync(roundId, TimeSpan.FromMilliseconds(ChanClock.Results), Ct);

        // The table remembers: the owner won and called right — his streak (Thông) and his drawing of the dealer next round.
        var (_, next) = await world.Store.StartAsync(table, owner.Id, new CryptoRandomSource(), Ct);
        var again = (await world.Store.ReadTableAsync(table, Ct))!.Round!;
        Assert.Equal(next, again.Id);
        Assert.Equal([true, false], again.Round.Setup.Streak);
        Assert.Equal(0, again.Round.Setup.Drawer);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_holds_stops_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, other, table, roundId) = await StartedAsync(world, new StackedShuffle(StackedShuffle.TwoSeats(HeavenHand)));
        await world.MoveAsync(table, owner, new Move.ChooseStock(1), cancellationToken: Ct);
        await world.MoveAsync(table, owner, new Move.ChooseFlip(2), cancellationToken: Ct);
        await world.ShiftAsync(roundId, TimeSpan.FromSeconds(6), Ct);
        await world.Store.TickAsync(roundId, Ct);
        await world.MoveAsync(table, owner, new Move.DeclareWin(), cancellationToken: Ct);
        Assert.True((await world.MoveAsync(table, owner, new Move.CallOut(PatternTally.Of((Pattern.HeavenWin, 1))), cancellationToken: Ct)).Ended);

        // A coin slipped into the escrow from outside the round: nothing is paid out of it until somebody looks.
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.ChanRoundEscrow, roundId, Ct);
        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("chan:test:slipped"), TransactionKind.Transfer, [new Posting(other.Main, -1), new Posting(escrow, 1)]), Ct);
        await Assert.ThrowsAsync<ChanEscrowMismatchException>(() => world.Store.SettleAsync(roundId, Ct));
        Assert.Equal((short)1, (await world.RoundRowAsync(roundId, Ct)).Status);
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(owner, Ct));
    }

    [Fact]
    public async Task The_clock_plays_a_silent_round_to_a_draw_that_gives_every_hold_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, other, table, roundId) = await StartedAsync(world, new CryptoRandomSource());

        var ticks = 0;
        while (true)
        {
            await world.ShiftAsync(roundId, TimeSpan.FromSeconds(13), Ct);
            var (moved, ended) = await world.Store.TickAsync(roundId, Ct);
            ticks += moved ? 1 : 0;
            if (ended)
            {
                break;
            }

            Assert.True(ticks < 500, "the clock never ends the round");
        }

        var read = (await world.Store.ReadTableAsync(table, Ct))!.Round!;
        Assert.Equal(DrawReason.StockOut, read.Round.DrawnBy);
        Assert.True(await world.Store.SettleAsync(roundId, Ct));
        Assert.Equal(new long[] { 0, 0 }, (await world.RoundRowAsync(roundId, Ct)).Nets!);
        Assert.Equal(Funds, await world.BalanceAsync(owner, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(other, Ct));
        Assert.Equal(0, await world.EscrowAsync(roundId, Ct));
    }

    [Fact]
    public async Task A_void_gives_every_hold_back_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var (owner, other, _, roundId) = await StartedAsync(world, new CryptoRandomSource());

        Assert.True(await world.Store.VoidAsync(roundId, Ct));
        Assert.False(await world.Store.VoidAsync(roundId, Ct));
        Assert.Equal((short)3, (await world.RoundRowAsync(roundId, Ct)).Status);
        Assert.Equal(Funds, await world.BalanceAsync(owner, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(other, Ct));
        Assert.Equal(0, await world.EscrowAsync(roundId, Ct));
        Assert.False(await world.Store.SettleAsync(roundId, Ct));
    }

    /// <summary>Two players with <see cref="Funds"/> at a two-seat Tự do table without đền làng at 1K, the other ready, a round started.</summary>
    private static async Task<(TestPlayer Owner, TestPlayer Other, long Table, long Round)> StartedAsync(ChanWorld world, IRandomSource shuffle)
    {
        var group = await world.GroupAsync(2, WinRule.Free, 2, 1000, Ct);
        var (owner, table) = await world.SeatedAsync(group.Id, Funds, Ct);
        var (other, _) = await world.SeatedAsync(group.Id, Funds, Ct);
        Assert.True((await world.Store.ReadyAsync(other.Id, Ct)).Done);
        var (answer, roundId) = await world.Store.StartAsync(table, owner.Id, shuffle, Ct);
        Assert.True(answer.Done, $"start: {answer}");
        return (owner, other, table, roundId!.Value);
    }
}
