namespace Games.TaiXiu.Tests;

/// <summary>Which bets of a batch are taken, on what the batch's transaction read under its locks (THIET-KE-P5 §4.5).</summary>
public sealed class BetAdmissionTests
{
    private const long Minimum = 1_000;
    private const long LoginA = 101;
    private const long LoginB = 102;
    private const long PlayerA = 1;
    private const long PlayerB = 2;

    private static readonly Dictionary<long, long> BothLive = new() { [LoginA] = PlayerA, [LoginB] = PlayerB };

    [Fact]
    public void A_closed_round_refuses_every_bet()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 5_000), Bet(PlayerB, LoginB, Side.Xiu, 5_000)],
            bettingOpen: false, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000), (PlayerB, 10_000)));

        Assert.All(decisions, d => Assert.Equal(BetRefusal.BettingClosed, d.Refusal));
    }

    [Fact]
    public void A_bet_from_a_login_that_ended_is_refused()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 5_000), Bet(PlayerB, LoginB, Side.Xiu, 5_000)],
            bettingOpen: true, Minimum, new Dictionary<long, long> { [LoginB] = PlayerB }, Sides(), Balances((PlayerA, 10_000), (PlayerB, 10_000)));

        Assert.Equal([BetRefusal.SessionEnded, null], decisions.Select(d => d.Refusal));
    }

    /// <summary>A live login is the session of its own player only (review P5.6 round 1, M-9).</summary>
    [Fact]
    public void A_bet_carrying_another_players_live_login_is_refused()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginB, Side.Tai, 5_000), Bet(PlayerB, LoginB, Side.Xiu, 5_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000), (PlayerB, 10_000)));

        Assert.Equal([BetRefusal.SessionEnded, null], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_bet_below_the_minimum_is_refused()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 999), Bet(PlayerA, LoginA, Side.Tai, 1_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000)));

        Assert.Equal([BetRefusal.BelowMinimum, null], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void The_other_side_is_refused_whether_the_first_side_was_chosen_before_or_earlier_in_the_batch()
    {
        var before = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Xiu, 1_000)],
            bettingOpen: true, Minimum, BothLive, Sides((PlayerA, Side.Tai)), Balances((PlayerA, 10_000)));
        var inBatch = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000), Bet(PlayerA, LoginA, Side.Xiu, 1_000), Bet(PlayerA, LoginA, Side.Tai, 1_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000)));

        Assert.Equal(BetRefusal.OtherSide, Assert.Single(before).Refusal);
        Assert.Equal([null, BetRefusal.OtherSide, null], inBatch.Select(d => d.Refusal));
    }

    [Fact]
    public void Bets_of_one_player_spend_one_balance_in_arrival_order()
    {
        var decisions = BetAdmission.Decide(
            [Bet(PlayerA, LoginA, Side.Tai, 6_000), Bet(PlayerA, LoginA, Side.Tai, 5_000), Bet(PlayerA, LoginA, Side.Tai, 4_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000)));

        // 6,000 leaves 4,000: the next 5,000 is refused, the 4,000 after it still fits.
        Assert.Equal([null, BetRefusal.InsufficientFunds, null], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_refused_bet_does_not_choose_the_side()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Xiu, 50_000), Bet(PlayerA, LoginA, Side.Tai, 5_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000)));

        Assert.Equal([BetRefusal.InsufficientFunds, null], decisions.Select(d => d.Refusal));
    }

    [Fact]
    public void A_whole_balance_can_be_bet()
    {
        var decisions = BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 10_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances((PlayerA, 10_000)));

        Assert.True(Assert.Single(decisions).Accepted);
    }

    [Fact]
    public void A_balance_that_was_not_read_is_never_taken_as_zero_or_as_enough() =>
        Assert.Throws<ArgumentException>(() => BetAdmission.Decide([Bet(PlayerA, LoginA, Side.Tai, 1_000)],
            bettingOpen: true, Minimum, BothLive, Sides(), Balances()));

    private static BetRequest Bet(long player, long login, Side side, long amount) =>
        new(Guid.NewGuid(), login, player, side, amount);

    private static Dictionary<long, Side> Sides(params (long Player, Side Side)[] sides) =>
        sides.ToDictionary(s => s.Player, s => s.Side);

    private static Dictionary<long, long> Balances(params (long Player, long Balance)[] balances) =>
        balances.ToDictionary(b => b.Player, b => b.Balance);
}
