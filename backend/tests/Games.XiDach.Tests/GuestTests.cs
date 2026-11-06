using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>
/// A virtual guest's hand (docs/THIET-KE-XI-HOANG-GIA.md §19, the owner's Q23–Q28): real cards and no money — a cross bet on it is paid by its
/// own first two cards, it changes no player's money, it never stakes — and how a guest plays it.
/// </summary>
public sealed class GuestTests
{
    private static readonly HandKey Ann = new(1, 0);
    private const long Guest = 900;
    private static readonly HandKey GuestKey = new(Guest, 0);

    [Fact]
    public void A_cross_bet_on_a_guest_is_paid_by_the_guest_s_own_first_two_cards()
    {
        // The dealer stays at 17 (9 + 8). Ann's 19 wins; the guest's pair of sevens drew a four: 18, a win it only shows.
        var paired = Settlement.Settle(
            H("9C", "8C"),
            [new HandBets(Ann, H("KB", "9B"), 2, 10_000, 0)],
            [new GuestHand(Guest, H("7R", "7H", "4B"), 2)],
            [],
            [new CrossBet(1, Guest, 1_000)]);

        Assert.Equal([new PlayerSettlement(1, 11_000, 20_000 + 16_000, 0)], paired.Players);
        Assert.Equal(HandResult.Win, paired.Results[GuestKey]);

        // No pair in the guest's first two cards: the cross bet is lost, whatever the guest's hand does after.
        var unpaired = Settlement.Settle(
            H("9C", "8C"),
            [new HandBets(Ann, H("KB", "9B"), 2, 10_000, 0)],
            [new GuestHand(Guest, H("7R", "6H", "5B"), 2)],
            [],
            [new CrossBet(1, Guest, 1_000)]);

        Assert.Equal([new PlayerSettlement(1, 11_000, 20_000, 0)], unpaired.Players);
    }

    [Fact]
    public void A_guest_changes_no_player_s_money_even_when_it_loses_twice()
    {
        // The dealer's Xì Bàng takes every other hand twice: Ann pays her stake once more; the guest's nines lose twice too — and ask nothing.
        IReadOnlyList<HandBets> hands = [new HandBets(Ann, H("KB", "KR"), 2, 10_000, 1_000)];
        var alone = Settlement.Settle(H("AC", "AH"), hands, [], [], []);
        var withGuest = Settlement.Settle(H("AC", "AH"), hands, [new GuestHand(Guest, H("9R", "9H"), 2)], [], []);

        Assert.Equal(alone.Players, withGuest.Players);
        Assert.Equal(alone.HouseNet, withGuest.HouseNet);
        Assert.Equal(HandResult.LoseDouble, withGuest.Results[GuestKey]);
        Assert.DoesNotContain(withGuest.Players, player => player.PlayerId == Guest);
    }

    [Fact]
    public void A_guest_never_stakes_and_is_never_a_player_too()
    {
        IReadOnlyList<HandBets> ann = [new HandBets(Ann, H("KB", "9B"), 2, 10_000, 0)];
        IReadOnlyList<GuestHand> guest = [new GuestHand(Guest, H("7R", "7H"), 2)];

        // A guest's cross bet, a guest's dealer pair bet: a guest stakes nothing.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, guest, [], [new CrossBet(Guest, 1, 1_000)]));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, guest, [new DealerPairBet(Guest, 1_000)], []));

        // A guest that holds a hand with money too; a guest listed twice.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, [new GuestHand(1, H("7R", "7H"), 2)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, [.. guest, new GuestHand(Guest, H("2R", "3H"), 2)], [], []));

        // A guest's card is out once in the round, as anyone's; a guest's natural is fixed at the deal.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, [new GuestHand(Guest, H("KB", "7H"), 2)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "6C", "2C"), ann, [new GuestHand(Guest, H("AR", "KH"), 3)], [], []));

        // A cross bet names a player's or a guest's hand 0 — and nobody else's.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("9C", "8C"), ann, guest, [], [new CrossBet(1, 901, 1_000)]));
    }

    [Fact]
    public void The_dealer_plays_against_a_guest_as_against_a_player_and_auto_lose_weighs_only_the_real_money()
    {
        // The dealer at 15 checks the guest's three cards alone, draws a 2 for Ann's two cards, then checks Ann at 17.
        IReadOnlyList<OpenHand> open = [new OpenHand(Ann, 2), new OpenHand(GuestKey, 3)];
        var plan = DealerTurns.Lay(H("9C", "6C"), open, H("2H"));
        Assert.Equal(2, plan.CheckedAt[GuestKey]);
        Assert.Equal(3, plan.CheckedAt[Ann]);

        IReadOnlyList<HandBets> hands = [new HandBets(Ann, H("KB", "7B"), 2, 10_000, 0)];
        IReadOnlyList<GuestHand> guests = [new GuestHand(Guest, H("5R", "5H", "6B"), 2)];

        // Ann ties at 17; the guest's 16 beats the dealer's 15 at its check — and costs the house nothing.
        Assert.Equal(0, AutoLose.HouseNetOf(plan, hands, guests, [], []));

        // A cross bet on the guest's pair of fives is real money: the house pays fifteen times it.
        Assert.Equal(11_000 - 10_000 - 16_000, AutoLose.HouseNetOf(plan, hands, guests, [], [new CrossBet(1, Guest, 1_000)]));
    }

    [Theory]
    [InlineData("KB,4R")]
    [InlineData("5B,9R")]
    [InlineData("2B,3R,4H")]
    public void A_guest_under_fifteen_always_draws(string cards)
    {
        // No coin is tossed: the scripted source holds none.
        Assert.True(GuestBrain.Draws(H(cards.Split(',')), new ScriptedRandom()));
    }

    [Fact]
    public void A_guest_at_fifteen_draws_one_time_in_two()
    {
        Assert.True(GuestBrain.Draws(H("KB", "5R"), new ScriptedRandom(0)));
        Assert.False(GuestBrain.Draws(H("KB", "5R"), new ScriptedRandom(1)));
        Assert.Throws<InvalidOperationException>(() => GuestBrain.Draws(H("KB", "5R"), new ScriptedRandom(2)));
    }

    [Theory]
    [InlineData("KB,6R")]
    [InlineData("KB,9R")]
    [InlineData("AB,KB")]
    [InlineData("7B,7R,7H")]
    [InlineData("2B,2R,2H,3B,3R")]
    [InlineData("KB,9R,5H")]
    public void A_guest_from_sixteen_or_done_stands(string cards)
    {
        Assert.False(GuestBrain.Draws(H(cards.Split(',')), new ScriptedRandom()));
    }

    [Fact]
    public void A_guest_takes_two_to_seven_seconds_over_a_decision()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), GuestBrain.Pause(new ScriptedRandom(0)));
        Assert.Equal(TimeSpan.FromSeconds(4.5), GuestBrain.Pause(new ScriptedRandom(25)));
        Assert.Equal(TimeSpan.FromSeconds(7), GuestBrain.Pause(new ScriptedRandom(50)));
        Assert.Throws<InvalidOperationException>(() => GuestBrain.Pause(new ScriptedRandom(51)));

        var random = new SeededRandom(422);
        var pauses = Enumerable.Range(0, 1_000).Select(_ => GuestBrain.Pause(random)).ToList();
        Assert.All(pauses, pause => Assert.InRange(pause, GuestBrain.LeastPause, GuestBrain.MostPause));
        Assert.Contains(pauses, pause => pause < TimeSpan.FromSeconds(3));
        Assert.Contains(pauses, pause => pause > TimeSpan.FromSeconds(6));
    }
}
