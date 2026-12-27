using Games.RongHo;
using Npgsql;
using Platform.Infrastructure.Games.RongHo;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// Rồng Hổ's rounds in the database (docs/THIET-KE-RONG-HO.md §4-5): the cards at the open, bets naming a gate's total
/// taken whole and never twice, the close (and auto-lose in it), a settlement against the house to the coin — a tie's refunds included —,
/// voids, and the escrow brake; on real PostgreSQL, through the runtime role, every money result read back from the ledger.
/// Expected amounts are worked out by hand from the paytable (Dragon/Tiger 2x, tie 10x, colour gates 4x, a tie refunds every
/// other gate), never by the code under test.
/// </summary>
public sealed class RongHoRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    // The Dragon's black king against the Tiger's nine of hearts: Dragon and Dragon-black win.
    private static readonly Coup DragonOnABlackKing = RongHoWorld.Deal("ks", "9h");

    // Sevens: a tie.
    private static readonly Coup Sevens = RongHoWorld.Deal("7s", "7h");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Opening ----

    [Fact]
    public async Task A_round_opens_with_its_cards_gems_and_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, DragonOnABlackKing, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(RongHoRoundStatus.Open, round.Status);
        Assert.Equal(DragonOnABlackKing, round.Coup);
        Assert.Equal(RongHoWorld.Gems, round.Gems);
        Assert.Equal(TimeSpan.FromSeconds(33), round.Times.Ends - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, RongHoWorld.Schedule, RongHoWorld.MinimumStake, Sevens, RongHoWorld.Gems, commitment: null, Ct));
    }

    [Fact]
    public async Task A_closed_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new Platform.Infrastructure.Games.GameSwitchStore(db.App).SetAsync(RongHoWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, RongHoWorld.Schedule, RongHoWorld.MinimumStake, Sevens, RongHoWorld.Gems, commitment: null, Ct));
    }

    // ---- Settlement ----

    [Fact]
    public async Task A_dragon_round_pays_the_dragon_and_its_colour_and_balances_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var p3 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000), (Gate.DragonBlack, 2_000)),
            RongHoWorld.Request(p2, 1, (Gate.Tiger, 50_000)),
            RongHoWorld.Request(p3, 1, (Gate.Tie, 5_000), (Gate.DragonRed, 3_000)));
        Assert.Equal(70_000, await world.EscrowAsync(round.Id, Ct));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 x 2 + 2,000 x 4 = 28,000 back of 12,000. p2, p3: nothing back.
        Assert.Equal(116_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(50_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(92_000, await world.BalanceAsync(p3.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house + 42_000, await world.HouseCapitalAsync());
        Assert.Equal(28_000, await db.ScalarAsync<long>($"SELECT returned FROM game.rongho_round_player WHERE round_id = {round.Id} AND player_id = {p1.Id}"));
        Assert.Equal(RongHoRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_tie_pays_the_tie_tenfold_and_hands_every_other_gate_its_stake_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Sevens, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        await world.BetAsync(
            round.Id,
            Ct,
            RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000), (Gate.Tie, 1_000)),
            RongHoWorld.Request(p2, 1, (Gate.TigerRed, 4_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // p1: 10,000 back (refund) + 1,000 x 10 = 20,000 of 11,000. p2: 4,000 back (refund). The house pays 9,000.
        Assert.Equal(109_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(house - 9_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // A settlement sent again meets its own key: the ledger answers "already applied" (the resend contract, CLAUDE.md
        // §3.3) and nothing moves. A void of a settled round is no transition at all.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 12 AND reference_id = {round.Id} AND kind = 21"));
    }

    [Fact]
    public async Task A_round_settles_only_at_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        // Betting time: no close, no settlement.
        Assert.False(await world.Store.CloseAsync(lease, round.Id, Ct));
        // Past the close (21 s in) but before the settlement (31 s in): it closes, it does not settle.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- Bets ----

    [Fact]
    public async Task A_request_sent_again_is_taken_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var first = RongHoWorld.Request(p1, 7, (Gate.Tiger, 5_000));
        var taken = await world.BetAsync(round.Id, Ct, first);
        Assert.Equal(RongHoBetFate.Taken, taken.Answers[first.RequestId].Fate);

        // The same (round, player, idx) in another batch: already in the round, nothing taken again.
        var again = first with { RequestId = Guid.NewGuid() };
        var resent = await world.BetAsync(round.Id, Ct, again);
        Assert.Equal(RongHoBetFate.AlreadyTaken, resent.Answers[again.RequestId].Fate);

        // The very same batch, key and all: the ledger applied it once; its answers are read back.
        var batch = RongHoWorld.Batch(round.Id, RongHoWorld.Request(p1, 8, (Gate.Tie, 1_000)));
        var once = await world.Store.PostBetBatchAsync(batch, GateLimits.Default, Ct);
        var twice = await world.Store.PostBetBatchAsync(batch, GateLimits.Default, Ct);
        Assert.Equal(RongHoBetFate.Taken, once.Answers[batch.Requests[0].RequestId].Fate);
        Assert.Equal(RongHoBetFate.Taken, twice.Answers[batch.Requests[0].RequestId].Fate);

        Assert.Equal(94_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(6_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(new Dictionary<int, long> { [(int)Gate.Tiger] = 5_000, [(int)Gate.Tie] = 1_000 }, await world.Store.ReadGateTotalsAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_bet_after_the_close_time_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);

        var late = RongHoWorld.Request(p1, 1, (Gate.Dragon, 5_000));
        var answer = (await world.BetAsync(round.Id, Ct, late)).Answers[late.RequestId];

        Assert.Equal(RongHoBetFate.Refused, answer.Fate);
        Assert.Equal(BetRefusal.BettingClosed, answer.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.rongho_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task Parallel_batches_of_two_players_all_land_once_and_the_round_still_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        var house = await world.HouseCapitalAsync();

        // Ten batches each, sent at once; each batch one request naming the gate's total after one more 1,000 chip. In
        // whatever order they land, each takes what its total is above what the round holds: 10,000 a player in all.
        await Task.WhenAll(Enumerable.Range(1, 10).SelectMany(i => new[]
        {
            world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, i, (Gate.Tiger, i * 1_000))),
            world.BetAsync(round.Id, Ct, RongHoWorld.Request(p2, i, (Gate.DragonBlack, i * 1_000))),
        }));

        Assert.Equal(20_000, await world.EscrowAsync(round.Id, Ct));
        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        // The Dragon wins on black: p2's 10,000 come back 4x, p1's are lost.
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(130_000, await world.BalanceAsync(p2.Main, Ct));
        Assert.Equal(house - 20_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A request names the gate's TOTAL: four taps of a 1,000,000 chip on Rồng are four requests naming 1, 2, 3 then
    /// 4 million, and the round holds 4,000,000 — not the 10,000,000 an additive reading would have taken.
    /// </summary>
    [Fact]
    public async Task Requests_naming_a_gates_growing_total_take_only_what_each_adds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(10_000_000, Ct);

        foreach (var index in Enumerable.Range(1, 4))
        {
            var request = RongHoWorld.Request(p1, index, (Gate.Dragon, index * 1_000_000L));
            var answer = (await world.BetAsync(round.Id, Ct, request)).Answers[request.RequestId];
            Assert.Equal((RongHoBetFate.Taken, index * 1_000_000L), (answer.Fate, answer.Stakes[(int)Gate.Dragon]));
        }

        Assert.Equal(6_000_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(4_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(4_000_000L, (await world.Store.ReadGateTotalsAsync(round.Id, Ct))[(int)Gate.Dragon]);
        Assert.Equal(
            [1_000_000L, 1_000_000, 1_000_000, 1_000_000],
            (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => b.Amount));
    }

    /// <summary>
    /// A request under a number the round already holds: a RESEND when every total it names is held — the client resends a
    /// lot it has no answer for — and another request (another tab, numbering on its own) when it asks for more, refused
    /// without taking a coin.
    /// </summary>
    [Fact]
    public async Task A_number_the_round_holds_is_a_resend_when_its_totals_are_held_and_another_request_when_it_asks_more()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var first = RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000));
        Assert.Equal(RongHoBetFate.Taken, (await world.BetAsync(round.Id, Ct, first)).Answers[first.RequestId].Fate);

        // Word for word the same request, a new request id: the round holds its total.
        var resent = first with { RequestId = Guid.NewGuid() };
        var again = (await world.BetAsync(round.Id, Ct, resent)).Answers[resent.RequestId];

        // The same number asking for more: not that request.
        var more = RongHoWorld.Request(p1, 1, (Gate.Dragon, 15_000));
        var other = (await world.BetAsync(round.Id, Ct, more)).Answers[more.RequestId];

        Assert.Equal((RongHoBetFate.AlreadyTaken, (BetRefusal?)null), (again.Fate, again.Refusal));
        Assert.Equal(10_000L, again.Stakes[(int)Gate.Dragon]);
        Assert.Equal((RongHoBetFate.Refused, BetRefusal.Malformed), (other.Fate, other.Refusal));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        var row = Assert.Single(await world.Store.ReadRoundBetsAsync(round.Id, Ct));
        Assert.Equal(((int)Gate.Dragon, 10_000L), (row.GateId, row.Amount));
    }

    /// <summary>
    /// Two requests of one socket that cross on the way: the later total lands first and takes it all, and the earlier one,
    /// naming less than the round then holds, takes nothing — a position never shrinks.
    /// </summary>
    [Fact]
    public async Task A_request_that_arrives_after_a_larger_total_takes_nothing_and_shrinks_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var second = RongHoWorld.Request(p1, 2, (Gate.Dragon, 20_000));
        var late = RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000));
        var twenty = (await world.BetAsync(round.Id, Ct, second)).Answers[second.RequestId];
        var ten = (await world.BetAsync(round.Id, Ct, late)).Answers[late.RequestId];

        Assert.Equal(RongHoBetFate.Taken, twenty.Fate);
        // Accepted with nothing to take: answered already taken, with what the round holds.
        Assert.Equal((RongHoBetFate.AlreadyTaken, (BetRefusal?)null), (ten.Fate, ten.Refusal));
        Assert.Equal(20_000L, ten.Stakes[(int)Gate.Dragon]);
        Assert.Equal(80_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(20_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(20_000L, Assert.Single(await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Amount);
    }

    /// <summary>
    /// Two sockets of one player bet at the same instant, each numbering its requests on its own: the ledger serialises them
    /// on the player's main account, the first takes its totals, and the second — its number already in the round, asking
    /// for a gate the round does not hold — is refused whole. Neither can spend the other's chips.
    /// </summary>
    [Fact]
    public async Task Two_sockets_of_one_player_numbering_on_their_own_collide_and_only_one_number_one_is_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);

        var tab = RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)) with { Socket = Guid.NewGuid() };
        var phone = RongHoWorld.Request(p1, 1, (Gate.Tiger, 4_000)) with { Socket = Guid.NewGuid() };
        var outcomes = await Task.WhenAll(
            world.BetAsync(round.Id, Ct, tab),
            world.BetAsync(round.Id, Ct, phone));

        var fates = new[] { outcomes[0].Answers[tab.RequestId], outcomes[1].Answers[phone.RequestId] };
        var took = Assert.Single(fates, a => a.Fate == RongHoBetFate.Taken);
        var refused = Assert.Single(fates, a => a.Fate == RongHoBetFate.Refused);
        Assert.Equal(BetRefusal.Malformed, refused.Refusal);

        var stake = Assert.Single(await world.Store.ReadRoundBetsAsync(round.Id, Ct));
        Assert.Equal(stake.Amount, took.Stakes[stake.GateId]);
        Assert.Equal(Funds - stake.Amount, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(stake.Amount, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// A request built while an earlier one of its socket was unanswered names that one's chips again in its totals: the
    /// earlier one refused, the client took those chips back, so this one is refused with it and takes nothing. Another
    /// socket's number of the same value is not that request.
    /// </summary>
    [Fact]
    public async Task A_request_naming_in_its_remains_one_the_batch_refused_is_refused_and_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        // Another tab numbers on its own: its 1 asks more than the round holds under 1 (refused before the batch is
        // decided), its 3 is below the minimum; what names them, or names what names them, is refused with them.
        var tab = Guid.NewGuid();
        var one = RongHoWorld.Request(p1, 1, (Gate.Dragon, 20_000)) with { Socket = tab };
        var two = RongHoWorld.Request(p1, 2, (Gate.Dragon, 30_000)) with { Socket = tab, Remains = [1] };
        var three = RongHoWorld.Request(p1, 3, (Gate.Tiger, 999)) with { Socket = tab };
        var four = RongHoWorld.Request(p1, 4, (Gate.Tiger, 2_000)) with { Socket = tab, Remains = [3] };
        var five = RongHoWorld.Request(p1, 5, (Gate.Tiger, 3_000)) with { Socket = tab, Remains = [2, 4] };
        var other = RongHoWorld.Request(p1, 6, (Gate.Tiger, 5_000)) with { Socket = Guid.NewGuid(), Remains = [1, 3] };
        var outcome = await world.BetAsync(round.Id, Ct, one, two, three, four, five, other);

        Assert.Equal(
            [
                (RongHoBetFate.Refused, (BetRefusal?)BetRefusal.Malformed),
                (RongHoBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (RongHoBetFate.Refused, BetRefusal.BelowMinimum),
                (RongHoBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (RongHoBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (RongHoBetFate.Taken, null),
            ],
            new[] { one, two, three, four, five, other }.Select(r => (outcome.Answers[r.RequestId].Fate, outcome.Answers[r.RequestId].Refusal)));
        Assert.Equal(85_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(15_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(
            [((int)Gate.Dragon, 10_000L), ((int)Gate.Tiger, 5_000L)],
            (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => (b.GateId, b.Amount)));
    }

    /// <summary>
    /// The per-gate cap (100,000,000) holds the TOTAL, the money already on the gate included: a total of exactly the cap
    /// takes what is left, and one coin more is refused — though it would add only a little.
    /// </summary>
    [Fact]
    public async Task The_gate_cap_holds_the_total_with_the_money_already_on_the_gate_in_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(200_000_000, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 99_000_000)));

        var toTheCap = RongHoWorld.Request(p1, 2, (Gate.Dragon, 100_000_000));
        var overIt = RongHoWorld.Request(p1, 3, (Gate.Dragon, 100_000_001));
        var capped = (await world.BetAsync(round.Id, Ct, toTheCap)).Answers[toTheCap.RequestId];
        var refused = (await world.BetAsync(round.Id, Ct, overIt)).Answers[overIt.RequestId];

        Assert.Equal((RongHoBetFate.Taken, 100_000_000L), (capped.Fate, capped.Stakes[(int)Gate.Dragon]));
        Assert.Equal((RongHoBetFate.Refused, BetRefusal.OverLimit), (refused.Fate, refused.Refusal));
        Assert.Equal(100_000_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(100_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(
            [99_000_000L, 1_000_000L],
            (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => b.Amount));
    }

    // ---- Voids and the brake ----

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, Sevens, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Tie, 3_000), (Gate.Tiger, 2_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RongHoRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        // Tamper: bump the position's stake (owner, triggers off) so the positions no longer match the escrow.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.rongho_round_player SET stake = stake + 1 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<RongHoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RongHoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The escrow holds MORE than the stakes while the bets and the positions agree: only the escrow check sees it — paid out,
    /// the round would leave money in an escrow nobody owns.
    /// </summary>
    [Fact]
    public async Task An_escrow_holding_more_than_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        var p2 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));
        var escrow = await db.Ledger.EnsureAccountAsync(Platform.Core.Ledger.AccountKind.RongHoRoundEscrow, round.Id, Ct);
        await db.Ledger.PostAsync(Platform.Ledger.Tests.Outbox.OutboxTestSupport.Transfer("rongho:escrow:extra", p2.Main, escrow, 100), Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        await Assert.ThrowsAsync<RongHoEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(10_100, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(RongHoRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    // ---- Auto-lose at the close ----

    [Fact]
    public async Task Auto_lose_at_full_strength_deals_the_side_nobody_backed_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000), (Gate.DragonBlack, 5_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(Winner.Tiger, settled.Coup.Winner);
        Assert.Equal(RongHoWorld.Gems, settled.Gems);
        Assert.Equal(85_000, await world.BalanceAsync(p1.Main, Ct));
    }

    [Fact]
    public async Task Auto_lose_off_keeps_the_shoes_deal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(0, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(DragonOnABlackKing, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
    }

    /// <summary>
    /// The dial cannot be read (its grant gone): the close still closes, on the shoe's deal — the lever is undone to its
    /// savepoint, never the round left open past its time (the review of 2026-10-28).
    /// </summary>
    [Fact]
    public async Task A_dial_that_cannot_be_read_closes_the_round_on_the_shoes_deal()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(DragonOnABlackKing, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
    }

    // ---- The admin's set result at the close (V102) ----

    /// <summary>
    /// A pending coup kind beats auto-lose at full strength: the close deals a pair of that kind, the round is settled
    /// against it, and the override is stamped applied to this round — so it forces one round only.
    /// </summary>
    [Fact]
    public async Task A_pending_coup_kind_is_dealt_at_the_close_ahead_of_auto_lose_and_stamped_applied()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        await world.ArmAutoLoseAsync(100, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Tiger, 10_000), (Gate.TigerRed, 5_000)));
        var set = await world.SetResultAsync(CoupKind.TigerRed, null, Ct);

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        var settled = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(CoupKind.TigerRed, settled.Coup.Kind);
        Assert.Equal(RongHoWorld.Gems, settled.Gems);
        // Tiger 1:2 and Tiger red 1:4 both win: 100 000 − 15 000 + 20 000 + 20 000.
        Assert.Equal(125_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(((short)2, (long?)round.Id), await world.OverrideAsync(set, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.rongho_result_override WHERE status = 1"));
    }

    [Fact]
    public async Task Two_named_cards_are_laid_as_they_are_on_a_round_nobody_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var named = RongHoWorld.Deal("7d", "7d");
        var set = await world.SetResultAsync(null, named, Ct);

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(named, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(((short)2, (long?)round.Id), await world.OverrideAsync(set, Ct));
    }

    /// <summary>
    /// A set result is for the round it was set in (V104; the owner, 2026-10-29: "set trong phiên đang chạy"): one left pending
    /// for a round that closed without it is never laid on the next — that round's close cancels it, with the reason, and the
    /// round keeps the shoe's deal.
    /// </summary>
    [Fact]
    public async Task A_set_result_for_another_round_is_never_laid_and_the_close_cancels_it_with_the_reason()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        await world.CloseAndSettleAsync(lease, first.Id, Ct);
        var next = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var stale = await world.SetResultForAsync(first.Id, CoupKind.Tie, null, Ct);

        await world.CloseAndSettleAsync(lease, next.Id, Ct);

        Assert.Equal(DragonOnABlackKing, (await world.Store.ReadRoundAsync(next.Id, Ct))!.Coup);
        Assert.Equal(((short)3, (long?)null), await world.OverrideAsync(stale, Ct));
        Assert.Equal($"Phiên #{first.Gn} đã chốt khi lệnh chưa áp — lệnh bị huỷ, không tác dụng.", await world.OverrideReasonAsync(stale));
    }

    /// <summary>The lab gate: with public sign-up open the close is the plain one, and the override keeps waiting.</summary>
    [Fact]
    public async Task A_set_result_waits_while_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var set = await world.SetResultAsync(CoupKind.Tie, null, Ct);

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(DragonOnABlackKing, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(((short)1, (long?)null), await world.OverrideAsync(set, Ct));
    }

    /// <summary>
    /// The override cannot be read (its grant gone): the round still closes, on the shoe's deal, and the override is left
    /// pending — the lever undone to its savepoint, never the round left open past its time.
    /// </summary>
    [Fact]
    public async Task An_override_that_cannot_be_read_closes_the_round_on_the_shoes_deal_and_stays_pending()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct, RongHoWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var set = await world.SetResultAsync(CoupKind.TigerBlack, null, Ct);
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.rongho_result_override FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000)));

        await world.CloseAndSettleAsync(lease, round.Id, Ct);

        Assert.Equal(DragonOnABlackKing, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Coup);
        Assert.Equal(110_000, await world.BalanceAsync(p1.Main, Ct));
        Assert.Equal(((short)1, (long?)null), await world.OverrideAsync(set, Ct));
    }

    // ---- History ----

    [Fact]
    public async Task The_history_shows_a_round_only_once_its_cards_are_shown_and_its_gates_as_settled()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await RongHoWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DragonOnABlackKing, Ct);
        var p1 = await world.Players.PlayerAsync(Funds, Ct);
        await world.BetAsync(round.Id, Ct, RongHoWorld.Request(p1, 1, (Gate.Dragon, 10_000), (Gate.DragonBlack, 2_000)));

        // While betting the cards are in the row — and must not leave it.
        Assert.Empty(await world.History.ReadLastResultsAsync(10, Ct));
        // Closed but not yet revealed (22 s in: the close at 21 s, the reveal at 23 s): still not.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(20), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.Empty(await world.History.ReadLastResultsAsync(10, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        var shown = Assert.Single(await world.History.ReadLastResultsAsync(10, Ct));
        Assert.Equal(DragonOnABlackKing, shown.Coup);
        var page = await world.History.ReadPlayerHistoryAsync(p1.Id, 0, 6, Ct);
        Assert.Equal(1, page.Total);
        var played = Assert.Single(page.Rounds);
        Assert.Equal(16_000, played.Net);
        Assert.Equal([new RongHoGateResult(1, 10_000, 20_000), new RongHoGateResult(4, 2_000, 8_000)], played.Gates);
        var winner = Assert.Single(await world.History.ReadTopWinnersAsync(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1), 10, Ct));
        Assert.Equal((p1.Id, 16_000L), (winner.PlayerId, winner.Net));
    }
}
