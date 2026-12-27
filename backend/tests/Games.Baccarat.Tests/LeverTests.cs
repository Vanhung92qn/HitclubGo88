namespace Games.Baccarat.Tests;

/// <summary>The admin levers' pieces: a coup of a chosen class, and the classes that keep the house the most.</summary>
public sealed class LeverTests
{
    private const int Player = (int)Gate.Player;
    private const int Banker = (int)Gate.Banker;
    private const int Tie = (int)Gate.Tie;
    private const int PlayerPair = (int)Gate.PlayerPair;
    private const int BankerPair = (int)Gate.BankerPair;

    private static PlacedBet Bet(long id, int gate, long amount) => new(id, 7, gate, amount);

    /// <summary>Kim Tai's shoe and rates: these cases were written against them.</summary>
    private const int Decks = Deals.Decks;

    private static readonly Paytable Pays = Paytable.KimTai;

    [Fact]
    public void A_search_finds_a_coup_of_every_class_even_the_rarest()
    {
        var random = new SeededSource(7);
        foreach (var target in OutcomeClass.All)
        {
            var coup = CoupSearch.Find([target], random, Decks);
            Assert.NotNull(coup);
            Assert.Equal(target, OutcomeClass.Of(coup));
        }
    }

    [Fact]
    public void A_search_that_runs_out_finds_nothing_rather_than_making_a_coup_up()
    {
        // One deal only, of a natural Player win: no tie in it.
        var source = new ScriptedSource(Deals.DrawsFor(Deals.C(9), Deals.C(3), Deals.C(13), Deals.C(4)));
        Assert.Null(CoupSearch.Find([new OutcomeClass(Winner.Tie, false, false)], source, Decks, mostDeals: 1));
        Assert.Throws<ArgumentException>(() => CoupSearch.Find([], new SeededSource(1), Decks));
        Assert.Throws<ArgumentOutOfRangeException>(() => CoupSearch.Find(OutcomeClass.All, new SeededSource(1), Decks, mostDeals: 0));
    }

    /// <summary>
    /// 🔴 Both levers deal the VERSION's own shoe (the lead, ticket 43): auto thua and the admin's set result meet in the one
    /// <see cref="CoupSearch.Find"/> call of BaccaratRoundStore, which passes <see cref="BaccaratVariants.DecksOf"/> of the round's
    /// game id — so a coup laid for Baccarat Classic comes off ONE deck and can never hold the same card twice. A lever handed the
    /// family's other count would deal Kim Tài's eight, where a coup repeats a card about one time in six; the second half draws
    /// that shoe and demands the repeats, so a green first half is not a check that saw nothing.
    /// </summary>
    [Fact]
    public void A_lever_of_a_one_deck_version_lays_no_coup_holding_the_same_card_twice()
    {
        Assert.Equal(1, BaccaratVariants.DecksOf(BaccaratVariants.ClassicGameId));
        var random = new SeededSource(11);
        var laid = 0;
        foreach (var target in OutcomeClass.All)
        {
            for (var again = 0; again < 20; again++)
            {
                var coup = CoupSearch.Find([target], random, BaccaratVariants.DecksOf(BaccaratVariants.ClassicGameId));
                Assert.NotNull(coup);
                Assert.Equal(target, OutcomeClass.Of(coup));
                var cards = Codes(coup);
                Assert.Equal(cards.Count, cards.Distinct().Count());
                laid++;
            }
        }

        // It saw every class of coup, the rarest among them, and enough of each for a repeat to have shown.
        Assert.Equal(OutcomeClass.All.Count * 20, laid);

        // And it saw the fault it is guarding against: out of Kim Tài's eight decks the same demand is false, often.
        var repeats = 0;
        for (var again = 0; again < 600; again++)
        {
            var cards = Codes(CoupSearch.Find(OutcomeClass.All, random, BaccaratVariants.DecksOf(BaccaratVariants.KimTaiGameId))!);
            if (cards.Count != cards.Distinct().Count())
            {
                repeats++;
            }
        }

        Assert.True(repeats > 0, "Out of eight decks not one coup repeated a card: the demand above proves nothing.");
    }

    private static List<int> Codes(Coup coup) => [.. coup.Player.Select(card => card.Code), .. coup.Banker.Select(card => card.Code)];

    [Fact]
    public void Auto_lose_lets_the_gate_with_the_least_money_win()
    {
        // 10,000 on Player, 1,000 on Banker: a Banker win keeps 10,000 − 950 = 9,050; a tie gives both back and keeps 0.
        var worst = AutoLose.Worst([Bet(1, Player, 10_000), Bet(2, Banker, 1_000)], Pays);
        Assert.Equal(
            [new OutcomeClass(Winner.Banker, false, false), new OutcomeClass(Winner.Banker, false, true), new OutcomeClass(Winner.Banker, true, false), new OutcomeClass(Winner.Banker, true, true)],
            worst);
        Assert.All(worst, outcome => Assert.Equal(9_050, RoundRules.Settle([Bet(1, Player, 10_000), Bet(2, Banker, 1_000)], outcome, Pays).HouseNet));
    }

    [Fact]
    public void Auto_lose_keeps_pairs_off_when_a_pair_is_backed()
    {
        var worst = AutoLose.Worst([Bet(1, Banker, 10_000), Bet(2, PlayerPair, 1_000), Bet(3, BankerPair, 1_000)], Pays);
        Assert.Equal([new OutcomeClass(Winner.Player, false, false)], worst);
    }

    [Fact]
    public void Auto_lose_over_every_gate_gives_the_houses_least_loss_and_over_nothing_every_class()
    {
        PlacedBet[] all = [Bet(1, Player, 5_000), Bet(2, Banker, 5_000), Bet(3, Tie, 5_000), Bet(4, PlayerPair, 5_000), Bet(5, BankerPair, 5_000)];
        var worst = AutoLose.Worst(all, Pays);
        var best = worst.Select(outcome => RoundRules.Settle(all, outcome, Pays).HouseNet).Distinct().Single();
        Assert.All(OutcomeClass.All, outcome => Assert.True(RoundRules.Settle(all, outcome, Pays).HouseNet <= best));
        // A Banker win without pairs keeps 25,000 − 9,750 = 15,250; a Player win 25,000 − 10,000 = 15,000; a tie loses 30,000.
        Assert.Equal([new OutcomeClass(Winner.Banker, false, false)], worst);

        // Nobody bet: every class keeps 0 — all twelve go to the search, which draws among them by their natural odds.
        Assert.Equal(OutcomeClass.All, AutoLose.Worst([], Pays));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(100, 99, true)]
    [InlineData(150, 99, true)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    public void A_percentage_strikes_when_the_roll_is_under_it(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, AutoLose.Strikes(percent, roll));
    }
}
