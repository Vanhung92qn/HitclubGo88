using Platform.Core.Ledger;

namespace Games.Baccarat.Tests;

/// <summary>Which requests of a batch are taken: each whole or not at all, on what the transaction read (Sicbo's rules, five gates).</summary>
public sealed class BetAdmissionTests
{
    private const long PlayerA = 11;
    private const long PlayerB = 22;
    private const long LoginA = 101;
    private const long LoginB = 202;
    private const int Player = (int)Gate.Player;
    private const int Banker = (int)Gate.Banker;
    private const int Tie = (int)Gate.Tie;

    private static readonly Dictionary<long, long> Live = new() { [LoginA] = PlayerA, [LoginB] = PlayerB };

    private static BetRequest Request(long login, long player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), login, player, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    private static List<BetRefusal?> Decide(
        IReadOnlyList<BetRequest> requests,
        bool open = true,
        Dictionary<(long, int), long>? held = null,
        Dictionary<long, long>? balances = null,
        long minimum = 1_000,
        IReadOnlyList<BetRequest>? refusedBefore = null) =>
        BetAdmission.Decide(
                requests,
                open,
                minimum,
                GateLimits.Approved,
                Live,
                held ?? [],
                balances ?? new Dictionary<long, long> { [PlayerA] = 100_000_000, [PlayerB] = 100_000_000 },
                refusedBefore ?? [])
            .Select(d => d.Refusal)
            .ToList();

    private static IReadOnlyList<BetDecision> Decisions(IReadOnlyList<BetRequest> requests, Dictionary<(long, int), long>? held = null) =>
        BetAdmission.Decide(requests, true, 1_000, GateLimits.Approved, Live, held ?? [], new Dictionary<long, long> { [PlayerA] = 100_000_000, [PlayerB] = 100_000_000 }, []);

    /// <summary>What a decision takes, "gate:amount,…" in gate order.</summary>
    private static string Taking(BetDecision decision) =>
        string.Join(',', decision.Taking.OrderBy(s => s.GateId).Select(s => $"{s.GateId}:{s.Amount}"));

    [Fact]
    public void A_request_on_several_gates_is_taken_whole_both_player_and_banker_included()
    {
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, (Player, 10_000), (Banker, 5_000), (Tie, 1_000), (4, 1_000), (5, 2_000))]));
    }

    [Fact]
    public void Each_reason_refuses_the_whole_request()
    {
        Assert.Equal([BetRefusal.BettingClosed], Decide([Request(LoginA, PlayerA, 1, (Player, 10_000))], open: false));
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(999, PlayerA, 1, (Player, 10_000))]));
        // A live login that is somebody else's.
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(LoginB, PlayerA, 1, (Player, 10_000))]));
        Assert.Equal([BetRefusal.BelowMinimum], Decide([Request(LoginA, PlayerA, 1, (Player, 10_000), (Tie, 1_000))], minimum: 2_000));
        Assert.Equal([BetRefusal.InsufficientFunds], Decide([Request(LoginA, PlayerA, 1, (Player, 100_001_000))]));
    }

    [Fact]
    public void A_malformed_request_is_refused_before_anything_else()
    {
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1)], open: false));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (6, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (0, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Player, 1_000), (Player, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Player, 0))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Player, MoneyLimits.MaxAbsoluteAmount + 1))]));
        // Not a whole number of chips: the client's totals are sums of chips, the smallest 1,000.
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Player, 1_500))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Banker, 999))]));
    }

    [Fact]
    public void A_gates_limit_holds_its_total()
    {
        // Tie: 120,000,000 at most. 119,000,000 held: a total of 120,000,000 takes the 1,000,000 left; 120,001,000 is over.
        var held = new Dictionary<(long, int), long> { [(PlayerA, Tie)] = 119_000_000 };
        var balances = new Dictionary<long, long> { [PlayerA] = 500_000_000, [PlayerB] = 500_000_000 };
        Assert.Equal(
            [null, BetRefusal.OverLimit],
            Decide([Request(LoginA, PlayerA, 1, (Tie, 120_000_000)), Request(LoginA, PlayerA, 2, (Tie, 120_001_000))], held: held, balances: balances));

        // The limit is each player's own.
        Assert.Equal(
            [null, null],
            Decide([Request(LoginA, PlayerA, 1, (Tie, 120_000_000)), Request(LoginB, PlayerB, 1, (Tie, 120_000_000))], balances: balances));
    }

    [Fact]
    public void A_refused_request_spends_nothing_and_holds_nothing()
    {
        var balances = new Dictionary<long, long> { [PlayerA] = 30_000, [PlayerB] = 0 };
        Assert.Equal(
            [null, BetRefusal.InsufficientFunds, null],
            Decide(
                [
                    Request(LoginA, PlayerA, 1, (Player, 20_000)),
                    Request(LoginA, PlayerA, 2, (Player, 25_000), (Banker, 6_000)),
                    Request(LoginA, PlayerA, 3, (Banker, 10_000)),
                ],
                balances: balances));
    }

    [Fact]
    public void Each_request_takes_what_its_totals_are_above_what_the_player_holds()
    {
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 1, (Player, 1_000_000)),
                Request(LoginA, PlayerA, 2, (Player, 8_000_000)),
                Request(LoginA, PlayerA, 3, (Player, 14_000_000)),
                Request(LoginA, PlayerA, 4, (Player, 26_000_000)),
            ]);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal([1_000_000L, 7_000_000, 6_000_000, 12_000_000], decisions.Select(d => d.Taken));
        Assert.Equal(["1:1000000", "1:7000000", "1:6000000", "1:12000000"], decisions.Select(Taking));
    }

    [Fact]
    public void A_total_already_held_takes_nothing_more()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Player)] = 10_000 };
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 2, (Player, 10_000), (Banker, 5_000)),
                Request(LoginA, PlayerA, 3, (Banker, 5_000), (Player, 10_000)),
                Request(LoginA, PlayerA, 4, (Player, 4_000)),
            ],
            held);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal(["2:5000", "", ""], decisions.Select(Taking));
    }

    [Fact]
    public void A_request_is_met_when_every_total_it_names_is_held_and_a_request_naming_none_never_is()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Player)] = 10_000, [(PlayerA, Banker)] = 5_000 };
        Assert.True(Request(LoginA, PlayerA, 1, (Player, 10_000), (Banker, 5_000)).IsMetBy(held));
        Assert.True(Request(LoginA, PlayerA, 1, (Player, 4_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1, (Player, 10_000), (Banker, 6_000)).IsMetBy(held));
        Assert.False(Request(LoginB, PlayerB, 1, (Player, 1_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1).IsMetBy(held));
    }

    [Fact]
    public void A_request_needs_the_funds_of_what_it_takes_not_of_its_totals()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Player)] = 10_000 };
        var balances = new Dictionary<long, long> { [PlayerA] = 15_000, [PlayerB] = 0 };
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, (Player, 25_000))], held: held, balances: balances));
        Assert.Equal([BetRefusal.InsufficientFunds], Decide([Request(LoginA, PlayerA, 1, (Player, 26_000))], held: held, balances: balances));
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_a_bug_not_a_zero()
    {
        Assert.Throws<ArgumentException>(() => Decide([Request(LoginA, PlayerA, 1, (Player, 1_000))], balances: []));
    }

    [Fact]
    public void The_approved_limits_name_all_five_gates_in_whole_chips_and_stay_javascript_safe()
    {
        var limits = GateLimits.Approved;
        Assert.Equal([1_000_000_000L, 1_000_000_000, 120_000_000, 120_000_000, 120_000_000], Enumerable.Range(1, 5).Select(limits.Of));
        Assert.Throws<ArgumentOutOfRangeException>(() => limits.Of(6));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(MoneyLimits.MaxAbsoluteAmount / 1_000 * 1_000, 5)], Paytable.KimTai));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([1_000, 1_000, 1_000, 1_000, 1_500], Paytable.KimTai));
        Assert.Throws<ArgumentException>(() => new GateLimits([1_000], Paytable.KimTai));
    }

    [Fact]
    public void A_request_naming_in_its_remains_one_of_its_socket_refused_is_refused_and_so_is_one_naming_that_one()
    {
        var socket = Guid.NewGuid();
        var tab = Guid.NewGuid();
        Assert.Equal(
            [BetRefusal.BelowMinimum, BetRefusal.NamesARefusedRequest, BetRefusal.NamesARefusedRequest, null, null, null],
            Decide(
            [
                Request(LoginA, PlayerA, 1, (Player, 1_000)) with { Socket = socket },
                Request(LoginA, PlayerA, 2, (Player, 2_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Player, 3_000)) with { Socket = socket, Remains = [2] },
                // Another socket's 1 is not that one; a request no socket sent names none; one taken refuses none.
                Request(LoginA, PlayerA, 4, (Banker, 2_000)) with { Socket = tab, Remains = [1] },
                Request(LoginB, PlayerB, 1, (Player, 2_000)) with { Remains = [1] },
                Request(LoginA, PlayerA, 5, (Banker, 3_000)) with { Socket = tab, Remains = [4] },
            ],
            minimum: 2_000));
    }

    [Fact]
    public void A_request_refused_for_its_funds_or_before_the_batch_was_decided_refuses_one_naming_it_which_takes_nothing()
    {
        var socket = Guid.NewGuid();
        var stored = Request(LoginA, PlayerA, 1, (Player, 5_000)) with { Socket = socket };
        var decisions = BetAdmission.Decide(
            [
                Request(LoginA, PlayerA, 2, (Player, 6_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Banker, 200_000_000)) with { Socket = socket },
                Request(LoginA, PlayerA, 4, (Banker, 1_000)) with { Socket = socket, Remains = [3] },
                Request(LoginA, PlayerA, 5, (Banker, 2_000)) with { Socket = socket },
            ],
            true,
            1_000,
            GateLimits.Approved,
            Live,
            new Dictionary<(long, int), long>(),
            new Dictionary<long, long> { [PlayerA] = 100_000_000 },
            refusedBefore: [stored]);

        Assert.Equal(
            [BetRefusal.NamesARefusedRequest, BetRefusal.InsufficientFunds, BetRefusal.NamesARefusedRequest, null],
            decisions.Select(d => d.Refusal));
        Assert.Equal(["", "", "", "2:2000"], decisions.Select(Taking));
    }
}
