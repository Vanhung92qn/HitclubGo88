using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// THE HOLD (docs/THIET-KE-P6.md §5.6; seam 1, <see cref="ITableMoney.HoldAsync"/>) on real PostgreSQL, through the runtime
/// role: one ledger transaction at the deal, its checks made under the transaction's own locks and in the contract's
/// order, nobody debited by a refusal — and a refusal remembered for its key.
/// </summary>
public sealed class CardTableHoldTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hold_moves_each_seats_hold_from_its_main_account_to_its_own_table_stack_and_writes_the_round_in_one_transaction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(500_000), await world.PlayerAsync(100_000));
        var table = await world.TableOfAsync(ann, bob, cho);
        var round = await world.RoundIdAsync();
        var coins = await world.CoinsAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var held = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(round, table, ann, bob, cho), Ct));

        Assert.False(held.Replayed);
        Assert.Equal(
            [new SeatFunds(0, ann.Id, 900_000, 100_000), new SeatFunds(1, bob.Id, 400_000, 100_000), new SeatFunds(2, cho.Id, 0, 100_000)],
            held.Value.Seats);
        Assert.Equal((900_000, 100_000), (await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal((400_000, 100_000), (await world.MainAsync(bob), await world.StackAsync(bob)));
        Assert.Equal((0, 100_000), (await world.MainAsync(cho), await world.StackAsync(cho)));
        Assert.Equal(coins, await world.CoinsAsync());

        // One ledger transaction, of the kind of a hold, that names the round; and the round's rows with it.
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal((before.Transactions + 1, before.Entries + 6, before.OutboxMessages + 1), after.Counts);
        Assert.Equal([TransactionKind.TableHold], await world.TransactionsOfAsync(round));
        Assert.Equal(held.TransactionId, await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-hold:{round}'"));
        Assert.Equal(
            new RoundRow(CardRoundStatus.Playing, null, null, null, Ended: false, Quarantined: false, Dealt: 3, CardTableWorld.Hold, CardTableWorld.Rate),
            await world.RoundAsync(round));
        Assert.Equal(
            $"0:{ann.Id}:{ann.LoginId}:100000,1:{bob.Id}:{bob.LoginId}:100000,2:{cho.Id}:{cho.LoginId}:100000",
            await db.ScalarAsync<string>($"SELECT string_agg(seat || ':' || player_id || ':' || login_id || ':' || hold, ',' ORDER BY seat) FROM game.card_round_seat WHERE round_id = {round} AND net IS NULL"));
        Assert.Equal("""{"opening": true}""", await db.ScalarAsync<string>($"SELECT parameters::text FROM game.card_round WHERE id = {round}"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT applied AND refusal IS NULL FROM game.card_hold_answer WHERE round_id = {round}"));
        await LedgerProbe.AssertReconciledAsync(db, after.Transactions, Ct);
    }

    /// <summary>
    /// A replay is recognised BEFORE the hold's own checks (review of the frame, FM-9): the same request sent again finds
    /// every stack filled — by its own first application — and answers "applied", never "stranded".
    /// </summary>
    [Fact]
    public async Task The_same_hold_sent_again_is_answered_applied_as_a_replay_with_the_first_applications_numbers_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var first = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));

        // The world has moved on since: the login ended, the switch closed, the balance changed. A replay asks none of it.
        await world.RevokeAsync(ann.LoginId);
        await world.SwitchAsync(open: false);
        await world.StrandAsync(bob, -40_000);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var again = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));

        Assert.True(again.Replayed);
        Assert.Equal(first.TransactionId, again.TransactionId);
        Assert.Equal(first.Value.Seats, again.Value.Seats);
        Assert.Equal([new SeatFunds(0, ann.Id, 900_000, 100_000), new SeatFunds(1, bob.Id, 900_000, 100_000)], again.Value.Seats);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(1L, await world.CountAsync("game.card_round"));
    }

    /// <summary>
    /// V9: a seat that lost elsewhere since it sat down cannot cover — decided on the balance the hold's own lock found,
    /// never on what a table shows. Nobody is debited, no round begins, and the refusal carries what the lock read of
    /// EVERY seat (CLAUDE.md rule 12: the error path refreshes too).
    /// </summary>
    [Fact]
    public async Task A_seat_that_cannot_cover_refuses_the_whole_hold_nobody_is_debited_and_every_seats_locked_balance_comes_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, poor, cho) = (await world.PlayerAsync(), await world.PlayerAsync(99_999), await world.PlayerAsync(100_000));
        var table = await world.TableOfAsync(ann, poor, cho);
        var round = await world.RoundIdAsync();
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(world.HoldOf(round, table, ann, poor, cho), Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.CannotCover)], refusal.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, poor.Id, 99_999, 0), new SeatFunds(2, cho.Id, 100_000, 0)], refusal.Funds);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Null(await world.RoundAsync(round));
        Assert.Equal(0L, await world.CountAsync("game.card_round_seat"));
    }

    /// <summary>
    /// The third money check (V9): the login a seat is held under lives, belongs to an active account, and IS that
    /// player's — each way it can fail refuses the seat, and the seats that pass are not debited either.
    /// </summary>
    [Theory]
    [InlineData("ended")]
    [InlineData("of another player")]
    [InlineData("of a locked account")]
    [InlineData("unknown")]
    public async Task A_seat_whose_login_is_not_live_or_not_its_own_is_refused(string how)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        switch (how)
        {
            case "ended":
                await world.RevokeAsync(bob.LoginId);
                break;
            case "of another player":
                request = request with { Seats = [request.Seats[0], request.Seats[1] with { LoginId = ann.LoginId }] };
                break;
            case "of a locked account":
                await world.AsOwnerAsync($"UPDATE identity.player SET status = 2 WHERE id = {bob.Id}");
                break;
            default:
                request = request with { Seats = [request.Seats[0], request.Seats[1] with { LoginId = 987_654_321 }] };
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(request, Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.LoginNotLive)], refusal.Refused);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_round"));
    }

    /// <summary>
    /// "One table per account" is asserted again where the money is held: a seat of the request without its OPEN row at
    /// THIS table and place is refused — a row that ended, a row at another table, a row at another place.
    /// </summary>
    [Theory]
    [InlineData("never seated")]
    [InlineData("its row ended")]
    [InlineData("seated at another table")]
    [InlineData("seated at another place")]
    public async Task A_seat_without_its_open_row_at_this_table_and_place_is_refused(string how)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, ann);
        switch (how)
        {
            case "its row ended":
                Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.EndSeatAsync(await world.SitAsync(table, 1, bob), Ct)).Value);
                break;
            case "seated at another table":
                await world.SitAsync(await world.TableAsync(), 1, bob);
                break;
            case "seated at another place":
                await world.SitAsync(table, 3, bob);
                break;
            default:
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.NoOpenSeat)], refusal.Refused);

        // Bob may never have had a table stack: the hold opened it to lock it — an empty account, and nothing else.
        var after = await LedgerProbe.SnapshotAsync(db, Ct);
        Assert.Equal(before.Counts, after.Counts);
        Assert.Equal(before.Balances.Where(balance => balance.Value != 0), after.Balances.Where(balance => balance.Value != 0));
        Assert.Equal(0L, await world.CountAsync("game.card_round"));
    }

    /// <summary>
    /// V32: a table stack that is not 0 before the hold is money stranded by a fault. Its seat is refused — the stack is
    /// never topped up, never netted — and the others are not debited.
    /// </summary>
    [Fact]
    public async Task A_seat_whose_table_stack_is_not_empty_is_refused_as_stranded_and_its_stack_is_left_as_it_was()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, stuck) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, stuck);
        await world.StrandAsync(stuck, 100_000);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, stuck), Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.StrandedStack)], refusal.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, stuck.Id, 900_000, 100_000)], refusal.Funds);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(100_000, await world.StackAsync(stuck));
    }

    /// <summary>Every seat is examined before any answer, and each is told its FIRST fault in the contract's order: seat row, login, stack, balance.</summary>
    [Fact]
    public async Task Every_seat_found_wanting_is_named_each_with_its_first_fault_in_the_contracts_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (fine, noRow, noLogin, stranded) = (await world.PlayerAsync(), await world.PlayerAsync(5), await world.PlayerAsync(5), await world.PlayerAsync(150_000));
        var table = await world.TableAsync(seats: 4);
        await world.SitAsync(table, 0, fine);
        await world.SitAsync(table, 2, noLogin);
        await world.SitAsync(table, 3, stranded);

        // Each of the three has every LATER fault as well: no row AND a dead login AND too little; a dead login AND too
        // little; a stack that is not empty AND too little left in the main account.
        await world.RevokeAsync(noRow.LoginId);
        await world.RevokeAsync(noLogin.LoginId);
        await world.StrandAsync(stranded, 100_000);

        var outcome = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, fine, noRow, noLogin, stranded), Ct);

        var refusal = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        Assert.Equal(
            [
                new SeatHoldRefusal(1, SeatHoldFault.NoOpenSeat),
                new SeatHoldRefusal(2, SeatHoldFault.LoginNotLive),
                new SeatHoldRefusal(3, SeatHoldFault.StrandedStack),
            ],
            refusal.Refused);
        Assert.Equal([1_000_000L, 5, 5, 50_000], refusal.Funds.Select(fund => fund.Balance));
    }

    /// <summary>
    /// The game's switch is checked INSIDE the hold, and a game without a row is a closed game (V28): the migration
    /// leaves game 1 closed, and no round begins until an operator opens it — nor after one closes it again.
    /// </summary>
    [Fact]
    public async Task No_round_begins_while_the_games_switch_is_closed_or_missing_and_one_does_once_it_is_opened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db, open: false);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var asMigrated = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct);
        await world.AsOwnerAsync($"DELETE FROM game.game_switch WHERE game_id = {CardTableWorld.Game}");
        var withoutARow = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct);

        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(asMigrated).Why);
        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(withoutARow).Why);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));

        await world.AsOwnerAsync($"INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES ({CardTableWorld.Game}, true, now(), 'test')");
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct));
    }

    /// <summary>The switch is read before the seats: a closed game names no seat, however many are wanting.</summary>
    [Fact]
    public async Task A_closed_game_refuses_before_the_table_and_the_seats_are_looked_at()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db, open: false);
        var (ann, poor) = (await world.PlayerAsync(), await world.PlayerAsync(1));
        var table = await world.TableOfAsync(ann, poor);
        Assert.True(Assert.IsType<StoreAnswer<bool>.Done>(await world.Store.CloseTableAsync(table, Ct)).Value);

        var outcome = await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, poor), Ct);

        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
    }

    /// <summary>
    /// The structural latch and the fence (V8): a table that was closed, a claim whose slot was taken by another start,
    /// a table of another epoch — none of them takes a hold, whatever its seats. The table comes before the seats.
    /// </summary>
    [Theory]
    [InlineData("the table is closed")]
    [InlineData("the slot was claimed again")]
    [InlineData("another incarnation names the same epoch")]
    [InlineData("no such table")]
    public async Task A_table_that_is_not_open_under_the_hosts_claim_takes_no_hold(string how)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, poor) = (await world.PlayerAsync(), await world.PlayerAsync(1));
        var table = await world.TableOfAsync(ann, poor);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, poor);
        switch (how)
        {
            case "the table is closed":
                await world.Store.CloseTableAsync(table, Ct);
                break;
            case "the slot was claimed again":
                await world.ClaimAsync();
                break;
            case "another incarnation names the same epoch":
                request = request with { Host = world.Host with { Incarnation = Guid.NewGuid() } };
                break;
            default:
                request = request with { TableId = table + 1_000 };
                break;
        }

        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(request, Ct);

        Assert.IsType<HoldRefusal.TableNotOpen>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(outcome).Why);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    /// <summary>One live round a table is the database's index: a second hold at a table that plays is invalid, and nobody is debited.</summary>
    [Fact]
    public async Task A_second_live_round_at_a_table_is_invalid_and_nothing_is_written()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho, dan) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob, cho, dan);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct));
        var second = world.HoldOf(await world.RoundIdAsync(), table, ann, bob, cho, dan) with
        {
            Seats = [new HeldSeat(2, cho.Id, cho.LoginId), new HeldSeat(3, dan.Id, dan.LoginId)],
        };
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(second, Ct);

        Assert.Equal("a second live round at the table", Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Invalid>(outcome).Detail);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(1L, await world.CountAsync("game.card_round"));

        // Invalid is not a refusal: nothing is remembered for the id.
        Assert.Equal(0L, await world.CountAsync($"game.card_hold_answer WHERE round_id = {second.RoundId}"));
    }

    /// <summary>All of a hold's request is its intent: an applied round id that comes back with one value different is a conflict — never a replay, never a second hold.</summary>
    [Theory]
    [InlineData("hold")]
    [InlineData("stake")]
    [InlineData("rate")]
    [InlineData("rules")]
    [InlineData("parameters")]
    [InlineData("login")]
    [InlineData("seats")]
    [InlineData("host")]
    public async Task An_applied_round_id_asked_again_with_one_value_different_is_a_conflict(string what)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob, cho) = (await world.PlayerAsync(), await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob, cho);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var applied = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(request, Ct));
        var other = what switch
        {
            "hold" => request with { Hold = request.Hold + 1 },
            "stake" => request with { Stake = request.Stake - 1 },
            "rate" => request with { RakeBasisPoints = 300 },
            "rules" => request with { RulesVersion = 2 },
            "parameters" => request with { Parameters = """{"opening":false}""" },
            "login" => request with { Seats = [request.Seats[0], request.Seats[1] with { LoginId = bob.LoginId + 1_000_000 }] },
            "seats" => request with { Seats = [.. request.Seats, new HeldSeat(2, cho.Id, cho.LoginId)] },
            _ => request with { Host = request.Host with { Incarnation = Guid.NewGuid() } },
        };
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var outcome = await world.Store.HoldAsync(other, Ct);

        Assert.Equal(applied.TransactionId, Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Conflict>(outcome).AppliedTransactionId);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
    }

    [Fact]
    public async Task A_hold_that_cannot_be_throws_and_reaches_no_database()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Hold = 0 }, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Hold = request.Stake - 1 }, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Seats = [request.Seats[0]] }, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Seats = [request.Seats[0], request.Seats[1] with { Seat = 0 }] }, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Seats = [request.Seats[0], request.Seats[1] with { PlayerId = ann.Id }] }, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => world.Store.HoldAsync(request with { Seats = [request.Seats[0], request.Seats[1] with { Seat = 9 }] }, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => world.Store.HoldAsync(null!, Ct));

        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_hold_answer"));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // A refusal is remembered for its key (the lead's ruling on FM2-3)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// FM2-3, the review's own test. The table gave up on attempt 1 of a hold ("unknown"); attempt 2 was examined and
    /// REFUSED — the game was closed — and the table went back to waiting on "this id holds nothing, and never will".
    /// The switch opens. Attempt 1's bytes arrive now, and everything they ask is true again: they must not hold.
    /// </summary>
    [Fact]
    public async Task After_a_refusal_an_earlier_attempt_of_the_same_round_id_that_arrives_later_holds_nothing_whatever_has_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db, open: false);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);

        var refused = await world.Store.HoldAsync(request, Ct);
        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(refused).Why);
        await world.SwitchAsync(open: true);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        // The attempt that was on its way: the same request, executed when it arrives — by another process's store.
        var late = await world.AnotherStore().HoldAsync(request, Ct);

        Assert.IsType<HoldRefusal.GameClosed>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(late).Why);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Null(await world.RoundAsync(request.RoundId));
        Assert.Equal((1_000_000, 0), (await world.MainAsync(ann), await world.StackAsync(ann)));

        // The id is spent, for good; the next deal takes a NEW id, and holds.
        Assert.Equal("""{"kind": "game_closed"}""", await db.ScalarAsync<string>($"SELECT refusal::text FROM game.card_hold_answer WHERE round_id = {request.RoundId} AND NOT applied"));
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(world.HoldOf(await world.RoundIdAsync(), table, ann, bob), Ct));
    }

    /// <summary>
    /// Every refusal is remembered WITH its reason, and every later attempt answers that same refusal — for a seat that
    /// could not cover and was paid since: the same seats, the same balances as the lock found them THEN.
    /// </summary>
    [Fact]
    public async Task A_refusal_for_seats_is_answered_again_as_it_was_first_given_even_after_the_seat_was_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db);
        var (ann, poor) = (await world.PlayerAsync(), await world.PlayerAsync(70_000));
        var table = await world.TableOfAsync(ann, poor);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, poor);
        var first = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(request, Ct)).Why);

        // Paid meanwhile: the seat now covers the hold, and the table stack of the OTHER seat was touched too.
        await db.Ledger.PostAsync(Commands.Transfer("test:pay:0001", ann.Main, poor.Main, 500_000), Ct);
        var before = await LedgerProbe.SnapshotAsync(db, Ct);

        var again = Assert.IsType<HoldRefusal.Seats>(Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(request, Ct)).Why);

        Assert.Equal([new SeatHoldRefusal(1, SeatHoldFault.CannotCover)], first.Refused);
        Assert.Equal(first.Refused, again.Refused);
        Assert.Equal([new SeatFunds(0, ann.Id, 1_000_000, 0), new SeatFunds(1, poor.Id, 70_000, 0)], again.Funds);
        LedgerProbe.AssertUnchanged(before, await LedgerProbe.SnapshotAsync(db, Ct));
        Assert.Equal(0L, await world.CountAsync("game.card_round"));
    }

    /// <summary>
    /// The window between a refusal's rollback and its record: another attempt of the key commits a HOLD there (its
    /// reason to refuse had gone). The refusal is then NOT answered — the id holds, and the attempt says so: a replay.
    /// One id never both "refused" and "held".
    /// </summary>
    [Fact]
    public async Task A_hold_of_the_same_id_that_commits_before_a_refusal_is_recorded_wins_and_the_refused_attempt_answers_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db, open: false);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var request = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        MoneyOutcome<HeldRound, HoldRefusal>? other = null;
        var slow = world.AnotherStore();
        slow.BeforeARefusalIsRemembered = async (roundId, token) =>
        {
            Assert.Equal(request.RoundId, roundId);
            await world.SwitchAsync(open: true);
            other = await world.Store.HoldAsync(request, token);
        };

        var outcome = await slow.HoldAsync(request, Ct);

        var held = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(other);
        Assert.False(held.Replayed);
        var replayed = Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(outcome);
        Assert.True(replayed.Replayed);
        Assert.Equal(held.TransactionId, replayed.TransactionId);
        Assert.Equal(1L, await world.CountAsync($"game.card_hold_answer WHERE round_id = {request.RoundId} AND applied"));
        Assert.Equal((900_000, 100_000), (await world.MainAsync(ann), await world.StackAsync(ann)));
        Assert.Equal([TransactionKind.TableHold], await world.TransactionsOfAsync(request.RoundId));
    }

    /// <summary>
    /// The exclusion is the DATABASE's, whoever writes: under an id answered "refused" no round can be inserted, and an
    /// id whose hold was applied can never be answered "refused" — by the runtime role itself, statement by statement.
    /// </summary>
    [Fact]
    public async Task The_database_lets_no_round_exist_under_a_refused_id_and_no_refusal_under_a_held_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await CardTableWorld.CreateAsync(db, open: false);
        var (ann, bob) = (await world.PlayerAsync(), await world.PlayerAsync());
        var table = await world.TableOfAsync(ann, bob);
        var refused = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Refused>(await world.Store.HoldAsync(refused, Ct));
        await world.SwitchAsync(open: true);
        var held = world.HoldOf(await world.RoundIdAsync(), table, ann, bob);
        Assert.IsType<MoneyOutcome<HeldRound, HoldRefusal>.Applied>(await world.Store.HoldAsync(held, Ct));

        // Another table: one that has no live round, so that the only thing in the round's way is its id.
        var other = await world.TableAsync();

        var roundUnderARefusedId = await Record.ExceptionAsync(async () =>
        {
            await using var insert = db.App.CreateCommand(
                $"""
                INSERT INTO game.card_round (id, table_id, game_id, host_slot, host_epoch, stake, hold, dealt, rake_bp, rules_version, parameters)
                VALUES ({refused.RoundId}, {other}, 1, 1, {world.Host.Epoch}, 1000, 100000, 2, 200, 1, '{"{}"}')
                """);
            await insert.ExecuteNonQueryAsync(Ct);
        });
        var refusalOfAHeldId = await Record.ExceptionAsync(async () =>
        {
            await using var insert = db.App.CreateCommand(
                $"""INSERT INTO game.card_hold_answer (round_id, applied, refusal) VALUES ({held.RoundId}, false, '{"{}"}')""");
            await insert.ExecuteNonQueryAsync(Ct);
        });
        var answerRewritten = await Record.ExceptionAsync(async () =>
        {
            await using var update = db.App.CreateCommand($"UPDATE game.card_hold_answer SET applied = true, refusal = NULL WHERE round_id = {refused.RoundId}");
            await update.ExecuteNonQueryAsync(Ct);
        });

        Assert.Equal("fk_card_round_hold_answer", Assert.IsType<Npgsql.PostgresException>(roundUnderARefusedId).ConstraintName);
        Assert.Equal("card_hold_answer_pkey", Assert.IsType<Npgsql.PostgresException>(refusalOfAHeldId).ConstraintName);
        Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<Npgsql.PostgresException>(answerRewritten).SqlState);
    }
}
