namespace Games.Keno.Tests;

/// <summary>Which side bets and which tickets a round takes.</summary>
public sealed class AdmissionTests
{
    private static readonly Dictionary<long, long> Live = new() { [70] = 7 };

    private static BetRequest Request(long index, params BetStake[] stakes) => new(Guid.NewGuid(), 70, 7, index, stakes);

    private static IReadOnlyList<BetDecision> Decide(
        IReadOnlyList<BetRequest> requests,
        Dictionary<(long, int), long>? held = null,
        long balance = 10_000_000,
        bool open = true) =>
        BetAdmission.Decide(requests, open, 1_000, GateLimits.Approved, Live, held ?? new Dictionary<(long, int), long>(), new Dictionary<long, long> { [7] = balance });

    [Fact]
    public void A_request_names_totals_and_takes_what_is_above_what_the_player_holds()
    {
        var decision = Decide([Request(2, new BetStake(1, 5_000), new BetStake(10, 2_000))], new() { [(7, 1)] = 3_000 }).Single();
        Assert.True(decision.Accepted);
        Assert.Equal([new BetStake(1, 2_000), new BetStake(10, 2_000)], decision.Taking);
        Assert.Equal(4_000, decision.Taken);
    }

    [Fact]
    public void A_request_whose_totals_are_already_held_is_a_resend_taking_nothing()
    {
        var request = Request(1, new BetStake(1, 5_000));
        Assert.True(request.IsMetBy(new Dictionary<(long, int), long> { [(7, 1)] = 5_000 }));
        Assert.False(request.IsMetBy(new Dictionary<(long, int), long> { [(7, 1)] = 4_000 }));
        var decision = Decide([request], new() { [(7, 1)] = 5_000 }).Single();
        Assert.True(decision.Accepted);
        Assert.Empty(decision.Taking);
        Assert.True(request.HasTheStakesOf([new BetStake(1, 5_000)]));
    }

    [Fact]
    public void Requests_of_one_batch_count_for_each_other_and_the_wallet_is_never_overdrawn()
    {
        var decisions = Decide([Request(1, new BetStake(1, 6_000)), Request(2, new BetStake(1, 12_000)), Request(3, new BetStake(2, 4_000))], balance: 10_000);
        Assert.Equal([true, false, true], decisions.Select(decision => decision.Accepted));
        Assert.Equal(BetRefusal.InsufficientFunds, decisions[1].Refusal);
        Assert.Equal(6_000 + 4_000, decisions.Sum(decision => decision.Taken));
    }

    [Fact]
    public void A_refused_request_does_not_shut_the_round_whatever_the_remains_named()
    {
        // Keno's remains name every request of the round (GameState3995.ts:218-263): there is no field for them, and nothing refuses by them.
        var decisions = Decide([Request(1, new BetStake(3, 30_000_000)), Request(2, new BetStake(3, 5_000))]);
        Assert.Equal(BetRefusal.OverLimit, decisions[0].Refusal);
        Assert.True(decisions[1].Accepted);
    }

    [Fact]
    public void Each_rule_of_the_round_refuses_a_request_on_its_own()
    {
        Assert.Equal(BetRefusal.BettingClosed, Decide([Request(1, new BetStake(1, 1_000))], open: false).Single().Refusal);
        Assert.Equal(BetRefusal.BelowMinimum, BetAdmission.Decide([Request(1, new BetStake(1, 1_000))], true, 2_000, GateLimits.Approved, Live, new Dictionary<(long, int), long>(), new Dictionary<long, long> { [7] = 10_000 }).Single().Refusal);
        Assert.Equal(BetRefusal.SessionEnded, BetAdmission.Decide([new BetRequest(Guid.NewGuid(), 71, 7, 1, [new BetStake(1, 1_000)])], true, 1_000, GateLimits.Approved, Live, new Dictionary<(long, int), long>(), new Dictionary<long, long> { [7] = 10_000 }).Single().Refusal);
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1)]).Single().Refusal);
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, new BetStake(21, 1_000))]).Single().Refusal);
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, new BetStake(1, 1_500))]).Single().Refusal);
        Assert.Equal(BetRefusal.Malformed, Decide([Request(1, new BetStake(1, 1_000), new BetStake(1, 2_000))]).Single().Refusal);
        Assert.Equal(BetRefusal.OverLimit, Decide([Request(1, new BetStake(3, 21_000_000))], balance: 100_000_000).Single().Refusal);
    }

    [Fact]
    public void The_approved_limits_are_the_owners_and_one_row_has_one()
    {
        Assert.Equal(1_000_000_000, GateLimits.Approved.Of(1));
        Assert.Equal(20_000_000, GateLimits.Approved.Of(3));
        Assert.Equal(GateLimits.Approved.Of(4), GateLimits.Approved.Of(5));
        Assert.Equal(GateLimits.Approved.Of(12), GateLimits.Approved.Of(16));
        Assert.Equal(GateLimits.Approved.Of(13), GateLimits.Approved.Of(15));
        Assert.Equal(10_000_000, GateLimits.Approved.Tickets);
        Assert.Throws<ArgumentException>(() => new GateLimits([1_000], 10_000_000));
    }

    private static TicketOrder Order(params TicketLine[] lines) => new(Guid.NewGuid(), 70, 7, lines);

    private static TicketLine Line(int index, int[] numbers, long amount = 10_000, bool save = false) => new(index, numbers, amount, save);

    private static TicketDecision Buy(TicketOrder order, IReadOnlyList<HeldTicket>? held = null, long balance = 10_000_000, bool open = true, bool login = true) =>
        TicketAdmission.Decide(order, open, login, held ?? [], balance, GateLimits.Approved);

    [Fact]
    public void An_order_buys_its_tickets_with_their_numbers_rising()
    {
        var decision = Buy(Order(Line(1, [9, 3, 27]), Line(2, [40, 1, 2, 3, 4, 5], 20_000, save: true)));
        Assert.Equal(TicketVerdict.Buy, decision.Verdict);
        Assert.Equal([3, 9, 27], decision.Buying[0].Numbers);
        Assert.Equal([1, 2, 3, 4, 5, 40], decision.Buying[1].Numbers);
        Assert.True(decision.Buying[1].Save);
        Assert.Equal(30_000, decision.Cost);
    }

    [Fact]
    public void An_order_bought_before_is_a_resend_and_one_that_differs_is_refused()
    {
        HeldTicket[] held = [new(1, [3, 9, 27], 10_000), new(2, [1, 2], 10_000)];
        Assert.Equal(TicketVerdict.Replay, Buy(Order(Line(1, [27, 9, 3])), held).Verdict);
        Assert.Equal(TicketVerdict.Replay, Buy(Order(Line(1, [3, 9, 27]), Line(2, [1, 2])), held, open: false).Verdict);
        Assert.Equal(TicketRefusal.TicketTaken, Buy(Order(Line(1, [3, 9, 28])), held).Refusal);
        Assert.Equal(TicketRefusal.TicketTaken, Buy(Order(Line(1, [3, 9, 27], 20_000)), held).Refusal);
        Assert.Equal(TicketRefusal.TicketTaken, Buy(Order(Line(1, [3, 9, 27]), Line(3, [5, 6])), held).Refusal);
    }

    [Fact]
    public void A_ticket_that_is_not_one_refuses_the_whole_order()
    {
        Assert.Equal(TicketRefusal.Malformed, Buy(Order()).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(0, [1, 2]))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [1]))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [1, 2, 3, 4, 5, 6, 7, 8, 9]))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [1, 1]))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [0, 41]))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [1, 2], 10_500))).Refusal);
        Assert.Equal(TicketRefusal.Malformed, Buy(Order(Line(1, [1, 2]), Line(1, [3, 4]))).Refusal);
    }

    [Fact]
    public void Each_rule_of_the_round_refuses_an_order_on_its_own()
    {
        Assert.Equal(TicketRefusal.BettingClosed, Buy(Order(Line(1, [1, 2])), open: false).Refusal);
        Assert.Equal(TicketRefusal.SessionEnded, Buy(Order(Line(1, [1, 2])), login: false).Refusal);
        Assert.Equal(TicketRefusal.BelowMinimum, Buy(Order(Line(1, [1, 2], 9_000))).Refusal);
        Assert.Equal(TicketRefusal.InsufficientFunds, Buy(Order(Line(1, [1, 2], 20_000)), balance: 19_000).Refusal);
        Assert.Equal(TicketVerdict.Buy, Buy(Order(Line(1, [1, 2], 20_000)), balance: 20_000).Verdict);
    }

    [Fact]
    public void A_player_holds_at_most_a_hundred_tickets_in_a_round()
    {
        var held = Enumerable.Range(1, 99).Select(index => new HeldTicket(index, [1, 2], 10_000)).ToList();
        Assert.Equal(TicketVerdict.Buy, Buy(Order(Line(100, [3, 4])), held).Verdict);
        Assert.Equal(TicketRefusal.TooManyTickets, Buy(Order(Line(100, [3, 4]), Line(101, [5, 6])), held).Refusal);
    }

    [Fact]
    public void The_limit_counts_every_ticket_of_one_set_of_numbers_as_the_client_does()
    {
        HeldTicket[] held = [new(1, [1, 2, 3], 6_000_000)];
        Assert.Equal(TicketRefusal.OverLimit, Buy(Order(Line(2, [3, 2, 1], 5_000_000)), held, 100_000_000).Refusal);
        Assert.Equal(TicketVerdict.Buy, Buy(Order(Line(2, [3, 2, 1], 4_000_000)), held, 100_000_000).Verdict);
        Assert.Equal(TicketVerdict.Buy, Buy(Order(Line(2, [1, 2, 4], 9_000_000)), held, 100_000_000).Verdict);
        Assert.Equal(TicketRefusal.OverLimit, Buy(Order(Line(2, [1, 2, 4], 6_000_000), Line(3, [4, 1, 2], 5_000_000)), [], 100_000_000).Refusal);
    }
}
