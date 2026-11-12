using Platform.Core.Live;

namespace Platform.Core.Tests.Live;

/// <summary>
/// Live bet admission (docs/THIET-KE-LIVE.md §5.4), purely: a request is taken whole or refused whole, in order, each against the
/// totals and the balance the ones before it left; every refusal names its reason. The fake game's limits: least 1 000, a unit of
/// 1 000, 1 000 000 on a gate, 1 500 000 on the round; A and B exclusive.
/// </summary>
public sealed class LiveBetAdmissionTests
{
    private const long Login = 70;
    private const long Player = 7;

    private static readonly Dictionary<long, long> LiveLogins = new() { [Login] = Player, [80] = 8 };

    [Fact]
    public void Requests_are_taken_in_order_against_the_balance_the_ones_before_them_left()
    {
        // 25 000 in the wallet: 10 000, then 10 000 on another gate, then 10 000 that no longer fits.
        var decisions = Decide(
            [Request(FakeLiveRules.A, 10_000), Request(FakeLiveRules.Tie, 10_000), Request(FakeLiveRules.A, 10_000)],
            balance: 25_000);

        Assert.Equal([null, null, LiveBetRefusal.InsufficientFunds], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_request_of_several_gates_is_taken_whole_or_refused_whole()
    {
        // The rebet names A and Tie; the Tie line is over its gate's most: nothing of the request is taken, the next one is decided on
        // the untouched totals.
        var rebet = new LiveBetRequest(Guid.NewGuid(), Login, Player, [new(FakeLiveRules.A, 1_000), new(FakeLiveRules.Tie, 1_000_000)]);
        var decisions = Decide(
            [rebet, Request(FakeLiveRules.A, 1_000)],
            balance: 10_000_000,
            held: new() { [(Player, FakeLiveRules.Tie)] = 1_000 });

        Assert.Equal([LiveBetRefusal.OverGateLimit, null], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_round_that_does_not_take_bets_refuses_every_request()
    {
        var decisions = LiveBetAdmission.Decide(new FakeLiveRules(), roundOpen: false, [Request(FakeLiveRules.A, 1_000)], LiveLogins, Empty, Funds(1_000_000));

        Assert.Equal(LiveBetRefusal.RoundClosed, Assert.Single(decisions).Refusal);
    }

    [Theory]
    [InlineData(999, LiveBetRefusal.BelowLeast)]
    [InlineData(1_500, LiveBetRefusal.NotAUnit)]
    [InlineData(1_001_000, LiveBetRefusal.OverGateLimit)]
    [InlineData(0, LiveBetRefusal.Malformed)]
    public void A_line_out_of_the_limits_is_refused_for_its_reason(long amount, LiveBetRefusal refusal)
    {
        Assert.Equal(refusal, Assert.Single(Decide([Request(FakeLiveRules.A, amount)], balance: 10_000_000)).Refusal);
    }

    [Fact]
    public void The_round_total_is_held_across_gates()
    {
        // 1 000 000 on A already and 500 000 on Tie make the round's most: 1 000 more on Tie is under the Tie gate's most and over
        // the round's.
        var decisions = Decide(
            [Request(FakeLiveRules.Tie, 500_000), Request(FakeLiveRules.Tie, 1_000)],
            balance: 10_000_000,
            held: new() { [(Player, FakeLiveRules.A)] = 1_000_000 });

        Assert.Equal([null, LiveBetRefusal.OverRoundLimit], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_gate_of_a_group_the_player_already_bets_another_gate_of_is_refused()
    {
        var held = Decide([Request(FakeLiveRules.B, 1_000)], balance: 10_000_000, held: new() { [(Player, FakeLiveRules.A)] = 1_000 });
        var both = Decide(
            [new LiveBetRequest(Guid.NewGuid(), Login, Player, [new(FakeLiveRules.A, 1_000), new(FakeLiveRules.B, 1_000)])],
            balance: 10_000_000);

        Assert.Equal(LiveBetRefusal.ExclusiveGate, Assert.Single(held).Refusal);
        Assert.Equal(LiveBetRefusal.ExclusiveGate, Assert.Single(both).Refusal);
    }

    [Fact]
    public void An_unknown_gate_and_an_ended_or_foreign_login_are_refused()
    {
        var unknown = Decide([Request(42, 1_000)], balance: 10_000_000);
        var ended = LiveBetAdmission.Decide(new FakeLiveRules(), true, [new LiveBetRequest(Guid.NewGuid(), 99, Player, [new(FakeLiveRules.A, 1_000)])], LiveLogins, Empty, Funds(10_000_000));
        var foreign = LiveBetAdmission.Decide(new FakeLiveRules(), true, [new LiveBetRequest(Guid.NewGuid(), 80, Player, [new(FakeLiveRules.A, 1_000)])], LiveLogins, Empty, Funds(10_000_000));

        Assert.Equal(LiveBetRefusal.UnknownGate, Assert.Single(unknown).Refusal);
        Assert.Equal(LiveBetRefusal.SessionEnded, Assert.Single(ended).Refusal);
        Assert.Equal(LiveBetRefusal.SessionEnded, Assert.Single(foreign).Refusal);
    }

    private static readonly Dictionary<(long PlayerId, short Gate), long> Empty = [];

    private static LiveBetRequest Request(short gate, long amount) => new(Guid.NewGuid(), Login, Player, [new(gate, amount)]);

    private static Dictionary<long, long> Funds(long balance) => new() { [Player] = balance };

    private static IReadOnlyList<LiveBetDecision> Decide(
        IReadOnlyList<LiveBetRequest> requests, long balance, Dictionary<(long PlayerId, short Gate), long>? held = null) =>
        LiveBetAdmission.Decide(new FakeLiveRules(), roundOpen: true, requests, LiveLogins, held ?? Empty, Funds(balance));
}
