namespace Games.Xeng.Tests;

/// <summary>Which requests of a batch are taken, and what each takes: on totals, whole — known by the client's command id, as Xeng writes no request number.</summary>
public sealed class BetAdmissionTests
{
    private const long Player = 7;
    private const long Login = 70;

    private static readonly Dictionary<long, long> Live = new() { [Login] = Player };

    private static BetRequest Request(string commandId, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), Login, Player, commandId, [.. stakes.Select(stake => new BetStake(stake.Gate, stake.Amount))]);

    private static IReadOnlyList<BetDecision> Decide(
        BetRequest[] requests,
        long balance = 1_000_000,
        Dictionary<(long, int), long>? held = null,
        bool open = true) =>
        BetAdmission.Decide(requests, open, 1_000, GateLimits.Approved, Live, held ?? [], new Dictionary<long, long> { [Player] = balance });

    [Fact]
    public void A_request_takes_its_totals_above_what_is_held()
    {
        var decision = Decide([Request("a", (5, 5_000), (1, 2_000))], held: new() { [(Player, 5)] = 3_000 }).Single();
        Assert.True(decision.Accepted);
        Assert.Equal([new BetStake(5, 2_000), new BetStake(1, 2_000)], decision.Taking);
        Assert.Equal(4_000, decision.Taken);
    }

    [Fact]
    public void An_earlier_request_of_the_batch_counts_for_the_next()
    {
        var decisions = Decide([Request("a", (5, 1_000)), Request("b", (5, 3_000))]);
        Assert.Equal(1_000, decisions[0].Taken);
        Assert.Equal(2_000, decisions[1].Taken);
    }

    [Fact]
    public void A_request_whose_totals_are_held_takes_nothing_and_is_met()
    {
        var held = new Dictionary<(long, int), long> { [(Player, 5)] = 5_000, [(Player, 1)] = 2_000 };
        var stale = Request("a", (5, 3_000), (1, 2_000));
        var decision = Decide([stale], held: held).Single();
        Assert.True(decision.Accepted);
        Assert.Empty(decision.Taking);
        Assert.True(stale.IsMetBy(held));
        Assert.False(Request("b", (5, 6_000)).IsMetBy(held));
    }

    [Fact]
    public void Tai_and_Xiu_together_are_allowed()
    {
        var decision = Decide([Request("a", (1, 1_000), (2, 1_000))]).Single();
        Assert.True(decision.Accepted);
        Assert.Equal(2_000, decision.Taken);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-1)]
    public void A_gate_that_does_not_exist_is_malformed(int gate) =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request("a", (gate, 1_000))]).Single().Refusal);

    [Fact]
    public void An_amount_that_is_not_a_whole_number_of_chips_is_malformed() =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request("a", (1, 1_500))]).Single().Refusal);

    [Fact]
    public void A_gate_named_twice_is_malformed() =>
        Assert.Equal(BetRefusal.Malformed, Decide([Request("a", (1, 1_000), (1, 2_000))]).Single().Refusal);

    [Theory]
    [InlineData("")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123x")]
    [InlineData("c\u0000x")]   // a NUL: no database text holds it
    [InlineData("c:3=1000")]    // the separators of a batch's record
    [InlineData("c|1")]
    [InlineData("c 1")]
    [InlineData("cà")]
    public void A_request_without_a_usable_command_id_is_malformed(string commandId)
    {
        Assert.False(BetRequest.IsWellFormedCommandId(commandId));
        Assert.Equal(BetRefusal.Malformed, Decide([Request(commandId, (1, 1_000))]).Single().Refusal);
    }

    /// <summary>The client's ids: a UUID without its dashes (game-network.ts:1983-1988); with them, and the tests' own, are kept too.</summary>
    [Theory]
    [InlineData("0f9c2a1e5b7d4c3e8a6b2d1f0e9c8b7a")]
    [InlineData("0f9c2a1e-5b7d-4c3e-8a6b-2d1f0e9c8b7a")]
    [InlineData("c-1")]
    [InlineData("A_b-9")]
    public void The_clients_command_ids_are_well_formed(string commandId)
    {
        Assert.True(BetRequest.IsWellFormedCommandId(commandId));
        Assert.Null(Decide([Request(commandId, (1, 1_000))]).Single().Refusal);
    }

    [Fact]
    public void Each_gate_has_its_limit()
    {
        Assert.True(Decide([Request("a", (1, 200_000_000))], balance: 300_000_000).Single().Accepted);
        Assert.Equal(BetRefusal.OverLimit, Decide([Request("a", (1, 200_001_000))], balance: 300_000_000).Single().Refusal);
        Assert.True(Decide([Request("a", (8, 50_000_000))], balance: 300_000_000).Single().Accepted);
        Assert.Equal(BetRefusal.OverLimit, Decide([Request("a", (8, 50_001_000))], balance: 300_000_000).Single().Refusal);
    }

    [Fact]
    public void Below_the_minimum_is_refused() =>
        Assert.Equal(
            BetRefusal.BelowMinimum,
            BetAdmission.Decide([Request("a", (1, 1_000))], true, 5_000, GateLimits.Approved, Live, new Dictionary<(long, int), long>(), new Dictionary<long, long> { [Player] = 10_000 }).Single().Refusal);

    [Fact]
    public void Not_enough_in_the_wallet_refuses_the_whole_request()
    {
        var decision = Decide([Request("a", (1, 2_000), (2, 2_000))], balance: 3_000).Single();
        Assert.Equal(BetRefusal.InsufficientFunds, decision.Refusal);
        Assert.Empty(decision.Taking);
    }

    [Fact]
    public void A_closed_round_takes_nothing() =>
        Assert.Equal(BetRefusal.BettingClosed, Decide([Request("a", (1, 1_000))], open: false).Single().Refusal);

    [Fact]
    public void Another_players_live_login_is_no_session()
    {
        var request = new BetRequest(Guid.NewGuid(), 71, Player, "a", [new BetStake(1, 1_000)]);
        var live = new Dictionary<long, long> { [71] = 8 };
        Assert.Equal(
            BetRefusal.SessionEnded,
            BetAdmission.Decide([request], true, 1_000, GateLimits.Approved, live, new Dictionary<(long, int), long>(), new Dictionary<long, long> { [Player] = 10_000 }).Single().Refusal);
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_a_bug()
    {
        var request = new BetRequest(Guid.NewGuid(), Login, Player, "a", [new BetStake(1, 1_000)]);
        Assert.Throws<ArgumentException>(() =>
            BetAdmission.Decide([request], true, 1_000, GateLimits.Approved, Live, new Dictionary<(long, int), long>(), new Dictionary<long, long>()));
    }

    [Fact]
    public void A_resend_has_the_same_stakes_in_any_order()
    {
        var first = Request("a", (1, 1_000), (5, 2_000));
        Assert.True(first.HasTheStakesOf([new BetStake(5, 2_000), new BetStake(1, 1_000)]));
        Assert.False(first.HasTheStakesOf([new BetStake(5, 3_000), new BetStake(1, 1_000)]));
    }
}
