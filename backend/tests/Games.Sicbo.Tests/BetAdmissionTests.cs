using Platform.Core.Ledger;

namespace Games.Sicbo.Tests;

/// <summary>Which requests of a batch are taken: each whole or not at all, on what the transaction read.</summary>
public sealed class BetAdmissionTests
{
    private const long PlayerA = 11;
    private const long PlayerB = 22;
    private const long LoginA = 101;
    private const long LoginB = 202;
    private const int Odd = 2;
    private const int Tai = 3;
    private const int TripleSix = 17;

    private static readonly Dictionary<long, long> Live = new() { [LoginA] = PlayerA, [LoginB] = PlayerB };

    private static BetRequest Request(long login, long player, long index, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), login, player, index, [.. stakes.Select(s => new BetStake(s.Gate, s.Amount))]);

    private static List<BetRefusal?> Decide(
        IReadOnlyList<BetRequest> requests,
        bool open = true,
        Dictionary<(long, int), long>? held = null,
        Dictionary<long, long>? balances = null,
        IReadOnlyList<BetRequest>? refusedBefore = null) =>
        BetAdmission.Decide(
                requests,
                open,
                1_000,
                GateLimits.Measured,
                Live,
                held ?? [],
                balances ?? new Dictionary<long, long> { [PlayerA] = 100_000_000, [PlayerB] = 100_000_000 },
                refusedBefore ?? [])
            .Select(d => d.Refusal)
            .ToList();

    private static IReadOnlyList<BetDecision> Decisions(IReadOnlyList<BetRequest> requests, Dictionary<(long, int), long>? held = null) =>
        BetAdmission.Decide(requests, true, 1_000, GateLimits.Measured, Live, held ?? [], new Dictionary<long, long> { [PlayerA] = 100_000_000, [PlayerB] = 100_000_000 }, []);

    /// <summary>What a decision takes, "gate:amount,…" in gate order.</summary>
    private static string Taking(BetDecision decision) =>
        string.Join(',', decision.Taking.OrderBy(s => s.GateId).Select(s => $"{s.GateId}:{s.Amount}"));

    [Fact]
    public void A_request_on_several_gates_is_taken_whole()
    {
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, (Tai, 10_000), (TripleSix, 1_000), (44, 5_000))]));
    }

    [Fact]
    public void Each_reason_refuses_the_whole_request()
    {
        Assert.Equal([BetRefusal.BettingClosed], Decide([Request(LoginA, PlayerA, 1, (Tai, 10_000))], open: false));
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(999, PlayerA, 1, (Tai, 10_000))]));
        // A live login that is somebody else's.
        Assert.Equal([BetRefusal.SessionEnded], Decide([Request(LoginB, PlayerA, 1, (Tai, 10_000))]));
        Assert.Equal([BetRefusal.BelowMinimum], Decide([Request(LoginA, PlayerA, 1, (Tai, 10_000), (4, 999))]));
        Assert.Equal([BetRefusal.InsufficientFunds], Decide([Request(LoginA, PlayerA, 1, (Tai, 100_000_001))]));
    }

    [Fact]
    public void A_malformed_request_is_refused_before_anything_else()
    {
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1)], open: false));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (53, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (0, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Tai, 1_000), (Tai, 1_000))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Tai, 0))]));
        Assert.Equal([BetRefusal.Malformed], Decide([Request(LoginA, PlayerA, 1, (Tai, MoneyLimits.MaxAbsoluteAmount + 1))]));
    }

    [Fact]
    public void A_gates_limit_holds_its_total()
    {
        // Bộ ba 6: 12,000,000 at most. 11,000,000 held: a total of 12,000,000 takes the 1,000,000 left; 12,001,000 is over.
        var held = new Dictionary<(long, int), long> { [(PlayerA, TripleSix)] = 11_000_000 };
        Assert.Equal(
            [null, BetRefusal.OverLimit],
            Decide([Request(LoginA, PlayerA, 1, (TripleSix, 12_000_000)), Request(LoginA, PlayerA, 2, (TripleSix, 12_001_000))], held: held));

        // The limit is each player's own.
        Assert.Equal(
            [null, null],
            Decide([Request(LoginA, PlayerA, 1, (TripleSix, 12_000_000)), Request(LoginB, PlayerB, 1, (TripleSix, 12_000_000))]));
    }

    [Fact]
    public void A_refused_request_spends_nothing_and_holds_nothing()
    {
        // 20,000 on Tài; then totals Tài 25,000 and Xỉu 6,000 would take 5,000 + 6,000 of the 10,000 left: refused, holding
        // nothing — Xỉu's total of 10,000 then takes the 10,000.
        var balances = new Dictionary<long, long> { [PlayerA] = 30_000, [PlayerB] = 0 };
        Assert.Equal(
            [null, BetRefusal.InsufficientFunds, null],
            Decide(
                [
                    Request(LoginA, PlayerA, 1, (Tai, 20_000)),
                    Request(LoginA, PlayerA, 2, (Tai, 25_000), (4, 6_000)),
                    Request(LoginA, PlayerA, 3, (4, 10_000)),
                ],
                balances: balances));
    }

    /// <summary>
    /// The client names totals (bt-betting-gate.ts getTotalAmountSubmiting): the owner's web test of 2026-10-12 put 1, 8, 14
    /// then 26 million on Tài — each the gate's total — and the host took each as more, 49 million in all. Each takes what
    /// its total is above what the player holds.
    /// </summary>
    [Fact]
    public void Each_request_takes_what_its_totals_are_above_what_the_player_holds()
    {
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 1, (Tai, 1_000_000)),
                Request(LoginA, PlayerA, 2, (Tai, 8_000_000)),
                Request(LoginA, PlayerA, 3, (Tai, 14_000_000)),
                Request(LoginA, PlayerA, 4, (Tai, 26_000_000)),
            ]);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal([1_000_000L, 7_000_000, 6_000_000, 12_000_000], decisions.Select(d => d.Taken));
        Assert.Equal(["3:1000000", "3:7000000", "3:6000000", "3:12000000"], decisions.Select(Taking));
    }

    /// <summary>
    /// A request built while an earlier one was unanswered names that one's gates again, at their totals (its remains):
    /// sicbo-flow on staging, 2026-10-12 — Tài 10,000, then Tài 10,000 with Lẻ 5,000. It takes its new gate only. One whose
    /// totals are all held takes nothing; one naming less than is held takes nothing there: a position never shrinks.
    /// </summary>
    [Fact]
    public void A_total_already_held_takes_nothing_more()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Tai)] = 10_000 };
        var decisions = Decisions(
            [
                Request(LoginA, PlayerA, 2, (Tai, 10_000), (Odd, 5_000)),
                Request(LoginA, PlayerA, 3, (Odd, 5_000), (Tai, 10_000)),
                Request(LoginA, PlayerA, 4, (Tai, 4_000)),
            ],
            held);

        Assert.All(decisions, d => Assert.True(d.Accepted));
        Assert.Equal(["2:5000", "", ""], decisions.Select(Taking));
    }

    [Fact]
    public void A_request_is_met_when_every_total_it_names_is_held_and_a_request_naming_none_never_is()
    {
        var held = new Dictionary<(long, int), long> { [(PlayerA, Tai)] = 10_000, [(PlayerA, Odd)] = 5_000 };
        Assert.True(Request(LoginA, PlayerA, 1, (Tai, 10_000), (Odd, 5_000)).IsMetBy(held));
        Assert.True(Request(LoginA, PlayerA, 1, (Tai, 4_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1, (Tai, 10_000), (Odd, 5_001)).IsMetBy(held));
        Assert.False(Request(LoginB, PlayerB, 1, (Tai, 1_000)).IsMetBy(held));
        Assert.False(Request(LoginA, PlayerA, 1).IsMetBy(held));
    }

    [Fact]
    public void A_request_needs_the_funds_of_what_it_takes_not_of_its_totals()
    {
        // 10,000 held on Tài, 15,000 in the wallet: a Tài total of 25,000 takes 15,000 — enough; 25,001 would take 15,001.
        var held = new Dictionary<(long, int), long> { [(PlayerA, Tai)] = 10_000 };
        var balances = new Dictionary<long, long> { [PlayerA] = 15_000, [PlayerB] = 0 };
        Assert.Equal([null], Decide([Request(LoginA, PlayerA, 1, (Tai, 25_000))], held: held, balances: balances));
        Assert.Equal([BetRefusal.InsufficientFunds], Decide([Request(LoginA, PlayerA, 1, (Tai, 25_001))], held: held, balances: balances));
    }

    [Fact]
    public void A_player_whose_balance_was_not_read_is_a_bug_not_a_zero()
    {
        Assert.Throws<ArgumentException>(() => Decide([Request(LoginA, PlayerA, 1, (Tai, 1_000))], balances: []));
    }

    [Fact]
    public void The_measured_limits_are_the_live_games_and_all_returns_stay_javascript_safe()
    {
        var limits = GateLimits.Measured;
        Assert.Equal(1_000_000_000, limits.Of(Tai));
        Assert.Equal(120_000_000, limits.Of(5));
        Assert.Equal(120_000_000, limits.Of(11));
        Assert.Equal(12_000_000, limits.Of(TripleSix));
        Assert.Equal(240_000_000, limits.Of(18));
        Assert.Equal(120_000_000, limits.Of(33));
        Assert.Equal([24_000_000, 50_000_000, 120_000_000, 240_000_000], Enumerable.Range(39, 4).Select(limits.Of));
        Assert.Equal([240_000_000, 120_000_000, 50_000_000, 24_000_000], Enumerable.Range(49, 4).Select(limits.Of));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateLimits([.. Enumerable.Repeat(MoneyLimits.MaxAbsoluteAmount, 52)]));
        Assert.Throws<ArgumentException>(() => new GateLimits([1]));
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
                Request(LoginA, PlayerA, 1, (Tai, 999)) with { Socket = socket },
                Request(LoginA, PlayerA, 2, (Tai, 2_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Tai, 3_000)) with { Socket = socket, Remains = [2] },
                // Another socket's 1 is not that one; a request no socket sent (a bot's) names none; one taken refuses none.
                Request(LoginA, PlayerA, 4, (Odd, 1_000)) with { Socket = tab, Remains = [1] },
                Request(LoginB, PlayerB, 1, (Tai, 1_000)) with { Remains = [1] },
                Request(LoginA, PlayerA, 5, (Odd, 2_000)) with { Socket = tab, Remains = [4] },
            ]));
    }

    [Fact]
    public void A_request_refused_for_its_funds_or_before_the_batch_was_decided_refuses_one_naming_it_which_takes_nothing()
    {
        var socket = Guid.NewGuid();
        // A number the round already holds, asked again for more (another tab): refused before the batch is decided.
        var stored = Request(LoginA, PlayerA, 1, (Tai, 5_000)) with { Socket = socket };
        var decisions = BetAdmission.Decide(
            [
                Request(LoginA, PlayerA, 2, (Tai, 6_000)) with { Socket = socket, Remains = [1] },
                Request(LoginA, PlayerA, 3, (Odd, 200_000_000)) with { Socket = socket },
                Request(LoginA, PlayerA, 4, (Odd, 1_000)) with { Socket = socket, Remains = [3] },
                Request(LoginA, PlayerA, 5, (Odd, 2_000)) with { Socket = socket },
            ],
            true,
            1_000,
            GateLimits.Measured,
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
