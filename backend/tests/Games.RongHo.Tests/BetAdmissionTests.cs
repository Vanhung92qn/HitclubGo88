namespace Games.RongHo.Tests;

/// <summary>Admission of additive Rồng Hổ bets: what a batch takes, decided on what it read under its locks.</summary>
public sealed class BetAdmissionTests
{
    private const long Player = 100;
    private const long Login = 7;
    private const long Min = 1_000;

    private static readonly GateLimits Limits = GateLimits.Default;
    private static readonly IReadOnlyDictionary<long, long> Live = new Dictionary<long, long> { [Login] = Player };
    private static readonly IReadOnlyDictionary<(long, int), long> NothingHeld = new Dictionary<(long, int), long>();

    private static BetRequest Request(params BetStake[] stakes) => new(Guid.NewGuid(), Login, Player, 1, stakes);

    private static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests,
        bool open = true,
        IReadOnlyDictionary<(long, int), long>? held = null,
        long balance = 1_000_000_000) =>
        BetAdmission.Decide(requests, open, Min, Limits, Live, held ?? NothingHeld, new Dictionary<long, long> { [Player] = balance });

    [Fact]
    public void A_plain_bet_is_taken_whole()
    {
        var request = Request(new BetStake((int)Gate.Dragon, 5_000), new BetStake((int)Gate.TigerRed, 2_000));
        var decision = Assert.Single(Decide([request]));

        Assert.True(decision.Accepted);
        Assert.Equal(7_000, decision.Taken);
        Assert.Equal(request.Stakes, decision.Taking);
    }

    [Fact]
    public void Betting_that_is_closed_refuses_everything()
    {
        var decision = Assert.Single(Decide([Request(new BetStake((int)Gate.Tie, 5_000))], open: false));
        Assert.Equal(BetRefusal.BettingClosed, decision.Refusal);
        Assert.Equal(0, decision.Taken);
    }

    [Fact]
    public void A_login_that_is_not_live_or_not_the_bettor_is_refused()
    {
        var notLive = new BetRequest(Guid.NewGuid(), 999, Player, 1, [new BetStake((int)Gate.Tiger, 5_000)]);
        var someoneElse = new BetRequest(Guid.NewGuid(), Login, 200, 1, [new BetStake((int)Gate.Tiger, 5_000)]);

        Assert.Equal(BetRefusal.SessionEnded, Assert.Single(Decide([notLive])).Refusal);
        Assert.Equal(
            BetRefusal.SessionEnded,
            Assert.Single(BetAdmission.Decide([someoneElse], true, Min, Limits, Live, NothingHeld, new Dictionary<long, long> { [200] = 1_000_000 })).Refusal);
    }

    [Fact]
    public void An_amount_below_the_minimum_is_refused()
    {
        Assert.Equal(BetRefusal.BelowMinimum, Assert.Single(Decide([Request(new BetStake((int)Gate.DragonBlack, 999))])).Refusal);
    }

    [Fact]
    public void A_total_over_the_gate_limit_is_refused_counting_what_is_already_held()
    {
        var held = new Dictionary<(long, int), long> { [(Player, (int)Gate.Tie)] = 99_000_000 };
        // 99,000,000 held + 2,000,000 would be 101,000,000, over the 100,000,000 cap.
        Assert.Equal(BetRefusal.OverLimit, Assert.Single(Decide([Request(new BetStake((int)Gate.Tie, 2_000_000))], held: held)).Refusal);
        // 1,000,000 brings it to exactly the cap: taken.
        Assert.True(Assert.Single(Decide([Request(new BetStake((int)Gate.Tie, 1_000_000))], held: held)).Accepted);
    }

    [Fact]
    public void A_bet_the_balance_cannot_cover_is_refused()
    {
        Assert.Equal(BetRefusal.InsufficientFunds, Assert.Single(Decide([Request(new BetStake((int)Gate.TigerBlack, 5_000))], balance: 4_999)).Refusal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(-1)]
    public void A_gate_outside_one_to_seven_is_malformed(int gateId)
    {
        Assert.Equal(BetRefusal.Malformed, Assert.Single(Decide([Request(new BetStake(gateId, 5_000))])).Refusal);
    }

    [Fact]
    public void A_request_with_no_stakes_or_a_repeated_gate_is_malformed()
    {
        Assert.Equal(BetRefusal.Malformed, Assert.Single(Decide([Request()])).Refusal);
        Assert.Equal(
            BetRefusal.Malformed,
            Assert.Single(Decide([Request(new BetStake((int)Gate.Dragon, 5_000), new BetStake((int)Gate.Dragon, 1_000))])).Refusal);
    }

    [Fact]
    public void Two_requests_of_one_player_stack_against_the_gate_limit_and_the_balance()
    {
        // Two 60,000,000 adds on the same gate: the first is taken, the second would bring the gate to 120,000,000, over cap.
        var first = new BetRequest(Guid.NewGuid(), Login, Player, 1, [new BetStake((int)Gate.Dragon, 60_000_000)]);
        var second = new BetRequest(Guid.NewGuid(), Login, Player, 2, [new BetStake((int)Gate.Dragon, 60_000_000)]);

        var decisions = Decide([first, second]);

        Assert.True(decisions[0].Accepted);
        Assert.Equal(BetRefusal.OverLimit, decisions[1].Refusal);
    }

    [Fact]
    public void A_players_balance_is_spent_down_across_the_batch()
    {
        var first = new BetRequest(Guid.NewGuid(), Login, Player, 1, [new BetStake((int)Gate.Dragon, 6_000)]);
        var second = new BetRequest(Guid.NewGuid(), Login, Player, 2, [new BetStake((int)Gate.Tiger, 6_000)]);

        var decisions = Decide([first, second], balance: 10_000);

        Assert.True(decisions[0].Accepted);
        Assert.Equal(BetRefusal.InsufficientFunds, decisions[1].Refusal);
    }

    [Fact]
    public void A_player_in_the_batch_whose_balance_was_not_read_is_a_caller_bug()
    {
        Assert.Throws<ArgumentException>(() =>
            BetAdmission.Decide([Request(new BetStake((int)Gate.Dragon, 5_000))], true, Min, Limits, Live, NothingHeld, new Dictionary<long, long>()));
    }

    [Fact]
    public void Each_gate_has_its_own_limit_by_id()
    {
        var limits = new GateLimits([1_000, 2_000, 3_000, 4_000, 5_000, 6_000, 7_000]);
        for (var gateId = 1; gateId <= Gates.Count; gateId++)
        {
            Assert.Equal(gateId * 1_000L, limits.Of(gateId));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => limits.Of(0));
        Assert.Throws<ArgumentException>(() => new GateLimits([1_000, 2_000]));
    }

    [Fact]
    public void A_limit_whose_return_would_leave_the_javascript_safe_range_is_refused()
    {
        // The tie gate returns 10x: a cap above (2^53 - 1) / 10 cannot be paid on the wire.
        var tooHigh = Enumerable.Repeat(100_000_000L, Gates.Count).ToArray();
        tooHigh[(int)Gate.Tie - 1] = (9_007_199_254_740_991L / 10) + 1;
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits(tooHigh));
    }
}
