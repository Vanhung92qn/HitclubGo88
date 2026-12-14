using Games.TaiXiu.Md5;

namespace Games.TaiXiu.Tests.Md5;

/// <summary>
/// Which bets of a Tài Xỉu MD5 batch are taken (the lead's approval of the plan, 2026-12-14: C2 caps, C4 a minimum, the fund's reserve
/// symmetric; an all-in above a cap cut to it, the lead's N2 — C3 had it refused), on what the batch's transaction read under its locks.
/// </summary>
public sealed class Md5BetAdmissionTests
{
    private const long Minimum = 1_000;
    private const long LoginA = 101;
    private const long LoginB = 102;
    private const long PlayerA = 1;
    private const long PlayerB = 2;

    private static readonly Md5Limits Caps = new(500_000_000, 1_000_000_000);
    private static readonly Dictionary<long, long> BothLive = new() { [LoginA] = PlayerA, [LoginB] = PlayerB };
    private static readonly Dictionary<long, long> Rich = new() { [PlayerA] = 10_000_000_000, [PlayerB] = 10_000_000_000 };
    private const long BigFund = 100_000_000_000;

    [Fact]
    public void A_winning_bets_reserve_is_what_it_would_take_above_the_stakes_and_is_the_same_on_either_side()
    {
        var tai = Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000_000)]);
        var xiu = Decide([Bet(PlayerA, LoginA, Side.Xiu, 1_000_000)]);

        // ⌊1,000,000 × 1.98⌋ − 1,000,000: what the house adds if the bet wins.
        Assert.Equal(980_000, tai.Reserve);
        Assert.Equal(tai.Reserve, xiu.Reserve);
        Assert.Equal(new Md5Book(1_980_000, 0, 1_000_000), tai.Book);
        Assert.Equal(new Md5Book(0, 1_980_000, 1_000_000), xiu.Book);
    }

    [Fact]
    public void A_bet_on_the_other_side_lowers_the_reserve_and_the_stakes_can_cover_it_all()
    {
        var admission = Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000_000), Bet(PlayerB, LoginB, Side.Xiu, 1_000_000)]);

        // R = 1,980,000 either way, S = 2,000,000: the stakes pay whichever side wins.
        Assert.All(admission.Decisions, d => Assert.True(d.Accepted));
        Assert.Equal(0, admission.Reserve);
    }

    [Fact]
    public void A_bet_the_fund_cannot_cover_is_refused_whatever_its_side_and_the_fund_it_found_decides()
    {
        // 980,000 is what one bet of 1,000,000 needs: one coin short refuses it, on either side.
        foreach (var side in new[] { Side.Tai, Side.Xiu })
        {
            var shortBy1 = Decide([Bet(PlayerA, LoginA, side, 1_000_000)], fund: 979_999);
            var exact = Decide([Bet(PlayerA, LoginA, side, 1_000_000)], fund: 980_000);

            Assert.Equal(BetRefusal.FundExhausted, Assert.Single(shortBy1.Decisions).Refusal);
            Assert.Equal(0, shortBy1.Reserve);
            Assert.True(Assert.Single(exact.Decisions).Accepted);
        }
    }

    [Fact]
    public void The_fund_is_spent_bet_by_bet_in_the_batch_and_a_bet_that_lowers_the_reserve_needs_none()
    {
        // The first takes 980,000 of a fund of 1,000,000; a second on the same side would need 980,000 more and is refused; one on the
        // other side lowers the reserve and is taken; after it the fund has room again.
        var admission = Decide(
            [Bet(PlayerA, LoginA, Side.Tai, 1_000_000), Bet(PlayerA, LoginA, Side.Tai, 1_000_000), Bet(PlayerB, LoginB, Side.Xiu, 1_000_000),
             Bet(PlayerA, LoginA, Side.Tai, 1_000_000)],
            fund: 1_000_000);

        Assert.Equal([null, BetRefusal.FundExhausted, null, null], admission.Decisions.Select(d => d.Refusal));
        // S = 3,000,000, R_tài = 3,960,000: reserve 960,000, out of a fund of 1,000,000 with 40,000 left.
        Assert.Equal(960_000, admission.Reserve);
    }

    [Fact]
    public void The_caps_refuse_a_bet_above_500_million_and_a_player_above_a_billion_in_the_round()
    {
        var aboveBet = Decide([Bet(PlayerA, LoginA, Side.Tai, 500_000_001), Bet(PlayerA, LoginA, Side.Tai, 500_000_000)]);
        var aboveRound = Decide(
            [Bet(PlayerA, LoginA, Side.Tai, 1)],
            staked: new Dictionary<long, long> { [PlayerA] = 1_000_000_000 },
            sides: new Dictionary<long, Side> { [PlayerA] = Side.Tai },
            minimum: 1);
        var inBatch = Decide(
            [Bet(PlayerA, LoginA, Side.Tai, 500_000_000), Bet(PlayerA, LoginA, Side.Tai, 500_000_000), Bet(PlayerA, LoginA, Side.Tai, 1_000)]);

        Assert.Equal([BetRefusal.AboveBetCap, null], aboveBet.Decisions.Select(d => d.Refusal));
        Assert.Equal(BetRefusal.AboveRoundCap, Assert.Single(aboveRound.Decisions).Refusal);
        Assert.Equal([null, null, BetRefusal.AboveRoundCap], inBatch.Decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void An_all_in_stakes_the_balance_it_finds_cut_to_a_bets_cap_never_refused_above_it()
    {
        var balances = new Dictionary<long, long> { [PlayerA] = 7_654_321, [PlayerB] = 600_000_000 };
        var admission = Decide(
            [AllIn(PlayerA, LoginA, Side.Tai, claimed: 1), AllIn(PlayerB, LoginB, Side.Xiu, claimed: 600_000_000)],
            balances: balances);

        var taken = admission.Decisions[0];
        Assert.True(taken.Accepted);
        Assert.Equal(7_654_321, taken.Amount);
        // 600,000,000 is above a bet's cap: the all-in is taken at the cap (the lead's N2, 2026-12-14), not refused.
        Assert.Null(admission.Decisions[1].Refusal);
        Assert.Equal(500_000_000, admission.Decisions[1].Amount);
    }

    [Fact]
    public void An_all_in_near_the_round_cap_stakes_what_the_cap_leaves_and_one_it_leaves_less_than_the_minimum_is_refused_for_the_cap()
    {
        var near = Decide(
            [AllIn(PlayerA, LoginA, Side.Tai, claimed: 10_000_000_000)],
            staked: new Dictionary<long, long> { [PlayerA] = 900_000_000 },
            sides: new Dictionary<long, Side> { [PlayerA] = Side.Tai });
        var full = Decide(
            [AllIn(PlayerA, LoginA, Side.Tai, claimed: 10_000_000_000)],
            staked: new Dictionary<long, long> { [PlayerA] = 999_999_001 },
            sides: new Dictionary<long, Side> { [PlayerA] = Side.Tai });
        // In one batch: the first all-in takes a bet's cap, the second what the round's cap leaves, the third finds nothing left.
        var inBatch = Decide(
            [AllIn(PlayerA, LoginA, Side.Tai, claimed: 1), AllIn(PlayerA, LoginA, Side.Tai, claimed: 1), AllIn(PlayerA, LoginA, Side.Tai, claimed: 1)],
            staked: new Dictionary<long, long> { [PlayerA] = 300_000_000 },
            sides: new Dictionary<long, Side> { [PlayerA] = Side.Tai });

        Assert.Equal(100_000_000, Assert.Single(near.Decisions).Amount);
        Assert.Null(near.Decisions[0].Refusal);
        // 999 left under a cap of a billion, the minimum 1,000: the round cap is why it cannot bet, not its balance.
        Assert.Equal(BetRefusal.AboveRoundCap, Assert.Single(full.Decisions).Refusal);
        Assert.Equal([500_000_000L, 200_000_000L, 0L], inBatch.Decisions.Select(d => d.Amount));
        Assert.Equal([null, null, BetRefusal.AboveRoundCap], inBatch.Decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void An_all_in_cut_to_the_caps_is_still_refused_when_the_fund_cannot_cover_it_and_a_bet_that_is_not_one_above_a_cap_still_is()
    {
        // Cut to 500,000,000 a Tài all-in adds 490,000,000 to the reserve (⌊1.98 × 500,000,000⌋ − 500,000,000): a fund of 489,999,999 cannot.
        var poorFund = Decide([AllIn(PlayerA, LoginA, Side.Tai, claimed: 1)], fund: 489_999_999);
        var enough = Decide([AllIn(PlayerA, LoginA, Side.Tai, claimed: 1)], fund: 490_000_000);
        var notAllIn = Decide([Bet(PlayerA, LoginA, Side.Tai, 500_000_001)]);

        Assert.Equal(BetRefusal.FundExhausted, Assert.Single(poorFund.Decisions).Refusal);
        Assert.Equal(500_000_000, Assert.Single(enough.Decisions).Amount);
        Assert.Equal(BetRefusal.AboveBetCap, Assert.Single(notAllIn.Decisions).Refusal);
    }

    [Fact]
    public void An_all_in_after_a_bet_of_the_same_batch_stakes_what_that_bet_left()
    {
        var balances = new Dictionary<long, long> { [PlayerA] = 10_000 };
        var admission = Decide([Bet(PlayerA, LoginA, Side.Tai, 4_000), AllIn(PlayerA, LoginA, Side.Tai, claimed: 10_000)], balances: balances);

        Assert.Equal([4_000L, 6_000L], admission.Decisions.Select(d => d.Amount));
    }

    [Fact]
    public void An_all_in_of_an_empty_wallet_is_below_the_minimum()
    {
        var admission = Decide([AllIn(PlayerA, LoginA, Side.Tai, claimed: 5_000)], balances: new Dictionary<long, long> { [PlayerA] = 999 });

        Assert.Equal(BetRefusal.BelowMinimum, Assert.Single(admission.Decisions).Refusal);
    }

    [Fact]
    public void The_family_refusals_come_first_in_their_order()
    {
        var closed = Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000)], open: false);
        var foreignLogin = Decide([Bet(PlayerA, LoginB, Side.Tai, 1_000)]);
        var otherSide = Decide([Bet(PlayerA, LoginA, Side.Xiu, 1_000)], sides: new Dictionary<long, Side> { [PlayerA] = Side.Tai });
        var poor = Decide([Bet(PlayerA, LoginA, Side.Tai, 5_000)], balances: new Dictionary<long, long> { [PlayerA] = 4_999 });

        Assert.Equal(BetRefusal.BettingClosed, Assert.Single(closed.Decisions).Refusal);
        Assert.Equal(BetRefusal.SessionEnded, Assert.Single(foreignLogin.Decisions).Refusal);
        Assert.Equal(BetRefusal.OtherSide, Assert.Single(otherSide.Decisions).Refusal);
        Assert.Equal(BetRefusal.InsufficientFunds, Assert.Single(poor.Decisions).Refusal);
    }

    [Fact]
    public void A_refused_bet_claims_no_side_and_spends_nothing()
    {
        // The first is refused for the fund: its side is not claimed, so the player's bet on the other side is taken.
        var admission = Decide([Bet(PlayerA, LoginA, Side.Tai, 2_000_000), Bet(PlayerA, LoginA, Side.Xiu, 1_000)], fund: 1_000);

        Assert.Equal([BetRefusal.FundExhausted, null], admission.Decisions.Select(d => d.Refusal));
        Assert.Equal(new Md5Book(0, 1_980, 1_000), admission.Book);
    }

    [Fact]
    public void A_reserve_that_is_not_the_books_exposure_decides_nothing()
    {
        Assert.Throws<ArgumentException>(() => Md5BetAdmission.Decide(
            [Bet(PlayerA, LoginA, Side.Tai, 1_000)], true, Minimum, Caps, BothLive, new Dictionary<long, Side>(), new Dictionary<long, long>(), Rich,
            new Md5Book(1_980, 0, 1_000), reserve: 979, BigFund));
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_never_taken_for_zero_or_for_enough()
    {
        Assert.Throws<ArgumentException>(() => Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000)], balances: new Dictionary<long, long>()));
    }

    [Fact]
    public void The_caps_are_held_to_their_ranges()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Md5Limits(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Md5Limits(2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Md5Limits(1, 9_007_199_254_740_992));
    }

    private static Md5Admission Decide(
        IReadOnlyList<BetRequest> bets,
        bool open = true,
        long fund = BigFund,
        IReadOnlyDictionary<long, long>? balances = null,
        IReadOnlyDictionary<long, Side>? sides = null,
        IReadOnlyDictionary<long, long>? staked = null,
        long minimum = Minimum) =>
        Md5BetAdmission.Decide(
            bets, open, minimum, Caps, BothLive, sides ?? new Dictionary<long, Side>(), staked ?? new Dictionary<long, long>(), balances ?? Rich,
            default, reserve: 0, fund);

    private static BetRequest Bet(long player, long login, Side side, long amount) => new(Guid.NewGuid(), login, player, side, amount);

    private static BetRequest AllIn(long player, long login, Side side, long claimed) => new(Guid.NewGuid(), login, player, side, claimed, AllIn: true);
}
