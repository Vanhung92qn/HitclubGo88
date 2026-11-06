namespace Games.XiDach.Tests;

/// <summary>Whether a bet stands (docs/THIET-KE-XI-HOANG-GIA.md §6 M1–M3): TOTALS, limits, side bets on a main stake, the double-loss reserve.</summary>
public sealed class BetRulesTests
{
    private const long Me = 1;
    private const long Other = 2;
    private static readonly TableLimits Public = new(Stake: 1_000, MainMost: 200_000, SideLeast: 1_000, SideMost: 20_000, Hands: 1);
    private static readonly TableLimits Solo = new(Stake: 1_000, MainMost: 200_000_000, SideLeast: 1_000, SideMost: 20_000_000, Hands: 3);

    private static PlayerStakes Stakes(long main = 0, long playerPair = 0, long dealerPair = 0, long cross = 0) =>
        new([main], [playerPair], dealerPair, cross > 0 ? new Dictionary<long, long> { [Other] = cross } : new Dictionary<long, long>());

    private static BetVerdict Admit(BetAsk ask, PlayerStakes stakes, long wallet, bool targetHasMainBet = true, TableLimits? limits = null) =>
        BetRules.Admit(Me, ask, stakes, limits ?? Public, wallet, targetHasMainBet);

    [Fact]
    public void A_total_takes_only_what_it_adds_and_a_total_already_there_changes_nothing()
    {
        Assert.Equal(new BetVerdict(5_000, null), Admit(new(BetGate.Main, 0, 0, 5_000), Stakes(), 100_000));
        Assert.Equal(new BetVerdict(3_000, null), Admit(new(BetGate.Main, 0, 0, 8_000), Stakes(main: 5_000), 100_000));
        Assert.True(Admit(new(BetGate.Main, 0, 0, 5_000), Stakes(main: 5_000), 100_000).IsNoChange);
        Assert.True(Admit(new(BetGate.Main, 0, 0, 3_000), Stakes(main: 5_000), 0).IsNoChange); // never taken back
    }

    [Fact]
    public void A_main_stake_keeps_within_the_table()
    {
        Assert.Equal(BetRefusal.TooSmall, Admit(new(BetGate.Main, 0, 0, 500), Stakes(), 100_000).Refusal);
        Assert.Equal(BetRefusal.TooLarge, Admit(new(BetGate.Main, 0, 0, 200_001), Stakes(), 10_000_000).Refusal);
        Assert.True(Admit(new(BetGate.Main, 0, 0, 200_000), Stakes(), 10_000_000).IsAccepted);
    }

    /// <summary>The client's own check (GameState3966.ts:319-324): wallet − confirmed main − (2 × new main + new side) ≥ 0.</summary>
    [Fact]
    public void The_wallet_keeps_the_main_stakes_once_more_for_a_double_loss()
    {
        Assert.True(Admit(new(BetGate.Main, 0, 0, 10_000), Stakes(), 20_000).IsAccepted);
        Assert.Equal(BetRefusal.KeepForDoubleLoss, Admit(new(BetGate.Main, 0, 0, 10_000), Stakes(), 19_999).Refusal);
        Assert.Equal(BetRefusal.NotEnoughMoney, Admit(new(BetGate.Main, 0, 0, 10_000), Stakes(), 9_999).Refusal);

        // 10,000 on the main already taken, the wallet now 15,000: a side bet of 5,000 leaves 10,000 = the main again — enough.
        Assert.True(Admit(new(BetGate.PlayerPair, 0, 0, 5_000), Stakes(main: 10_000), 15_000).IsAccepted);
        Assert.Equal(BetRefusal.KeepForDoubleLoss, Admit(new(BetGate.PlayerPair, 0, 0, 6_000), Stakes(main: 10_000), 15_000).Refusal);
    }

    [Fact]
    public void A_side_bet_needs_the_hand_main_stake_and_the_dealer_pair_rides_on_hand_zero_only()
    {
        Assert.Equal(BetRefusal.NeedsMainBet, Admit(new(BetGate.PlayerPair, 0, 0, 1_000), Stakes(), 100_000).Refusal);
        Assert.Equal(BetRefusal.NeedsMainBet, Admit(new(BetGate.DealerPair, 0, 0, 1_000), Stakes(), 100_000).Refusal);
        Assert.Equal(BetRefusal.TooLarge, Admit(new(BetGate.DealerPair, 0, 0, 20_001), Stakes(main: 1_000), 1_000_000).Refusal);

        var solo = new PlayerStakes([1_000, 1_000, 0], [0, 0, 0], 0, new Dictionary<long, long>());
        Assert.Equal(BetRefusal.DealerPairOnHandZeroOnly, Admit(new(BetGate.DealerPair, 1, 0, 1_000), solo, 100_000, limits: Solo).Refusal);
        Assert.True(Admit(new(BetGate.PlayerPair, 1, 0, 1_000), solo, 100_000, limits: Solo).IsAccepted);
        Assert.Equal(BetRefusal.NeedsMainBet, Admit(new(BetGate.PlayerPair, 2, 0, 1_000), solo, 100_000, limits: Solo).Refusal);
    }

    [Fact]
    public void A_solo_left_or_right_hand_waits_for_the_middle_one()
    {
        var none = PlayerStakes.None(3);
        Assert.Equal(BetRefusal.NeedsMiddleHand, Admit(new(BetGate.Main, 1, 0, 1_000), none, 100_000, limits: Solo).Refusal);
        Assert.Equal(BetRefusal.NoSuchHand, Admit(new(BetGate.Main, 3, 0, 1_000), none, 100_000, limits: Solo).Refusal);
        Assert.Equal(BetRefusal.NoSuchHand, Admit(new(BetGate.Main, 1, 0, 1_000), Stakes(), 100_000).Refusal);
    }

    [Fact]
    public void A_cross_bet_needs_another_player_with_a_main_stake_and_not_one_of_ones_own()
    {
        Assert.True(Admit(new(BetGate.Cross, 0, Other, 2_000), Stakes(), 100_000).IsAccepted);
        Assert.Equal(BetRefusal.TargetHasNoMainBet, Admit(new(BetGate.Cross, 0, Other, 2_000), Stakes(), 100_000, targetHasMainBet: false).Refusal);
        Assert.Equal(BetRefusal.OwnHand, Admit(new(BetGate.Cross, 0, Me, 2_000), Stakes(main: 1_000), 100_000).Refusal);
        Assert.Equal(new BetVerdict(1_000, null), Admit(new(BetGate.Cross, 0, Other, 3_000), Stakes(cross: 2_000), 100_000));
    }
}
