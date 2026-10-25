using Platform.Core.Ledger;

namespace Games.XocDia.Tests;

public sealed class BetAdmissionTests
{
    private const long Min = 1000;
    private static readonly IReadOnlyDictionary<(long, int), long> NoneHeld = new Dictionary<(long, int), long>();

    [Fact]
    public void A_valid_increment_is_taken_as_is()
    {
        var request = Req(1, (int)Gate.Even, 5000);
        var decision = Assert.Single(Decide([request], balance: 10_000));

        Assert.True(decision.Accepted);
        Assert.Equal(5000, decision.Taken);
    }

    [Fact]
    public void A_bet_multi_is_taken_whole_and_charges_the_sum()
    {
        var request = Req(1, (int)Gate.Even, 5000, (int)Gate.Odd, 3000, (int)Gate.FourRed, 2000);
        var decision = Assert.Single(Decide([request], balance: 10_000));

        Assert.True(decision.Accepted);
        Assert.Equal(10_000, decision.Taken);
    }

    [Fact]
    public void Betting_closed_is_refused()
    {
        var decision = Assert.Single(Decide([Req(1, (int)Gate.Even, 5000)], balance: 10_000, bettingOpen: false));
        Assert.Equal(BetRefusal.BettingClosed, decision.Refusal);
    }

    [Fact]
    public void A_login_that_is_not_live_is_refused()
    {
        var request = new BetRequest(Guid.NewGuid(), 99, 1, [new BetIncrement((int)Gate.Even, 5000)]);
        var decision = Assert.Single(Decide([request], balance: 10_000)); // only login 1 is live
        Assert.Equal(BetRefusal.SessionEnded, decision.Refusal);
    }

    [Fact]
    public void A_live_login_of_another_player_is_refused()
    {
        // Login 1 is live for player 1, but the request claims player 2.
        var request = new BetRequest(Guid.NewGuid(), 1, 2, [new BetIncrement((int)Gate.Even, 5000)]);
        var live = new Dictionary<long, long> { [1] = 1 };
        var balances = new Dictionary<long, long> { [2] = 10_000 };
        var decision = Assert.Single(BetAdmission.Decide([request], true, Min, live, NoneHeld, balances));
        Assert.Equal(BetRefusal.SessionEnded, decision.Refusal);
    }

    [Theory]
    [InlineData(-1, 5000)]  // gate out of range
    [InlineData(7, 5000)]   // gate out of range
    [InlineData(2, 0)]      // amount not positive
    [InlineData(2, -5)]     // amount not positive
    [InlineData(2, MoneyLimits.MaxAbsoluteAmount + 1)] // amount over the safe range
    public void A_malformed_increment_is_refused(int gateId, long amount)
    {
        var decision = Assert.Single(Decide([Req(1, gateId, amount)], balance: MoneyLimits.MaxAbsoluteAmount));
        Assert.Equal(BetRefusal.Malformed, decision.Refusal);
    }

    [Fact]
    public void A_gate_named_twice_in_one_request_is_malformed()
    {
        var decision = Assert.Single(Decide([Req(1, (int)Gate.Even, 5000, (int)Gate.Even, 3000)], balance: 10_000));
        Assert.Equal(BetRefusal.Malformed, decision.Refusal);
    }

    [Fact]
    public void A_request_with_no_increment_is_malformed()
    {
        var request = new BetRequest(Guid.NewGuid(), 1, 1, []);
        var decision = Assert.Single(Decide([request], balance: 10_000));
        Assert.Equal(BetRefusal.Malformed, decision.Refusal);
    }

    [Fact]
    public void Below_the_room_minimum_is_refused()
    {
        var decision = Assert.Single(Decide([Req(1, (int)Gate.Even, Min - 1)], balance: 10_000));
        Assert.Equal(BetRefusal.BelowMinimum, decision.Refusal);
    }

    [Fact]
    public void Not_enough_in_the_wallet_is_refused()
    {
        var decision = Assert.Single(Decide([Req(1, (int)Gate.Even, 5000)], balance: 4999));
        Assert.Equal(BetRefusal.InsufficientFunds, decision.Refusal);
    }

    [Fact]
    public void A_position_whose_win_would_leave_the_safe_range_is_refused()
    {
        // 6e14 on 4 Đỏ would return 6e14 × 15.84 ≈ 9.5e15, past the JavaScript-safe 9.007e15 — the only ceiling.
        var decision = Assert.Single(Decide([Req(1, (int)Gate.FourRed, 600_000_000_000_000)], balance: MoneyLimits.MaxAbsoluteAmount));
        Assert.Equal(BetRefusal.OverLimit, decision.Refusal);
    }

    [Fact]
    public void A_held_total_counts_toward_the_safe_range_ceiling()
    {
        var held = new Dictionary<(long, int), long> { [(1, (int)Gate.FourRed)] = 500_000_000_000_000 };
        var live = new Dictionary<long, long> { [1] = 1 };
        var balances = new Dictionary<long, long> { [1] = MoneyLimits.MaxAbsoluteAmount };
        // 5e14 already held + 2e14 more = 7e14 on 4 Đỏ → win past the safe range.
        var decision = Assert.Single(BetAdmission.Decide([Req(1, (int)Gate.FourRed, 200_000_000_000_000)], true, Min, live, held, balances));
        Assert.Equal(BetRefusal.OverLimit, decision.Refusal);
    }

    [Fact]
    public void Earlier_requests_count_against_a_players_balance()
    {
        var first = Req(1, (int)Gate.FourRed, 600);
        var second = Req(1, (int)Gate.ThreeRed, 600);
        var decisions = Decide([first, second], balance: 1000, min: 100);

        Assert.True(decisions[0].Accepted);
        Assert.Equal(600, decisions[0].Taken);
        Assert.Equal(BetRefusal.InsufficientFunds, decisions[1].Refusal); // only 400 left
    }

    [Fact]
    public void Increments_accumulate_across_the_batch_for_the_ceiling()
    {
        var first = Req(1, (int)Gate.FourRed, 300_000_000_000_000);
        var second = Req(1, (int)Gate.FourRed, 300_000_000_000_000);
        var decisions = Decide([first, second], balance: MoneyLimits.MaxAbsoluteAmount);

        Assert.True(decisions[0].Accepted); // 3e14 alone wins ~4.75e15, safe
        Assert.Equal(BetRefusal.OverLimit, decisions[1].Refusal); // 6e14 together wins ~9.5e15, not safe
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_a_caller_bug()
    {
        var request = Req(1, (int)Gate.Even, 5000);
        var live = new Dictionary<long, long> { [1] = 1 };
        var balances = new Dictionary<long, long>(); // player 1 missing
        Assert.Throws<ArgumentException>(() => BetAdmission.Decide([request], true, Min, live, NoneHeld, balances));
    }

    private static BetRequest Req(long playerId, params long[] gateThenAmount)
    {
        var increments = new List<BetIncrement>();
        for (var i = 0; i < gateThenAmount.Length; i += 2)
        {
            increments.Add(new BetIncrement((int)gateThenAmount[i], gateThenAmount[i + 1]));
        }

        return new BetRequest(Guid.NewGuid(), playerId, playerId, increments);
    }

    private static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests, long balance, bool bettingOpen = true, long min = Min)
    {
        var live = new Dictionary<long, long> { [1] = 1 };
        var balances = new Dictionary<long, long> { [1] = balance };
        return BetAdmission.Decide(requests, bettingOpen, min, live, NoneHeld, balances);
    }
}
