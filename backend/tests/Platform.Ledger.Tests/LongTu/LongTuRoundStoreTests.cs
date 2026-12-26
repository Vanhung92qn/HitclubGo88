using Games.LongTu;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LongTu;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.LongTu;

/// <summary>
/// Long Tu's rounds in the database (docs/cong/go88/HOP-DONG-LONG-TU.md §5, §7, §8): a round committed at its open — eight cards, a key,
/// six quotes and the hash —, a request taken or refused whole on the turn the clock is in and never twice, the close that lays the cards
/// shown (the set result and auto-lose in it, each marked, else the deal), a settlement against the house to the coin at the quote each
/// bet was TAKEN at, voids, the escrow brake, and 🔴 the fourth card of each side in no read before the settlement. On real PostgreSQL,
/// through the runtime role, every money result read back from the ledger. Expected amounts are worked out by hand from the quote in the
/// bet's row (stake × quote ÷ 100), never by the code under test.
/// </summary>
public sealed class LongTuRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The open commits the round: eight cards, a key, the six quotes counted from the cards each turn will have shown, and the hash
    /// 15005 publishes — SHA-256 of '#counter{blue|red}key' (contract §7).
    /// </summary>
    [Fact]
    public async Task A_round_opens_committed_to_its_cards_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);
        var (blue, red) = await world.CommitmentAsync(round.Id);
        var key = await world.KeyAsync(round.Id);

        Assert.Equal(1, round.Counter);
        Assert.Equal(LongTuRoundStatus.Open, round.Status);
        Assert.Null(round.Reveal);
        Assert.True(Commitment.IsKey(key), key);
        Assert.Equal(Commitment.Of(1, Deal.Of(blue, red), key), round.Md5);
        Assert.Matches("^[0-9a-f]{64}$", round.Md5);
        Assert.Equal(Odds.ForRound(Deal.Of(blue, red)), round.Quotes);
        Assert.Equal(TimeSpan.FromSeconds(43), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(45), round.SettlesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(60), round.EndsAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        // The record holds arrays, so it is compared by what it says, not by the record's own equality.
        var read = Assert.IsType<LongTuRoundRecord>(await world.Store.ReadLatestRoundAsync(Ct));
        Assert.Equal((round.Id, round.Counter, round.Md5), (read.Id, read.Counter, read.Md5));
        Assert.Equal(round.Quotes, read.Quotes);
    }

    /// <summary>
    /// 🔴 The read of a live round hands over the cards the clock says are face up and nothing else: one a side at the open, two at the
    /// second turn, three at the third — the FOURTH of each side, which decides the round, only once it is settled, with the key and the
    /// whole deal (contract §7). The round is closed here and still hands over three a side: between the close and the settlement the row
    /// holds all eight.
    /// </summary>
    [Fact]
    public async Task No_read_of_a_live_round_hands_over_a_card_that_is_not_turned_over_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (blue, red) = await world.CommitmentAsync(round.Id);

        for (var turn = 0; turn < RoundRules.Turns; turn++)
        {
            await world.MoveToAsync(round.Id, LongTuWorld.Turn(turn), Ct);
            var live = Assert.IsType<LongTuRoundRecord>(await world.Store.ReadRoundAsync(round.Id, Ct));

            Assert.Equal(turn + 1, live.Turned);
            Assert.Equal(blue[..(turn + 1)], live.TurnedBlue);
            Assert.Equal(red[..(turn + 1)], live.TurnedRed);
            Assert.Null(live.Reveal);
        }

        await world.CloseAsync(lease, round.Id, Ct);
        var closed = Assert.IsType<LongTuRoundRecord>(await world.Store.ReadRoundAsync(round.Id, Ct));

        Assert.Equal(3, closed.Turned);
        Assert.Null(closed.Reveal);

        await world.SettleAsync(lease, round.Id, Ct);
        var settled = Assert.IsType<LongTuRoundRecord>(await world.Store.ReadRoundAsync(round.Id, Ct));

        Assert.Equal(4, settled.Turned);
        var reveal = Assert.IsType<LongTuReveal>(settled.Reveal);
        Assert.Equal(ResultSource.Drawn, reveal.Source);
        Assert.Equal(Deal.Of(blue, red), reveal.Drawn);
        Assert.Equal(round.Md5, Commitment.HashOf(reveal.ResultText(settled.Counter)));
    }

    /// <summary>
    /// A bet moves the stake into the round's escrow, carries the quote it was taken at, and the round pays from THAT: the winning side's
    /// stake × its quote, the losers nothing, the house the difference. Worked out by hand from the quote in the row.
    /// </summary>
    [Fact]
    public async Task A_settled_round_pays_each_bet_at_the_quote_its_row_carries_and_the_house_takes_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var winner = await world.Players.PlayerAsync(Funds, Ct);
        var loser = await world.Players.PlayerAsync(Funds, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var houseBefore = await world.BalanceAsync(house, Ct);

        // Both cells of the first turn are always open (contract §2): one player on each side, and the round is laid on the winner's.
        var blueQuote = await world.QuoteAsync(round.Id, 0, BetSide.Blue);
        var redQuote = await world.QuoteAsync(round.Id, 0, BetSide.Red);
        var onBlue = await world.TakeAsync(round.Id, winner, 0, BetSide.Blue, 10_000, Ct);
        var onRed = await world.TakeAsync(round.Id, loser, 0, BetSide.Red, 4_000, Ct);

        Assert.Equal(blueQuote, onBlue.Bet!.OddsHundredths);
        Assert.Equal(redQuote, onRed.Bet!.OddsHundredths);
        Assert.Equal(14_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(Funds - 10_000, await world.BalanceAsync(winner.Main, Ct));

        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayAsync(round.Id, RoundOutcome.Blue, Ct);
        await world.SettleAsync(lease, round.Id, Ct);

        var paid = 10_000L * blueQuote / 100;
        Assert.Equal(Funds - 10_000 + paid, await world.BalanceAsync(winner.Main, Ct));
        Assert.Equal(Funds - 4_000, await world.BalanceAsync(loser.Main, Ct));
        Assert.Equal(paid, await world.ReturnedAsync(round.Id, winner));
        Assert.Equal(0, await world.ReturnedAsync(round.Id, loser));
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(houseBefore + 14_000 - paid, await world.BalanceAsync(house, Ct));
    }

    /// <summary>A draw gives every stake back, whichever cell it went on, and the house keeps nothing of the round.</summary>
    [Fact]
    public async Task A_draw_gives_every_stake_back_and_the_house_keeps_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var houseBefore = await world.BalanceAsync(house, Ct);
        await world.TakeAsync(round.Id, player, 0, BetSide.Blue, 2_500, Ct);
        await world.TakeAsync(round.Id, player, 0, BetSide.Red, 1_000, Ct);

        await world.CloseAsync(lease, round.Id, Ct);
        var (blue, red) = await world.CommitmentAsync(round.Id);
        if (Lever.LayFor(RoundOutcome.Draw, Deal.Of(blue, red), new CryptoRandomSource()) is null)
        {
            // Three cards up on each side cannot always be levelled (contract §8.3). This deal cannot: nothing left to check.
            return;
        }

        await world.LayAsync(round.Id, RoundOutcome.Draw, Ct);
        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_500, await world.ReturnedAsync(round.Id, player));
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(houseBefore, await world.BalanceAsync(house, Ct));
    }

    /// <summary>
    /// A request names the turn the clock is in: one for a turn gone by, or one still to come, is refused and moves nothing. The quote
    /// written with a bet is the one its own turn was published at, not the running turn's.
    /// </summary>
    [Fact]
    public async Task A_request_is_taken_only_on_the_turn_the_clock_is_in()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        await world.MoveToAsync(round.Id, LongTuWorld.Turn(1), Ct);
        var early = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 1_000), Ct);
        var late = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 2, BetSide.Blue, 1_000), Ct);

        Assert.Equal(LongTuBetVerdict.Refused, early.Verdict);
        Assert.Equal(BetRefusal.BettingClosed, early.Refusal);
        Assert.Equal(LongTuBetVerdict.Refused, late.Verdict);
        Assert.Equal(BetRefusal.BettingClosed, late.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowHoldsAsync(round.Id, Ct));

        var (side, quote) = await world.OpenCellAsync(round.Id, 1);
        var taken = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 1, side, 1_000), Ct);

        Assert.Equal(LongTuBetVerdict.Taken, taken.Verdict);
        Assert.Equal(quote, taken.Bet!.OddsHundredths);
        Assert.Equal(1_000L, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A cell the round closed (quote 0 — its side cannot win, the price would be ×1.00 or less, or over the cap) takes nothing: the
    /// client already drops the tap on it, so only a hand-made frame reaches here, and it is refused with the cell named.
    /// </summary>
    [Fact]
    public async Task A_cell_the_round_closed_takes_no_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);

        // Rounds are dealt until one closes a cell: a quarter of the third turns have one (contract §2).
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            for (var turn = RoundRules.Turns - 1; turn >= 1; turn--)
            {
                foreach (var side in new[] { BetSide.Blue, BetSide.Red })
                {
                    if (await world.QuoteAsync(round.Id, turn, side) != Odds.Closed)
                    {
                        continue;
                    }

                    await world.MoveToAsync(round.Id, LongTuWorld.Turn(turn), Ct);
                    var refused = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, turn, side, 1_000), Ct);

                    Assert.Equal(LongTuBetVerdict.Refused, refused.Verdict);
                    Assert.Equal(BetRefusal.CellClosed, refused.Refusal);
                    Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
                    Assert.Equal(0, await world.EscrowHoldsAsync(round.Id, Ct));
                    return;
                }
            }

            await world.CloseAndSettleAsync(lease, round.Id, Ct);
            await world.PastEndAsync(round.Id, Ct);
        }

        Assert.Fail("Sixty rounds and not one closed cell: the pricing closes about a quarter of the last turns.");
    }

    /// <summary>
    /// A request whose outcome was not known is sent again under the SAME id: the ledger has it, nothing is applied twice, and the bet it
    /// took is answered. A second first attempt under the same id answers the same.
    /// </summary>
    [Fact]
    public async Task A_request_sent_again_under_its_own_id_is_never_taken_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.MoveToAsync(round.Id, LongTuWorld.Turn(0), Ct);
        var request = LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 5_000);

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAgainAsync(request, Ct);
        var third = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(LongTuBetVerdict.Taken, first.Verdict);
        Assert.Equal(LongTuBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(LongTuBetVerdict.AlreadyTaken, third.Verdict);
        Assert.Equal(first.Bet!.Id, again.Bet!.Id);
        Assert.Equal(first.Bet.Id, third.Bet!.Id);
        Assert.Equal(5_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(Funds - 5_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.PositionAsync(round.Id, player));
    }

    /// <summary>
    /// A player cannot stake what they do not hold; a stake that is not whole chips, or larger than a cell takes at all, is a frame
    /// nobody's client sent; and the cell's limit holds across the bets a player already has on it.
    /// </summary>
    [Fact]
    public async Task A_request_over_the_balance_the_chip_or_the_cells_limit_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(2_000, Ct);
        await world.MoveToAsync(round.Id, LongTuWorld.Turn(0), Ct);

        var poor = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 2_500), Ct);
        var huge = await world.Store.PlaceBetAsync(
            LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, BetAdmission.MostPerCell + 500), Ct);
        var crooked = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 700), Ct);
        var small = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 300), Ct);

        Assert.Equal(BetRefusal.InsufficientFunds, poor.Refusal);
        Assert.Equal(2_000, poor.Balance);
        Assert.Equal(BetRefusal.Malformed, huge.Refusal);
        Assert.Equal(BetRefusal.Malformed, crooked.Refusal);
        Assert.Equal(BetRefusal.BelowMinimum, small.Refusal);
        Assert.Equal(2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowHoldsAsync(round.Id, Ct));

        // The limit is of the CELL, not of one request: a player who has filled it is refused one chip more.
        var rich = await world.Players.PlayerAsync(BetAdmission.MostPerCell + 500, Ct);
        await world.TakeAsync(round.Id, rich, 0, BetSide.Blue, BetAdmission.MostPerCell, Ct);
        var over = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, rich, 0, BetSide.Blue, 500), Ct);

        Assert.Equal(BetRefusal.OverLimit, over.Refusal);
        Assert.Equal(BetAdmission.MostPerCell, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// 🔴 The admin's set result is laid on the FOURTH card of each side and marked as the admin's; the three a side already face up are
    /// kept, so the quotes the turns were bet at still price the board. An outcome three cards a side put out of reach is not laid: the
    /// order waits for a round it fits, and its miss is counted (contract §8.3).
    /// </summary>
    [Fact]
    public async Task The_admins_set_result_is_laid_on_the_last_cards_or_waits_for_a_round_it_fits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct, LongTuWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var (blue, red) = await world.CommitmentAsync(round.Id);
        var reachable = Lever.Reachable(Deal.Of(blue, red));
        var wanted = reachable[0];
        var overrideId = await world.SetResultAsync(wanted);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(wanted, close.Result);
        Assert.Equal(ResultSource.AdminSet, close.Source);
        Assert.Equal(blue.Take(3), close.Shown!.Blue.Take(3));
        Assert.Equal(red.Take(3), close.Shown.Red.Take(3));
        Assert.Equal((0, (short)2), await world.OverrideAsync(overrideId));

        // One the round cannot reach: nothing is laid, the order stays pending and the miss is counted.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.PastEndAsync(round.Id, Ct);
        var next = await world.OpenAsync(lease, Ct);
        var (nextBlue, nextRed) = await world.CommitmentAsync(next.Id);
        var outOfReach = Enum.GetValues<RoundOutcome>().Except(Lever.Reachable(Deal.Of(nextBlue, nextRed))).ToList();
        if (outOfReach.Count == 0)
        {
            return;
        }

        var missing = await world.SetResultAsync(outOfReach[0]);
        var missed = await world.CloseAsync(lease, next.Id, Ct);

        Assert.NotEqual(outOfReach[0], missed.Result);
        Assert.Equal(ResultSource.Drawn, missed.Source);
        Assert.Equal((1, (short)1), await world.OverrideAsync(missing));
    }

    /// <summary>
    /// Auto-lose at 100% ends a round, of the ways its last cards can still make it end, on the one the house pays least for — here a
    /// player on one side alone, so any other outcome pays them nothing.
    /// </summary>
    [Fact]
    public async Task Auto_lose_ends_a_round_the_way_the_house_pays_least_for()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct, LongTuWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.ArmAutoLoseAsync(100, Ct);

        // A round whose last cards can still take the bet side's win away: it is dealt until one can.
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            var (blue, red) = await world.CommitmentAsync(round.Id);
            var reachable = Lever.Reachable(Deal.Of(blue, red));
            var (side, _) = await world.OpenCellAsync(round.Id, 0);
            var backed = side == BetSide.Blue ? RoundOutcome.Blue : RoundOutcome.Red;
            if (!reachable.Contains(backed) || reachable.Count == 1)
            {
                await world.CloseAndSettleAsync(lease, round.Id, Ct);
                await world.PastEndAsync(round.Id, Ct);
                continue;
            }

            await world.TakeAsync(round.Id, player, 0, side, 10_000, Ct);
            var close = await world.CloseAsync(lease, round.Id, Ct);
            await world.SettleAsync(lease, round.Id, Ct);

            Assert.Equal(ResultSource.AutoLose, close.Source);
            Assert.NotEqual(backed, close.Result);
            Assert.Equal(Funds - 10_000, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(0, await world.ReturnedAsync(round.Id, player));
            return;
        }

        Assert.Fail("Forty rounds and not one whose last cards could take a side's win away.");
    }

    /// <summary>A frozen round gives every stake back, and the house is left where it was.</summary>
    [Fact]
    public async Task A_voided_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        var houseBefore = await world.BalanceAsync(house, Ct);
        await world.TakeAsync(round.Id, player, 0, BetSide.Blue, 3_000, Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(houseBefore, await world.BalanceAsync(house, Ct));
        Assert.Equal(-1, await world.ReturnedAsync(round.Id, player));
    }

    /// <summary>
    /// A close takes no bet with it: a request in flight holds the round FOR SHARE, so the close waits for it, and every request after
    /// finds the round closed. Whatever the order, the escrow holds exactly what the round pays out of.
    /// </summary>
    [Fact]
    public async Task A_close_waits_for_the_requests_in_flight_and_takes_none_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.MoveToAsync(round.Id, LongTuWorld.Turn(0), Ct);

        var taking = world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 1_000), Ct);
        var closing = Task.Run(
            async () =>
            {
                await world.MoveToAsync(round.Id, LongTuWorld.PastClose, Ct);
                return await world.Store.CloseAsync(lease, round.Id, Ct);
            },
            Ct);

        var outcome = await taking;
        var close = await closing;

        Assert.True(close.Closed);
        var staked = outcome.Verdict == LongTuBetVerdict.Taken ? 1_000L : 0L;
        Assert.Equal(staked, await world.EscrowHoldsAsync(round.Id, Ct));
        Assert.Equal(staked, await world.PositionAsync(round.Id, player));

        var after = await world.Store.PlaceBetAsync(LongTuWorld.Request(round.Id, player, 0, BetSide.Blue, 1_000), Ct);

        Assert.Equal(BetRefusal.BettingClosed, after.Refusal);
        Assert.Equal(staked, await world.EscrowHoldsAsync(round.Id, Ct));
    }

    /// <summary>
    /// The escrow is the brake: a round whose escrow does not hold what its bets say is never settled, and nothing of it moves
    /// (CLAUDE.md rule 16). A coin is taken out of the escrow as the owner to prove it.
    /// </summary>
    [Fact]
    public async Task A_round_whose_escrow_does_not_hold_its_stakes_settles_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, 0, BetSide.Blue, 2_000, Ct);
        await world.CloseAsync(lease, round.Id, Ct);
        await world.MoveToAsync(round.Id, LongTuWorld.PastSettle, Ct);
        await using (var theft = db.Admin.CreateCommand(
            $"UPDATE ledger.account SET balance = balance - 500 WHERE kind = {(short)AccountKind.LongTuRoundEscrow} AND owner_id = {round.Id}"))
        {
            Assert.Equal(1, await theft.ExecuteNonQueryAsync(Ct));
        }

        await Assert.ThrowsAsync<LongTuEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(LongTuRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(-1, await world.ReturnedAsync(round.Id, player));
    }

    /// <summary>A round whose close nobody was there for is refunded, never played late (<see cref="ILongTuRoundStore.FreezeMissedCloseAsync"/>).</summary>
    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync("host-a", Ct);
        var round = await world.OpenAsync(first, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, 0, BetSide.Blue, 1_500, Ct);

        // The driver goes; the round's close comes and goes; another host takes the lease only after it.
        await world.MoveToAsync(round.Id, LongTuWorld.PastClose, Ct);
        await world.ExpireLeaseAsync(Ct);
        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False((await world.Store.CloseAsync(second, round.Id, Ct)).Closed);
        Assert.True(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(second, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(LongTuRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>What the table holds, and what each player holds on each of the six cells: the narrator's figures.</summary>
    [Fact]
    public async Task The_table_and_a_players_holding_count_every_cell()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var one = await world.Players.PlayerAsync(Funds, Ct);
        var two = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, one, 0, BetSide.Blue, 1_000, Ct);
        await world.TakeAsync(round.Id, one, 0, BetSide.Blue, 500, Ct);
        await world.TakeAsync(round.Id, two, 0, BetSide.Red, 2_000, Ct);

        var table = await world.Store.ReadTableAsync(round.Id, Ct);
        var holding = await world.Store.ReadHoldingAsync(round.Id, one.Id, Ct);
        var holdings = await world.Store.ReadHoldingsAsync(round.Id, Ct);

        Assert.Equal(1_500, table.On(0, BetSide.Blue));
        Assert.Equal(2_000, table.On(0, BetSide.Red));
        Assert.Equal(0, table.On(1, BetSide.Blue));
        Assert.Equal(2, table.Players);
        Assert.Equal(1_500, holding[CellIndex.Of(0, BetSide.Blue)]);
        Assert.Equal(0, holding[CellIndex.Of(0, BetSide.Red)]);
        Assert.Equal(2_000, holdings[two.Id][CellIndex.Of(0, BetSide.Red)]);
    }

    /// <summary>The road reads the settled rounds newest first, each side's cards as the scores the client's roadmap draws.</summary>
    [Fact]
    public async Task The_road_reads_the_settled_rounds_as_scores()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LongTuWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var seen = new List<(long Counter, RoundOutcome Result, int Blue)>();
        for (var played = 0; played < 3; played++)
        {
            var round = await world.OpenAsync(lease, Ct);
            var close = await world.CloseAndSettleAsync(lease, round.Id, Ct);
            await world.PastEndAsync(round.Id, Ct);
            seen.Add((round.Counter, close.Result!.Value, Deck.ScoreOf(close.Shown!.Blue)));
        }

        var road = await world.Store.ReadPaidRoundsAsync(2, Ct);

        Assert.Equal(2, road.Count);
        Assert.Equal(seen[^1].Counter, road[0].Counter);
        Assert.Equal(seen[^1].Result, road[0].Result);
        Assert.Equal(seen[^1].Blue, road[0].BlueScores.Sum());
        Assert.Equal(4, road[0].RedScores.Count);
        Assert.Equal(seen[^2].Counter, road[1].Counter);
    }
}
