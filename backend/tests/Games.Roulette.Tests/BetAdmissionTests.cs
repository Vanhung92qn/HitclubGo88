namespace Games.Roulette.Tests;

/// <summary>Which requests of a batch are taken, and what each takes: on totals, whole, as Sicbo and Baccarat.</summary>
public sealed class BetAdmissionTests
{
    private const long Player = 7;
    private const long Login = 70;

    private static readonly Dictionary<long, long> Live = new() { [Login] = Player };

    private static BetRequest Request(long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), Login, Player, index, [.. stakes.Select(stake => new BetStake(stake.Gate, stake.Amount))]);

    private static IReadOnlyList<BetDecision> Decide(
        BetRequest[] requests,
        long balance = 1_000_000,
        Dictionary<(long, int), long>? held = null,
        bool open = true) =>
        BetAdmission.Decide(requests, open, 1_000, GateLimits.Approved, Live, held ?? [], new Dictionary<long, long> { [Player] = balance }, []);

    [Fact]
    public void A_request_takes_its_totals_above_what_is_held()
    {
        var decision = Decide([Request(1, (155, 5_000), (1, 2_000))], held: new() { [(Player, 155)] = 3_000 }).Single();
        Assert.True(decision.Accepted);
        Assert.Equal([new BetStake(155, 2_000), new BetStake(1, 2_000)], decision.Taking);
        Assert.Equal(4_000, decision.Taken);
    }

    [Fact]
    public void An_earlier_request_of_the_batch_counts_for_the_next()
    {
        var decisions = Decide([Request(1, (155, 1_000)), Request(2, (155, 3_000))]);
        Assert.Equal(1_000, decisions[0].Taken);
        Assert.Equal(2_000, decisions[1].Taken);
    }

    [Theory]
    [InlineData(38)]
    [InlineData(101)]
    [InlineData(161)]
    public void A_gate_that_does_not_exist_is_malformed(int gate) =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, (gate, 1_000))]).Single().Refusal);

    [Fact]
    public void An_amount_that_is_not_a_whole_number_of_chips_is_malformed() =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, (1, 1_500))]).Single().Refusal);

    [Fact]
    public void A_gate_named_twice_is_malformed() =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, (1, 1_000), (1, 2_000))]).Single().Refusal);

    [Fact]
    public void Each_group_has_its_limit()
    {
        Assert.Equal(50_000_000, GateLimits.Approved.Of(1));
        Assert.Equal(1_000_000_000, GateLimits.Approved.Of(160));
        Assert.True(Decide([Request(1, (1, 50_000_000))], balance: 100_000_000).Single().Accepted);
        Assert.Equal(BetRefusal.OverLimit, Decide([Request(1, (1, 50_001_000))], balance: 100_000_000).Single().Refusal);
        Assert.True(Decide([Request(1, (155, 60_000_000))], balance: 100_000_000).Single().Accepted);
    }

    [Fact]
    public void Below_the_minimum_is_refused() =>
        Assert.Equal(
            BetRefusal.BelowMinimum,
            BetAdmission.Decide([Request(1, (1, 1_000))], true, 5_000, GateLimits.Approved, Live, new Dictionary<(long, int), long>(), new Dictionary<long, long> { [Player] = 10_000 }, []).Single().Refusal);

    [Fact]
    public void Not_enough_in_the_wallet_refuses_the_whole_request()
    {
        var decision = Decide([Request(1, (1, 2_000), (2, 2_000))], balance: 3_000).Single();
        Assert.Equal(BetRefusal.InsufficientFunds, decision.Refusal);
        Assert.Empty(decision.Taking);
    }

    [Fact]
    public void A_closed_round_takes_nothing() =>
        Assert.Equal(BetRefusal.BettingClosed, Decide([Request(1, (1, 1_000))], open: false).Single().Refusal);

    [Fact]
    public void An_ended_login_takes_nothing()
    {
        var request = new BetRequest(Guid.NewGuid(), 999, Player, 1, [new BetStake(1, 1_000)]);
        Assert.Equal(BetRefusal.SessionEnded, Decide([request]).Single().Refusal);
    }

    [Fact]
    public void A_request_naming_a_refused_one_in_its_remains_is_refused()
    {
        var socket = Guid.NewGuid();
        var first = Request(1, (1, 5_000_000)) with { Socket = socket };
        var second = Request(2, (1, 1_000)) with { Socket = socket, Remains = [1] };
        var decisions = Decide([first, second], balance: 1_000_000);
        Assert.Equal(BetRefusal.InsufficientFunds, decisions[0].Refusal);
        Assert.Equal(BetRefusal.NamesARefusedRequest, decisions[1].Refusal);
    }

    [Fact]
    public void A_copy_of_a_request_whose_totals_are_met_takes_nothing_and_after_a_cancel_they_are_not_met()
    {
        var request = Request(1, (1, 2_000));
        // Before a cancel the totals are there: what makes it a resend.
        Assert.True(request.IsMetBy(new Dictionary<(long, int), long> { [(Player, 1)] = 2_000 }));
        // After one nothing is held on the gate: the store refuses this number again instead of taking the money twice.
        Assert.False(request.IsMetBy(new Dictionary<(long, int), long>()));
    }

    [Fact]
    public void A_limit_must_be_whole_millions_and_stay_javascript_safe()
    {
        long[] fine = [1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000, 1_000_000];
        Assert.NotNull(new GateLimits(fine));
        Assert.Throws<ArgumentException>(() => new GateLimits([1_000_000]));
        long[] notMillions = [1_500_000, .. fine[1..]];
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits(notMillions));
    }
}
