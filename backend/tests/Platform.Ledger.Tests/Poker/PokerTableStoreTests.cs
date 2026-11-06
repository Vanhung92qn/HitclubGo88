using Games.Poker.Aof;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Poker.PokerWorld;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// Poker AOF's money on real PostgreSQL, through the runtime role (docs/THIET-KE-POKER-AOF.md §6): the buy-in once per sitting, a
/// refused one keeping no place, a hand won alone and a showdown each settled in ONE transaction between the table stacks (rake on the
/// showdown only), the top-up before the next hand, cash-outs within the stack less the buy-in and never in a live hand, the stack paid
/// back when the sitting ends, the brake when a dealt stack moved. Level 1: blinds 250/500, 4,000 to sit; heads-up the button is the
/// small blind and acts first.
/// </summary>
public sealed class PokerTableStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_sitting_buys_in_once_and_a_player_short_of_it_keeps_no_place()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var player = await world.SeatedAsync(table, 100_000, 1, Ct);

        Assert.Equal(96_000, await world.MainAsync(player));
        Assert.Equal(4_000, await world.StackAsync(player));

        // Sitting where it sits already is done; nothing more is bought.
        var again = await world.Store.SitAsync(table, player.Id, 3, machine: false, Ct);
        Assert.True(again.Answer.IsDone);
        Assert.Equal(96_000, await world.MainAsync(player));
        var sitting = await world.Store.ReadSittingAsync(player.Id, Ct);
        Assert.Equal(1, sitting!.SeatNo);
        Assert.Equal(1, await world.TransactionsAsync(LedgerReferenceKind.PokerSeat, sitting.Id, TransactionKind.TableBuyIn));

        var poor = await world.Players.PlayerAsync(3_999, Ct);
        var refused = await world.Store.SitAsync(table, poor.Id, 2, machine: false, Ct);
        Assert.Equal(PokerRefusal.NotEnoughMoney, refused.Answer.Refusal);
        Assert.Null(await world.Store.ReadSittingAsync(poor.Id, Ct));
        Assert.Equal(3_999, await world.MainAsync(poor));
    }

    [Fact]
    public async Task A_hand_won_alone_moves_the_small_blind_and_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        var big = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, "2♣ 7♦", "3♣ 8♦");

        // The big blind may not move before the small blind; the small blind folds; the same command again is done once.
        Assert.Equal(PokerRefusal.NotYourTurn, (await world.ActAsync(table, big, Command(), AofMove.AllIn)).Refusal);
        var fold = Command();
        Assert.True((await world.ActAsync(table, small, fold, AofMove.Fold)).IsDone);
        Assert.True((await world.ActAsync(table, small, fold, AofMove.Fold)).IsDone);

        await world.CloseAndSettleAsync(lease, hand);

        // Sent again once its hand is over, the command is still done (not "not your turn"); the same command for another move is refused.
        Assert.True((await world.ActAsync(table, small, fold, AofMove.Fold)).IsDone);
        Assert.Equal(PokerRefusal.BadRequest, (await world.ActAsync(table, small, fold, AofMove.AllIn)).Refusal);

        Assert.Equal(3_750, await world.StackAsync(small));
        Assert.Equal(4_250, await world.StackAsync(big));
        Assert.Equal(0, await world.HouseRakeAsync());
        Assert.False(await world.Store.SettleAsync(lease, hand, Ct));
        Assert.Equal(1, await world.TransactionsAsync(LedgerReferenceKind.PokerHand, hand, TransactionKind.Settle));
        var row = await world.Store.ReadHandAsync(hand, Ct);
        Assert.Equal(PokerHandStatus.Settled, row!.Status);
        Assert.False(row.Showdown);
        Assert.True(row.Board.IsEmpty);
    }

    [Fact]
    public async Task A_showdown_pays_the_best_hand_less_the_rake_and_the_loser_is_topped_up_before_the_next_hand()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var aces = await world.SeatedAsync(table, 10_000, 1, Ct);
        var kings = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, "A♠ A♥", "K♣ K♦");

        Assert.True((await world.ActAsync(table, aces, Command(), AofMove.AllIn)).IsDone);
        Assert.True((await world.ActAsync(table, kings, Command(), AofMove.AllIn)).IsDone);
        await world.CloseAndSettleAsync(lease, hand, "2♣ 7♦ 9♠ J♥ 3♣");

        // 4,000 taken from the kings, 2 % of it raked.
        Assert.Equal(7_920, await world.StackAsync(aces));
        Assert.Equal(0, await world.StackAsync(kings));
        Assert.Equal(80, await world.HouseRakeAsync());
        var row = await world.Store.ReadHandAsync(hand, Ct);
        Assert.Equal(5, row!.Board.Length);
        Assert.Equal((short)1_000, row.SeatOf(1).OddsRiver);
        Assert.Equal((short)0, row.SeatOf(2).OddsRiver);
        Assert.InRange(row.SeatOf(1).OddsShow!.Value, (short)790, (short)850);

        // The next hand is not due before this one ends; the loser is brought back to 4,000 from its main account, once.
        await world.ShiftAsync(hand, TimeSpan.FromMinutes(1));
        var sitting = (await world.Store.ReadSittingAsync(kings.Id, Ct))!;
        Assert.Equal((true, false), await world.Store.TopUpAsync(sitting.Id, Ct));
        Assert.Equal((false, false), await world.Store.TopUpAsync(sitting.Id, Ct));
        Assert.Equal(4_000, await world.StackAsync(kings));
        Assert.Equal(2_000, await world.MainAsync(kings));
    }

    [Fact]
    public async Task A_cash_out_takes_at_most_the_stack_above_the_buy_in_never_in_a_live_hand_and_once_per_command()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var aces = await world.SeatedAsync(table, 10_000, 1, Ct);
        var kings = await world.SeatedAsync(table, 20_000, 2, Ct);
        var first = await world.DealAsync(lease, table, 0, "A♠ A♥", "K♣ K♦");

        Assert.Equal(PokerRefusal.InHand, (await world.Store.CashOutAsync(aces.Id, Command(), 100, Ct)).Refusal);
        Assert.Equal(PokerRefusal.InHand, (await world.Store.EndSittingAsync((await world.Store.ReadSittingAsync(aces.Id, Ct))!.Id, PokerLeft.StoodUp, Ct)).Refusal);
        Assert.True((await world.ActAsync(table, aces, Command(), AofMove.AllIn)).IsDone);
        Assert.True((await world.ActAsync(table, kings, Command(), AofMove.AllIn)).IsDone);
        await world.CloseAndSettleAsync(lease, first, "2♣ 7♦ 9♠ J♥ 3♣");

        Assert.Equal(7_920, await world.StackAsync(aces));
        Assert.Equal(PokerRefusal.TooMuch, (await world.Store.CashOutAsync(aces.Id, Command(), 3_921, Ct)).Refusal);
        var command = Command();
        Assert.True((await world.Store.CashOutAsync(aces.Id, command, 3_920, Ct)).IsDone);
        Assert.True((await world.Store.CashOutAsync(aces.Id, command, 3_920, Ct)).IsDone);
        Assert.Equal(4_000, await world.StackAsync(aces));
        Assert.Equal(6_000 + 3_920, await world.MainAsync(aces));

        // One command id for two different amounts is a bug to shout about (CLAUDE.md rule 3).
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => world.Store.CashOutAsync(aces.Id, command, 10, Ct));

        // Ending the sitting pays the whole stack back.
        var sitting = (await world.Store.ReadSittingAsync(aces.Id, Ct))!;
        Assert.True((await world.Store.EndSittingAsync(sitting.Id, PokerLeft.StoodUp, Ct)).IsDone);
        Assert.True((await world.Store.EndSittingAsync(sitting.Id, PokerLeft.StoodUp, Ct)).IsDone);
        Assert.Equal(0, await world.StackAsync(aces));
        Assert.Equal(6_000 + 7_920, await world.MainAsync(aces));
        Assert.Null(await world.Store.ReadSittingAsync(aces.Id, Ct));
    }

    [Fact]
    public async Task A_seat_out_of_time_is_folded_and_sits_out_until_it_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        var big = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, "2♣ 7♦", "3♣ 8♦");

        Assert.False(await world.Store.TimeOutAsync(lease, table, Ct));
        await world.ShiftAsync(hand, TimeSpan.FromSeconds(20));
        Assert.True(await world.Store.TimeOutAsync(lease, table, Ct));
        Assert.Equal(PokerRefusal.NotYourTurn, (await world.ActAsync(table, small, Command(), AofMove.AllIn)).Refusal);
        await world.CloseAndSettleAsync(lease, hand);

        var row = await world.Store.ReadHandAsync(hand, Ct);
        Assert.Equal(AofAction.TimedOut, row!.SeatOf(1).Action);
        Assert.True((await world.Store.ReadSittingAsync(small.Id, Ct))!.SittingOut);

        // Sitting out, it is not dealt in: two seats are needed, one is there.
        await world.ShiftAsync(hand, TimeSpan.FromMinutes(1));
        Assert.Null(await world.Store.DealAsync(lease, table, new SeededSource(3), new SeededSource(4), Ct));
        Assert.True((await world.Store.ReturnSeatAsync(small.Id, Ct)).IsDone);

        // Back, it is short of the buy-in after its blind: dealt in only once topped up.
        Assert.Null(await world.Store.DealAsync(lease, table, new SeededSource(3), new SeededSource(4), Ct));
        Assert.Equal((true, false), await world.Store.TopUpAsync((await world.Store.ReadSittingAsync(small.Id, Ct))!.Id, Ct));
        Assert.Equal(4_000, await world.StackAsync(small));
        Assert.NotNull(await world.Store.DealAsync(lease, table, new SeededSource(3), new SeededSource(4), Ct));
        Assert.Equal(4_250, await world.StackAsync(big));
    }

    [Fact]
    public async Task A_dealt_stack_that_moved_brakes_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var table = await world.TableAsync(cancellationToken: Ct);
        var small = await world.SeatedAsync(table, 10_000, 1, Ct);
        var big = await world.SeatedAsync(table, 10_000, 2, Ct);
        var hand = await world.DealAsync(lease, table, 0, "2♣ 7♦", "3♣ 8♦");
        Assert.True((await world.ActAsync(table, small, Command(), AofMove.Fold)).IsDone);

        // Something moves the small blind's stack behind the store's back, between the deal and the settlement.
        var stack = await db.Ledger.EnsureAccountAsync(AccountKind.PokerSeatStack, small.Id, Ct);
        await db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From("test:leak"), TransactionKind.Transfer, [new Posting(stack, -1), new Posting(small.Main, 1)]), Ct);

        Assert.True(await world.Store.CloseAsync(lease, hand, new SeededSource(5), new SeededSource(6), Ct));
        await Assert.ThrowsAsync<PokerStackMismatchException>(() => world.Store.SettleAsync(lease, hand, Ct));
        Assert.Equal(PokerHandStatus.Closed, (await world.Store.ReadHandAsync(hand, Ct))!.Status);
        Assert.Equal(4_000, await world.StackAsync(big));
    }
}
