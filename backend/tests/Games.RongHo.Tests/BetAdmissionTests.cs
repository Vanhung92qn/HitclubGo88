using Games.RongHo.Ktek;
using Platform.Core.Ledger;

namespace Games.RongHo.Tests;

/// <summary>
/// Which requests of a batch are taken, and what each takes: a request names the player's TOTAL on each gate it names, and
/// takes what that total is above what the player holds there.
/// </summary>
public sealed class BetAdmissionTests
{
    private const long PlayerA = 11;
    private const long PlayerB = 22;
    private const long LoginA = 101;
    private const long LoginB = 202;
    private const int Dragon = (int)Gate.Dragon;
    private const int Tiger = (int)Gate.Tiger;
    private const int Tie = (int)Gate.Tie;
    private const long Min = 1_000;

    private static readonly Dictionary<long, long> Live = new() { [LoginA] = PlayerA, [LoginB] = PlayerB };

    private static BetRequest Request(long login, long player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), login, player, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    private static List<BetRefusal?> Decide(
        IReadOnlyList<BetRequest> requests,
        bool open = true,
        Dictionary<(long, int), long>? held = null,
        Dictionary<long, long>? balances = null,
        GateLimits? limits = null,
        IReadOnlyList<BetRequest>? refusedBefore = null) =>
        Decisions(requests, open, held, balances, limits, refusedBefore).Select(d => d.Refusal).ToList();

    private static IReadOnlyList<BetDecision> Decisions(
        IReadOnlyList<BetRequest> requests,
        bool open = true,
        Dictionary<(long, int), long>? held = null,
        Dictionary<long, long>? balances = null,
        GateLimits? limits = null,
        IReadOnlyList<BetRequest>? refusedBefore = null) =>
        BetAdmission.Decide(
            requests,
            open,
            Min,
            limits ?? GateLimits.Default,
            Live,
            held ?? [],
            balances ?? new Dictionary<long, long> { [PlayerA] = 1_000_000_000, [PlayerB] = 1_000_000_000 },
            refusedBefore ?? []);

    /// <summary>What a decision takes, "gate:amount,…" in gate order.</summary>
    private static string Taking(BetDecision decision) =>
        string.Join(',', decision.Taking.OrderBy(s => s.GateId).Select(s => $"{s.GateId}:{s.Amount}"));

    [Fact]
    public void A_request_on_several_gates_is_taken_whole()
    {
        var decision = Assert.Single(Decisions([Request(LoginA, PlayerA, 1, (Dragon, 5_000), ((int)Gate.TigerRed, 2_000))]));

        Assert.True(decision.Accepted);
        Assert.Equal(7_000, decision.Taken);
        Assert.Equal("1:5000,7:2000", Taking(decision));
    }

    [Fact]
    public void Each_reason_refuses_the_whole_request()
    {
        Assert.Equal([BetRefusal.BettingClosed], Decide([Request(LoginA, PlayerA, 1, (Tie, 5_000))], open: false));
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(999, PlayerA, 1, (Tiger, 5_000))]));
        // A live login that is somebody else's.
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(LoginB, PlayerA, 1, (Tiger, 5_000))]));
        Assert.Equal([BetRefusal.BelowMinimum], Decide([Request(LoginA, PlayerA, 1, (Dragon, 5_000), ((int)Gate.DragonBlack, 999))]));
        Assert.Equal(
            [BetRefusal.InsufficientFunds],
            Decide([Request(LoginA, PlayerA, 1, ((int)Gate.TigerBlack, 5_000))], balances: new Dictionary<long, long> { [PlayerA] = 4_999 }));
    }

    [Fact]
    public void A_malformed_request_is_refused_before_anything_else()
    {
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1)], open: false));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (0, 5_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (8, 5_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (-1, 5_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Dragon, 5_000), (Dragon, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Dragon, 0))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Dragon, MoneyLimits.MaxAbsoluteAmount + 1))]));
    }

    /// <summary>
    /// The client sends the gate's TOTAL, <c>getTotalAmountProcessing()</c> — the chips it is showing there less the ones a
    /// refusal took back (bt-betting-gate-manager.js:202-210, bt-betting-gate.js:131-134). Four taps of a 1,000,000 chip on
    /// Rồng are four requests naming 1, 2, 3 then 4 million, and the round takes 1,000,000 each time.
    /// </summary>
    [Fact]
    public void Each_request_takes_what_its_totals_are_above_what_the_player_holds()
    {
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 1, (Dragon, 1_000_000)),
                Request(LoginA, PlayerA, 2, (Dragon, 2_000_000)),
                Request(LoginA, PlayerA, 3, (Dragon, 3_000_000)),
                Request(LoginA, PlayerA, 4, (Dragon, 4_000_000)),
            ]);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal([1_000_000L, 1_000_000, 1_000_000, 1_000_000], decisions.Select(d => d.Taken));
        Assert.Equal(["1:1000000", "1:1000000", "1:1000000", "1:1000000"], decisions.Select(Taking));
    }

    /// <summary>
    /// A request built while an earlier one was unanswered names that one's gates again, at their totals (its remains): it
    /// takes its new gate only. One whose totals are all held takes nothing; one naming LESS than is held takes nothing
    /// there — a position never shrinks, and the round answers with what it holds.
    /// </summary>
    [Fact]
    public void A_total_already_held_or_below_what_is_held_takes_nothing_more()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Dragon)] = 10_000 };
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 2, (Dragon, 10_000), (Tiger, 5_000)),
                Request(LoginA, PlayerA, 3, (Tiger, 5_000), (Dragon, 10_000)),
                Request(LoginA, PlayerA, 4, (Dragon, 4_000)),
                Request(LoginA, PlayerA, 5, (Dragon, 4_000), (Tiger, 9_000)),
            ],
            held: held);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal(["2:5000", "", "", "2:4000"], decisions.Select(Taking));
    }

    [Fact]
    public void A_request_is_met_when_every_total_it_names_is_held_and_a_request_naming_none_never_is()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Dragon)] = 10_000, [(PlayerA, Tiger)] = 5_000 };
        Assert.True(Request(LoginA, PlayerA, 1, (Dragon, 10_000), (Tiger, 5_000)).IsMetBy(held));
        Assert.True(Request(LoginA, PlayerA, 1, (Dragon, 4_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1, (Dragon, 10_000), (Tiger, 5_001)).IsMetBy(held));
        Assert.False(Request(LoginB, PlayerB, 1, (Dragon, 1_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1).IsMetBy(held));
    }

    [Fact]
    public void A_resend_names_the_same_totals_whatever_the_order_and_another_request_does_not()
    {
        var first = Request(LoginA, PlayerA, 1, (Dragon, 10_000), (Tiger, 5_000));

        Assert.True(first.HasTheStakesOf([new BetStake(Tiger, 5_000), new BetStake(Dragon, 10_000)]));
        Assert.False(first.HasTheStakesOf([new BetStake(Dragon, 10_000), new BetStake(Tiger, 6_000)]));
        Assert.False(first.HasTheStakesOf([new BetStake(Dragon, 10_000)]));
        Assert.False(first.HasTheStakesOf([]));
    }

    [Fact]
    public void A_gates_limit_holds_its_total_not_what_the_request_adds()
    {
        // 99,000,000 held: a total of 100,000,000 takes the 1,000,000 left; 101,000,000 is over the cap, though it would
        // add only 2,000,000.
        var held = new Dictionary<(long, int), long> { [(PlayerA, Tie)] = 99_000_000 };
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 1, (Tie, 100_000_000)),
                Request(LoginA, PlayerA, 2, (Tie, 101_000_000)),
            ],
            held: held);

        Assert.Equal([null, BetRefusal.OverLimit], decisions.Select(d => d.Refusal));
        Assert.Equal(["3:1000000", ""], decisions.Select(Taking));

        // The limit is each player's own.
        Assert.Equal(
            [null, null],
            Decide([Request(LoginA, PlayerA, 1, (Tie, 100_000_000)), Request(LoginB, PlayerB, 1, (Tie, 100_000_000))]));
    }

    [Fact]
    public void A_request_needs_the_funds_of_what_it_takes_not_of_its_totals()
    {
        // 10,000 held on Rồng, 15,000 in the wallet: a total of 25,000 takes 15,000 — enough; 25,001 would take 15,001.
        var held = new Dictionary<(long, int), long> { [(PlayerA, Dragon)] = 10_000 };
        var balances = new Dictionary<long, long> { [PlayerA] = 15_000 };
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, (Dragon, 25_000))], held: held, balances: balances));
        Assert.Equal([BetRefusal.InsufficientFunds], Decide([Request(LoginA, PlayerA, 1, (Dragon, 25_001))], held: held, balances: balances));
    }

    [Fact]
    public void A_refused_request_spends_nothing_and_holds_nothing()
    {
        // 20,000 on Rồng; then totals Rồng 25,000 and Hổ 6,000 would take 5,000 + 6,000 of the 10,000 left: refused,
        // holding nothing — a Hổ total of 10,000 then takes the 10,000.
        var balances = new Dictionary<long, long> { [PlayerA] = 30_000 };
        Assert.Equal(
            [null, BetRefusal.InsufficientFunds, null],
            Decide(
                [
                    Request(LoginA, PlayerA, 1, (Dragon, 20_000)),
                    Request(LoginA, PlayerA, 2, (Dragon, 25_000), (Tiger, 6_000)),
                    Request(LoginA, PlayerA, 3, (Tiger, 10_000)),
                ],
                balances: balances));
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
                Request(LoginA, PlayerA, 1, (Dragon, 999)) with { Socket = socket },
                Request(LoginA, PlayerA, 2, (Dragon, 2_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Dragon, 3_000)) with { Socket = socket, Remains = [2] },
                // Another socket's 1 is not that one; a request no socket sent (a bot's) names none; one taken refuses none.
                Request(LoginA, PlayerA, 4, (Tiger, 1_000)) with { Socket = tab, Remains = [1] },
                Request(LoginB, PlayerB, 1, (Dragon, 1_000)) with { Remains = [1] },
                Request(LoginA, PlayerA, 5, (Tiger, 2_000)) with { Socket = tab, Remains = [4] },
            ]));
    }

    [Fact]
    public void A_request_refused_before_the_batch_was_decided_refuses_one_naming_it_which_takes_nothing()
    {
        var socket = Guid.NewGuid();
        // A number the round already holds, asked again for more (another tab): refused before the batch is decided.
        var stored = Request(LoginA, PlayerA, 1, (Dragon, 5_000)) with { Socket = socket };
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 2, (Dragon, 6_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Tiger, 200_000_000)) with { Socket = socket },
                Request(LoginA, PlayerA, 4, (Tiger, 1_000)) with { Socket = socket, Remains = [3] },
                Request(LoginA, PlayerA, 5, (Tiger, 2_000)) with { Socket = socket },
            ],
            balances: new Dictionary<long, long> { [PlayerA] = 100_000_000 },
            refusedBefore: [stored]);

        Assert.Equal(
            [BetRefusal.NamesARefusedRequest, BetRefusal.OverLimit, BetRefusal.NamesARefusedRequest, null],
            decisions.Select(d => d.Refusal));
        Assert.Equal(["", "", "", "2:2000"], decisions.Select(Taking));
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_a_bug_not_a_zero()
    {
        Assert.Throws<ArgumentException>(() => Decide([Request(LoginA, PlayerA, 1, (Dragon, 5_000))], balances: []));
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
        tooHigh[Tie - 1] = (9_007_199_254_740_991L / 10) + 1;
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits(tooHigh));
    }

    [Fact]
    public void The_ktek_board_has_nineteen_gates_of_its_own()
    {
        var limits = GateLimits.FlatOn(RongHoKtekBoard.Instance, 100_000_000);
        Assert.Equal(100_000_000, limits.Of((int)RongHoKtekGate.TigerSpade));
        Assert.Throws<ArgumentOutOfRangeException>(() => limits.Of(RongHoKtekGates.Count + 1));

        // Gate 19 is a gate of the Ktek board and of no other; the Dual board stops at seven.
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, ((int)RongHoKtekGate.TigerSpade, 5_000))], limits: limits));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, ((int)RongHoKtekGate.TigerSpade, 5_000))]));
        Assert.Equal(
            [BetRefusal.Malformed],
            Decide([Request(LoginA, PlayerA, 1, (RongHoKtekGates.Count + 1, 5_000))], limits: limits));
    }
}
