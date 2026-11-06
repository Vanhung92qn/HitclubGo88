using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>Every cell of the table of docs/THIET-KE-XI-HOANG-GIA.md §4.2 (the rules image + the owner's Q4–Q6, 2026-11-06).</summary>
public sealed class ShowdownTests
{
    // Players: spades and diamonds; dealers: hearts and clubs — so no two hands of a case share a card.
    private static readonly Hand PlayerDoubleAces = Hand("AB", "AR");
    private static readonly Hand PlayerBlackjack = Hand("AB", "KB");
    private static readonly Hand PlayerFiveCards16 = Hand("2B", "2R", "3B", "4B", "5B");
    private static readonly Hand PlayerFiveCards11 = Hand("2B", "2R", "3B", "3R", "AB");
    private static readonly Hand Player18 = Hand("KB", "8B");
    private static readonly Hand Player17 = Hand("KR", "7R");
    private static readonly Hand PlayerBusted = Hand("KB", "QB", "5B");
    private static readonly Hand PlayerOverPoint = Hand("KB", "QB", "8B");
    private static readonly Hand PlayerUnderage = Hand("5B", "9B");

    private static readonly Hand DealerDoubleAces = Hand("AH", "AC");
    private static readonly Hand DealerBlackjack = Hand("AH", "QH");
    private static readonly Hand DealerFiveCards14 = Hand("2H", "2C", "3H", "3C", "4H");
    private static readonly Hand DealerFiveCards16 = Hand("2H", "2C", "3H", "4C", "5H");
    private static readonly Hand DealerBusted = Hand("KH", "QH", "3H");
    private static readonly Hand DealerOverPoint = Hand("KH", "QH", "9H");
    private static readonly Hand Dealer18 = Hand("KC", "8C");
    private static readonly Hand Dealer17 = Hand("KH", "7H");
    private static readonly Hand Dealer15 = Hand("KH", "5H");

    public static TheoryData<string, string, HandResult> Table => new()
    {
        // A dealer's natural ends the round at the deal.
        { nameof(PlayerDoubleAces), nameof(DealerDoubleAces), HandResult.Tie },
        { nameof(PlayerDoubleAces), nameof(DealerBlackjack), HandResult.WinDouble },
        { nameof(PlayerBlackjack), nameof(DealerDoubleAces), HandResult.LoseDouble },
        { nameof(PlayerBlackjack), nameof(DealerBlackjack), HandResult.Tie },
        { nameof(Player18), nameof(DealerDoubleAces), HandResult.LoseDouble },
        { nameof(Player18), nameof(DealerBlackjack), HandResult.Lose },
        { nameof(PlayerUnderage), nameof(DealerDoubleAces), HandResult.LoseDouble },
        { nameof(PlayerUnderage), nameof(DealerBlackjack), HandResult.Lose },

        // A player's natural wins at the deal, whatever the dealer goes on to do.
        { nameof(PlayerDoubleAces), nameof(DealerFiveCards14), HandResult.WinDouble },
        { nameof(PlayerDoubleAces), nameof(Dealer17), HandResult.WinDouble },
        { nameof(PlayerBlackjack), nameof(DealerFiveCards14), HandResult.Win },
        { nameof(PlayerBlackjack), nameof(DealerBusted), HandResult.Win },
        { nameof(PlayerBlackjack), nameof(Dealer17), HandResult.Win },

        // Ngũ Linh.
        { nameof(PlayerFiveCards11), nameof(DealerFiveCards14), HandResult.WinDouble },
        { nameof(PlayerFiveCards16), nameof(DealerFiveCards14), HandResult.LoseDouble },
        { nameof(PlayerFiveCards16), nameof(DealerFiveCards16), HandResult.Tie },
        { nameof(PlayerFiveCards16), nameof(DealerBusted), HandResult.WinDouble },
        { nameof(PlayerFiveCards16), nameof(Dealer17), HandResult.WinDouble },

        // 16 to 21.
        { nameof(Player18), nameof(DealerFiveCards14), HandResult.LoseDouble },
        { nameof(Player18), nameof(DealerBusted), HandResult.Win },
        { nameof(Player18), nameof(DealerOverPoint), HandResult.Win },
        { nameof(Player18), nameof(Dealer17), HandResult.Win },
        { nameof(Player17), nameof(Dealer17), HandResult.Tie },
        { nameof(Player17), nameof(Dealer18), HandResult.Lose },

        // Busted 22–27: ties a busted dealer (Q4), loses otherwise — twice to a Ngũ Linh.
        { nameof(PlayerBusted), nameof(DealerFiveCards14), HandResult.LoseDouble },
        { nameof(PlayerBusted), nameof(DealerBusted), HandResult.Tie },
        { nameof(PlayerBusted), nameof(DealerOverPoint), HandResult.Tie },
        { nameof(PlayerBusted), nameof(Dealer17), HandResult.Lose },

        // 28 and over, and under 16: lost once, whatever the dealer does (Q5).
        { nameof(PlayerOverPoint), nameof(DealerFiveCards14), HandResult.Lose },
        { nameof(PlayerOverPoint), nameof(DealerBusted), HandResult.Lose },
        { nameof(PlayerOverPoint), nameof(Dealer17), HandResult.Lose },
        { nameof(PlayerUnderage), nameof(DealerFiveCards14), HandResult.Lose },
        { nameof(PlayerUnderage), nameof(DealerBusted), HandResult.Lose },
        { nameof(PlayerUnderage), nameof(Dealer15), HandResult.Lose },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void A_hand_against_the_dealer_has_the_result_of_the_table(string player, string dealer, HandResult result) =>
        Assert.Equal(result, Showdown.Of(Named(player), Named(dealer)));

    [Fact]
    public void The_dealer_checks_from_fifteen_or_with_five_cards()
    {
        Assert.Equal(HandResult.Win, Showdown.Of(Player18, Dealer15));
        Assert.Throws<InvalidOperationException>(() => Showdown.Of(Player18, Hand("KH", "4H")));
        Assert.Throws<InvalidOperationException>(() => Showdown.Of(PlayerBusted, Hand("2H", "3H", "4H")));
        Assert.Equal(HandResult.LoseDouble, Showdown.Of(Player18, DealerFiveCards14));
    }

    [Fact]
    public void Under_sixteen_and_from_twenty_eight_are_lost_whatever_the_dealer_does()
    {
        Assert.True(Showdown.LosesWhateverTheDealer(PlayerUnderage));
        Assert.True(Showdown.LosesWhateverTheDealer(PlayerOverPoint));
        Assert.False(Showdown.LosesWhateverTheDealer(PlayerBusted));
        Assert.False(Showdown.LosesWhateverTheDealer(PlayerFiveCards11));
        Assert.False(Showdown.LosesWhateverTheDealer(Player17));
    }

    [Fact]
    public void A_pair_is_the_first_two_cards_of_one_rank()
    {
        Assert.True(Showdown.IsPair(H("7C", "7B")));
        Assert.True(Showdown.IsPair(H("KC", "KB", "2C")));
        Assert.False(Showdown.IsPair(H("MC", "KB")));
        Assert.False(Showdown.IsPair(H("7C", "2B", "7B")));
    }

    /// <summary>Q8: by rank, a pair of the first two cards of one deck comes 1 in 17 — one eats fifteen pays back 16/17.</summary>
    [Fact]
    public void Two_cards_of_one_deck_are_a_pair_one_time_in_seventeen()
    {
        var pairs = 0;
        var deals = 0;
        for (var first = 0; first < Card.Count; first++)
        {
            for (var second = 0; second < Card.Count; second++)
            {
                if (first == second)
                {
                    continue;
                }

                deals++;
                pairs += Showdown.IsPair([new Card(first), new Card(second)]) ? 1 : 0;
            }
        }

        Assert.Equal((156, 2652), (pairs, deals));
        Assert.Equal(1.0 / 17, (double)pairs / deals, 12);
    }

    private static Hand Named(string name) => name switch
    {
        nameof(PlayerDoubleAces) => PlayerDoubleAces,
        nameof(PlayerBlackjack) => PlayerBlackjack,
        nameof(PlayerFiveCards16) => PlayerFiveCards16,
        nameof(PlayerFiveCards11) => PlayerFiveCards11,
        nameof(Player18) => Player18,
        nameof(Player17) => Player17,
        nameof(PlayerBusted) => PlayerBusted,
        nameof(PlayerOverPoint) => PlayerOverPoint,
        nameof(PlayerUnderage) => PlayerUnderage,
        nameof(DealerDoubleAces) => DealerDoubleAces,
        nameof(DealerBlackjack) => DealerBlackjack,
        nameof(DealerFiveCards14) => DealerFiveCards14,
        nameof(DealerFiveCards16) => DealerFiveCards16,
        nameof(DealerBusted) => DealerBusted,
        nameof(DealerOverPoint) => DealerOverPoint,
        nameof(Dealer18) => Dealer18,
        nameof(Dealer17) => Dealer17,
        nameof(Dealer15) => Dealer15,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, "Not a hand of the table."),
    };
}
