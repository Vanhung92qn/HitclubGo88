using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Lieng;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The deal of a round under the admin's levers (docs/THIET-KE-CAN-THIEP-GAME-BAI.md §4): the dealer against a game whose
/// "cards" are each seat's strength, drawn from the table's source — so every choice a lever makes can be read off the
/// round it returns.
/// </summary>
public sealed class TableDealerTests
{
    private static readonly DealRequest TwoSeats = new([new(0, 101), new(2, 102)], 1_000, Memory: null);
    private static readonly DealRequest FourSeats = new([new(0, 101), new(1, 102), new(2, 103), new(3, 104)], 1_000, Memory: null);

    [Fact]
    public void A_dealer_no_lever_reaches_deals_the_games_own_round()
    {
        var game = new StrengthGame();

        var round = TableDealer.Plain.Deal(game, tableId: 1, roundId: 7, FourSeats, new SeededRandom(1));

        Assert.IsType<StrengthRound>(round);
        Assert.Equal(1, game.Deals);
    }

    [Fact]
    public void Without_a_lever_for_the_deal_the_game_deals_its_own_round()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(null);

        new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 7, FourSeats, new SeededRandom(1));

        Assert.Equal(1, game.Deals);
        Assert.Empty(levers.Steered);
    }

    [Fact]
    public void The_bias_at_100_percent_puts_the_TEST_seat_on_top_at_every_deal()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(100, [0, 3, 0, 0], null));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(2026);

        for (var deal = 0; deal < 200; deal++)
        {
            var strengths = ((StrengthRound)dealer.Deal(game, 1, deal, FourSeats, random)).Strengths;
            Assert.True(strengths[1] > strengths.Where((_, at) => at != 1).Max(), $"deal {deal}: {string.Join(',', strengths)}");
        }

        Assert.Equal(0, game.Deals);
        Assert.Equal(200, levers.Steered.Count);
        Assert.All(levers.Steered, steered => Assert.True(steered is { Lever: DealLever.Bias, Goal: "bias", Reached: true, SetHand: null }));
    }

    [Fact]
    public void The_bias_orders_every_rank_and_takes_the_first_deal_that_does()
    {
        // TEST, then BOT, then VIP, then the rest: one random order in 24 is right, so 64 deals nearly always hold one.
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(100, [1, 0, 3, 2], null));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(7);
        var reached = 0;

        for (var deal = 0; deal < 300; deal++)
        {
            var strengths = ((StrengthRound)dealer.Deal(game, 1, deal, FourSeats, random)).Strengths;
            var steered = levers.Steered[^1];
            if (steered.Reached)
            {
                reached++;
                Assert.True(strengths[2] > strengths[3] && strengths[3] > strengths[0] && strengths[0] > strengths[1], string.Join(',', strengths));
                Assert.InRange(steered.Candidates, 1, TableDealer.BiasCandidates);
            }
            else
            {
                Assert.Equal(TableDealer.BiasCandidates, steered.Candidates);
            }

            Assert.Equal(strengths, steered.Seats.Select(seat => seat.Strength));
        }

        Assert.True(reached >= 270, $"{reached} of 300 deals ordered every rank");
    }

    [Fact]
    public void The_bias_at_0_percent_or_at_a_table_of_one_rank_steers_nothing()
    {
        var game = new StrengthGame();
        var off = new FixedLevers(new DealSteer(0, [3, 0], null));
        var oneRank = new FixedLevers(new DealSteer(100, [3, 3], null));

        for (var deal = 0; deal < 50; deal++)
        {
            new TableDealer(off, NullLogger.Instance).Deal(game, 1, deal, TwoSeats, new SeededRandom(deal));
            new TableDealer(oneRank, NullLogger.Instance).Deal(game, 1, deal, TwoSeats, new SeededRandom(deal));
        }

        Assert.Equal(100, game.Deals);
        Assert.Empty(off.Steered);
        Assert.Empty(oneRank.Steered);
    }

    [Fact]
    public void A_bias_between_steers_about_its_share_of_the_deals()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(30, [3, 0], null));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(30);

        for (var deal = 0; deal < 2_000; deal++)
        {
            dealer.Deal(game, 1, deal, TwoSeats, random);
        }

        Assert.InRange(levers.Steered.Count, 500, 700);
        Assert.Equal(2_000 - levers.Steered.Count, game.Deals);
    }

    [Fact]
    public void A_set_hand_for_the_strongest_or_the_weakest_puts_its_seat_at_that_end_of_the_table()
    {
        var game = new StrengthGame();
        var strongest = new FixedLevers(new DealSteer(0, [0, 0, 0, 0], new SetHand(11, 103, SetHandKind.Strongest, null)));
        var weakest = new FixedLevers(new DealSteer(0, [0, 0, 0, 0], new SetHand(12, 102, SetHandKind.Weakest, null)));

        var top = ((StrengthRound)new TableDealer(strongest, NullLogger.Instance).Deal(game, 1, 8, FourSeats, new SeededRandom(3))).Strengths;
        var bottom = ((StrengthRound)new TableDealer(weakest, NullLogger.Instance).Deal(game, 1, 9, FourSeats, new SeededRandom(4))).Strengths;

        Assert.True(top[2] > top.Where((_, at) => at != 2).Max());
        Assert.True(bottom[1] < bottom.Where((_, at) => at != 1).Min());
        Assert.True(strongest.Steered.Single() is { Lever: DealLever.SetHand, Goal: "strongest", Reached: true, Candidates: TableDealer.SetHandCandidates, SetHand.Id: 11 });
        Assert.True(weakest.Steered.Single() is { Lever: DealLever.SetHand, Goal: "weakest", Reached: true, SetHand.Id: 12 });

        // The strongest of 200 deals: far above what one deal gives a seat on average.
        Assert.True(top[2] > 950_000, $"{top[2]}");
        Assert.Equal(0, game.Deals);
    }

    [Fact]
    public void A_named_set_hand_deals_its_seat_that_hand()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(13, 101, SetHandKind.Named, StrengthGame.Lucky)));

        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 10, TwoSeats, new SeededRandom(5));

        Assert.True(StrengthGame.IsLucky(round.Strengths[0]));
        Assert.True(levers.Steered.Single() is { Goal: "named:lucky", Reached: true });
    }

    [Fact]
    public void A_named_hand_never_dealt_falls_back_to_the_strongest_and_says_so()
    {
        var game = new StrengthGame { LuckyEver = false };
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(14, 102, SetHandKind.Named, StrengthGame.Lucky)));

        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 11, TwoSeats, new SeededRandom(6));

        Assert.True(round.Strengths[1] > round.Strengths[0]);
        Assert.True(levers.Steered.Single() is { Goal: "named:lucky", Reached: false, Candidates: TableDealer.NamedCandidates });
    }

    [Fact]
    public void A_game_that_builds_no_named_hand_has_it_looked_for_among_the_deals_it_draws_as_before()
    {
        // StrengthGame builds nothing: the seam's default answers null, and the frame draws its deals — all 20,000 of them when none
        // holds the hand, as it always has.
        var game = new StrengthGame { LuckyEver = false };
        Assert.Null(((ISteerableDeal)game).DrawHolding(TwoSeats, new SeededRandom(1), 0, StrengthGame.Lucky));
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(17, 101, SetHandKind.Named, StrengthGame.Lucky)));

        new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 14, TwoSeats, new SeededRandom(11));

        Assert.Equal(TableDealer.NamedCandidates, game.Draws);
        Assert.True(levers.Steered.Single() is { Goal: "named:lucky", Reached: false, Candidates: TableDealer.NamedCandidates });
    }

    [Fact]
    public void A_named_hand_the_game_builds_is_never_looked_for_and_the_first_build_with_its_seat_on_top_is_played()
    {
        // The first build gives seat 0 the hand under seat 2's 9,000; the second puts it on top: the second is played, nothing drawn.
        var game = new BuildingGame(Lucky(5_007, 9_000), Lucky(8_007, 1_000), Lucky(9_007, 1_000));
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(18, 101, SetHandKind.Named, StrengthGame.Lucky)));

        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 15, TwoSeats, new SeededRandom(12));

        Assert.Equal([8_007, 1_000], round.Strengths);
        Assert.Equal((2, 0, 0), (game.Built, game.Draws, game.Deals));
        Assert.True(levers.Steered.Single() is { Lever: DealLever.SetHand, Goal: "named:lucky", Reached: true, Candidates: 2, SetHand.Id: 18 });
    }

    [Fact]
    public void A_named_hand_the_game_builds_never_on_top_is_its_first_build()
    {
        var game = new BuildingGame(Lucky(5_007, 9_000), Lucky(6_007, 9_000));
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(19, 101, SetHandKind.Named, StrengthGame.Lucky)));

        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 16, TwoSeats, new SeededRandom(13));

        Assert.Equal([5_007, 9_000], round.Strengths);
        Assert.Equal((TableDealer.SetHandCandidates, 0), (game.Built, game.Draws));
        Assert.True(levers.Steered.Single() is { Goal: "named:lucky", Reached: true, Candidates: TableDealer.SetHandCandidates });
    }

    [Fact]
    public void A_built_deal_without_its_named_hand_deals_the_games_own_round_and_steers_nothing()
    {
        // The game's fault: the frame does not play a deal that does not hold what the admin asked; the plain deal, as any steering
        // that throws.
        var game = new BuildingGame(Lucky(5_000, 1_000));
        var levers = new FixedLevers(new DealSteer(0, [0, 0], new SetHand(20, 101, SetHandKind.Named, StrengthGame.Lucky)));

        var round = new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 17, TwoSeats, new SeededRandom(14));

        Assert.IsType<StrengthRound>(round);
        Assert.Equal((1, 1), (game.Built, game.Deals));
        Assert.Empty(levers.Steered);
    }

    [Fact]
    public void A_set_hand_comes_before_the_bias()
    {
        var game = new StrengthGame();

        // The bias wants seat 0 on top; the set hand wants it at the bottom: the set hand wins.
        var levers = new FixedLevers(new DealSteer(100, [3, 0], new SetHand(15, 101, SetHandKind.Weakest, null)));
        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 12, TwoSeats, new SeededRandom(8));

        Assert.True(round.Strengths[0] < round.Strengths[1]);
        Assert.Equal(DealLever.SetHand, levers.Steered.Single().Lever);
    }

    [Fact]
    public void A_light_recovery_puts_the_recovering_bots_cards_on_top_at_every_deal_with_or_without_a_bias()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, new DealRecovery(RecoveryMode.Light, [2])));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(12);

        for (var deal = 0; deal < 200; deal++)
        {
            var strengths = ((StrengthRound)dealer.Deal(game, 1, deal, FourSeats, random)).Strengths;
            Assert.True(strengths[2] > strengths.Where((_, at) => at != 2).Max(), $"deal {deal}: {string.Join(',', strengths)}");
        }

        Assert.Equal(0, game.Deals);
        Assert.Equal(200, levers.Steered.Count);
        Assert.All(levers.Steered, steered => Assert.True(steered is { Lever: DealLever.Recovery, Goal: "recover:light", Reached: true, SetHand: null }));

        // The journal keeps the seats' own ranks: who was a bot, not who was helped.
        Assert.Equal([0, 2, 2, 2], levers.Steered[0].Seats.Select(seat => seat.Rank));
    }

    [Fact]
    public void A_strong_recovery_deals_its_deepest_loss_the_strongest_of_many_deals()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, new DealRecovery(RecoveryMode.Strong, [3, 1])));

        var top = ((StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 8, FourSeats, new SeededRandom(13))).Strengths;

        Assert.True(top[3] > top.Where((_, at) => at != 3).Max());
        Assert.True(top[3] > 950_000, $"{top[3]}");
        Assert.True(levers.Steered.Single() is { Lever: DealLever.Recovery, Goal: "recover:strong", Reached: true, Candidates: TableDealer.SetHandCandidates, SetHand: null });
    }

    [Fact]
    public void A_recovery_comes_after_a_set_hand_and_before_the_bias()
    {
        var game = new StrengthGame();

        // The bias wants seat 0 (TEST) on top, the recovery seat 1: the recovery wins.
        var overBias = new FixedLevers(new DealSteer(100, [3, 2], null, new DealRecovery(RecoveryMode.Light, [1])));
        var round = (StrengthRound)new TableDealer(overBias, NullLogger.Instance).Deal(game, 1, 14, TwoSeats, new SeededRandom(14));
        Assert.True(round.Strengths[1] > round.Strengths[0]);
        Assert.Equal(DealLever.Recovery, overBias.Steered.Single().Lever);

        // The levers never offer both; were they to, the set hand would come first.
        var underSetHand = new FixedLevers(new DealSteer(0, [0, 2], new SetHand(17, 101, SetHandKind.Weakest, null), new DealRecovery(RecoveryMode.Light, [0])));
        var weakest = (StrengthRound)new TableDealer(underSetHand, NullLogger.Instance).Deal(game, 1, 15, TwoSeats, new SeededRandom(15));
        Assert.True(weakest.Strengths[0] < weakest.Strengths[1]);
        Assert.Equal(DealLever.SetHand, underSetHand.Steered.Single().Lever);
    }

    /// <summary>A round given away (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F): the people's cards the strongest of the table, the journal's lever 4, and the table told so.</summary>
    [Fact]
    public void A_round_given_away_puts_the_person_on_top_says_so_and_is_written_down()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, null, new DealGive(100, Auto: false, Net: 0, LostInARow: 0, [0])));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(31);

        for (var deal = 0; deal < 100; deal++)
        {
            var strengths = ((StrengthRound)dealer.Deal(game, 1, deal, FourSeats, random, out var give)).Strengths;
            Assert.True(give);
            Assert.True(strengths[0] > strengths.Skip(1).Max(), $"deal {deal}: {string.Join(',', strengths)}");
        }

        Assert.All(levers.Steered, steered => Assert.True(steered is { Lever: DealLever.Give, Goal: "give", Reached: true, SetHand: null }));
    }

    [Fact]
    public void A_share_of_the_deals_is_given_away_and_the_rest_are_the_games_own()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, null, new DealGive(25, Auto: false, Net: 0, LostInARow: 0, [0])));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(32);
        var given = 0;

        for (var deal = 0; deal < 2_000; deal++)
        {
            dealer.Deal(game, 1, deal, FourSeats, random, out var give);
            given += give ? 1 : 0;
        }

        Assert.InRange(given, 400, 600);
        Assert.Equal(given, levers.Steered.Count);
        Assert.Equal(2_000 - given, game.Deals);
    }

    [Fact]
    public void A_person_well_ahead_on_the_day_is_given_nothing_where_the_share_follows_the_day()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2], null, null, new DealGive(100, Auto: true, Net: 40 * TwoSeats.Stake, LostInARow: 0, [0])));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(33);

        for (var deal = 0; deal < 200; deal++)
        {
            dealer.Deal(game, 1, deal, TwoSeats, random, out var give);
            Assert.False(give);
        }
    }

    [Fact]
    public void A_set_hand_and_a_recovery_come_before_a_round_given_away_and_it_before_the_bias()
    {
        var game = new StrengthGame();
        var always = new DealGive(100, Auto: false, Net: 0, LostInARow: 0, [0]);

        var underSetHand = new FixedLevers(new DealSteer(0, [0, 2], new SetHand(17, 102, SetHandKind.Strongest, null), null, always));
        new TableDealer(underSetHand, NullLogger.Instance).Deal(game, 1, 1, TwoSeats, new SeededRandom(34), out var bySetHand);
        Assert.False(bySetHand);
        Assert.Equal(DealLever.SetHand, underSetHand.Steered.Single().Lever);

        var underRecovery = new FixedLevers(new DealSteer(0, [0, 2], null, new DealRecovery(RecoveryMode.Light, [1]), always));
        new TableDealer(underRecovery, NullLogger.Instance).Deal(game, 1, 2, TwoSeats, new SeededRandom(35), out var byRecovery);
        Assert.False(byRecovery);
        Assert.Equal(DealLever.Recovery, underRecovery.Steered.Single().Lever);

        // The bias wants seat 1 (BOT) on top, the round given away seat 0: it is given away.
        var overBias = new FixedLevers(new DealSteer(100, [0, 2], null, null, always));
        var round = (StrengthRound)new TableDealer(overBias, NullLogger.Instance).Deal(game, 1, 3, TwoSeats, new SeededRandom(36), out var given);
        Assert.True(given);
        Assert.True(round.Strengths[0] > round.Strengths[1]);
        Assert.Equal(DealLever.Give, overBias.Steered.Single().Lever);
    }

    /// <summary>A round the bots play to win (§4.9, part F): the best hand at the table is never the person's, the others as they fall.</summary>
    [Fact]
    public void A_round_not_given_away_deals_the_strongest_cards_to_a_bot_and_is_written_down()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, null, new DealGive(0, Auto: false, Net: 0, LostInARow: 0, [0], WinDeals: true)));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(41);
        var seconds = 0;

        for (var deal = 0; deal < 200; deal++)
        {
            var strengths = ((StrengthRound)dealer.Deal(game, 1, deal, FourSeats, random, out var give)).Strengths;
            Assert.False(give);
            Assert.True(strengths[0] < strengths.Skip(1).Max(), $"deal {deal}: {string.Join(',', strengths)}");

            // Only the top is moved: the person is still dealt hands better than some bots'.
            seconds += strengths[0] > strengths.Skip(1).Min() ? 1 : 0;
        }

        Assert.True(seconds > 100, $"The person beat a bot's hand in only {seconds} deals of 200.");
        Assert.All(levers.Steered, steered => Assert.True(steered is { Lever: DealLever.Win, Goal: "win", Reached: true, SetHand: null }));
    }

    /// <summary>
    /// The same with a real game, Cào Rùa (docs/cong/go88/HOP-DONG-CAO-RUA.md §16 R7), whose end is the deal's alone — the tie's draws
    /// from the stock counted: read back from each round's own record, a round given away has the person as the rules' one winner, a
    /// round to win has a bot's seat among the winners and never the person's.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cao_rua_rounds_given_away_or_to_win_have_the_rules_winner_where_the_lever_puts_it(bool win)
    {
        var game = new global::Platform.GameHost.Games.CaoRua.CaoRuaGame();
        var seats = new DealRequest([new(0, 101), new(3, 102), new(5, 103), new(8, 104)], 1_000, Memory: null);
        var levers = new FixedLevers(new DealSteer(0, [0, 2, 2, 2], null, null, new DealGive(win ? 0 : 100, Auto: false, Net: 0, LostInARow: 0, [0], WinDeals: win)));
        var dealer = new TableDealer(levers, NullLogger.Instance);
        var random = new SeededRandom(win ? 43 : 44);
        var drawn = 0;

        for (var deal = 0; deal < 400; deal++)
        {
            var round = dealer.Deal(game, 1, deal, seats, random, out var give);
            Assert.Equal(!win, give);
            var record = ((IRecordedRound)round).RecordSoFar();
            var outcome = global::Games.CaoRua.RoundOutcome.Of(global::Games.CaoRua.RoundTranscript.Decode(record.Format, record.Bytes.Span).Deal);
            if (win)
            {
                Assert.DoesNotContain(0, outcome.Winners);
            }
            else
            {
                Assert.Equal([0], outcome.Winners);
            }

            drawn += outcome.ExtraRounds.IsEmpty ? 0 : 1;
        }

        // Rounds whose winner only the draws after a tie decided: the strength the levers go by counts them.
        Assert.True(drawn > 20, $"{drawn} rounds of 400 went to the draws.");
        Assert.Equal(400, levers.Steered.Count);
        Assert.All(levers.Steered, steered => Assert.True(steered is { Reached: true, SetHand: null } && steered.Lever == (win ? DealLever.Win : DealLever.Give)));
    }

    [Fact]
    public void The_admins_bias_comes_before_the_strongest_cards_of_a_round_not_given_away()
    {
        var game = new StrengthGame();

        // TEST first at the person's seat, by the admin's own lever: the person is dealt the top.
        var levers = new FixedLevers(new DealSteer(100, [3, 2], null, null, new DealGive(0, Auto: false, Net: 0, LostInARow: 0, [0], WinDeals: true)));
        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 1, TwoSeats, new SeededRandom(42), out var give);
        Assert.False(give);
        Assert.True(round.Strengths[0] > round.Strengths[1]);
        Assert.Equal(DealLever.Bias, levers.Steered.Single().Lever);
    }

    [Fact]
    public void Steering_that_throws_gives_nothing_away()
    {
        var game = new StrengthGame { StrengthThrows = true };
        var levers = new FixedLevers(new DealSteer(0, [0, 2], null, null, new DealGive(100, Auto: false, Net: 0, LostInARow: 0, [0])));

        new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 13, TwoSeats, new SeededRandom(9), out var give);

        Assert.False(give);
        Assert.Equal(1, game.Deals);
    }

    [Fact]
    public void Steering_that_throws_deals_the_games_own_round_and_steers_nothing()
    {
        var game = new StrengthGame { StrengthThrows = true };
        var levers = new FixedLevers(new DealSteer(100, [3, 0], new SetHand(16, 101, SetHandKind.Strongest, null)));

        var round = new TableDealer(levers, NullLogger.Instance).Deal(game, 1, 13, TwoSeats, new SeededRandom(9));

        Assert.IsType<StrengthRound>(round);
        Assert.Equal(1, game.Deals);
        Assert.Empty(levers.Steered);
    }

    [Fact]
    public void A_steered_deal_is_told_with_every_seat_its_player_its_rank_and_its_strength()
    {
        var game = new StrengthGame();
        var levers = new FixedLevers(new DealSteer(100, [3, 0], null));

        var round = (StrengthRound)new TableDealer(levers, NullLogger.Instance).Deal(game, tableId: 4, roundId: 812, TwoSeats, new SeededRandom(10));

        var steered = levers.Steered.Single();
        Assert.Equal(812, steered.RoundId);
        Assert.Equal(StrengthGame.Id, steered.GameId);
        Assert.Equal([new SteeredSeat(0, 101, 3, round.Strengths[0]), new SteeredSeat(2, 102, 0, round.Strengths[1])], steered.Seats);
    }

    /// <summary>The levers a test fixes: the same answer for every deal, and every steered deal kept.</summary>
    private sealed class FixedLevers(DealSteer? steer) : IDealLevers
    {
        public List<DealSteered> Steered { get; } = [];

        public DealSteer? SteerFor(int gameId, ImmutableArray<DealtSeat> seats) => steer;

        void IDealLevers.Steered(DealSteered steered) => Steered.Add(steered);

        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    /// <summary>A round that is nothing but each seat's strength, in the request's order.</summary>
    private sealed record StrengthRound(long[] Strengths) : ITableRound
    {
        public RoundStep Begin() => throw new NotSupportedException();

        public RoundStep Handle(int seat, long command, JsonObject body) => throw new NotSupportedException();

        public RoundStep Elapsed(ClockToken token) => throw new NotSupportedException();

        public bool MayLeave(int seat) => true;

        public SeatFrame ViewOf(int seat, TableSnapshot table, TimeSpan clockLeft) => throw new NotSupportedException();
    }

    /// <summary>A game whose deal draws one strength a seat (0 to 999,999) and names one hand: a strength ending in 007.</summary>
    private sealed class StrengthGame : ITableGame, ISteerableDeal
    {
        public const int Id = 99;
        public const string Lucky = "lucky";

        public int Deals { get; private set; }

        public bool LuckyEver { get; init; } = true;

        public bool StrengthThrows { get; init; }

        public int GameId => Id;

        public TableRules Rules { get; } = new([2, 4], [1_000], 2, new StartPolicy.OwnerStarts(), 1, 0, TimeSpan.FromSeconds(1), TableListing.PoolsWithPlayers);

        public IReadOnlySet<long> RoomCommands { get; } = FrozenSet<long>.Empty;

        public ImmutableArray<string> NamedHands { get; } = [Lucky];

        public static bool IsLucky(long strength) => strength % 1_000 == 7;

        public long HoldFor(long stake, int dealt) => stake;

        public string ParametersOf(DealRequest request) => "{}";

        public ITableRound Deal(DealRequest request, IRandomSource random)
        {
            Deals++;
            return Round(request, Draw(request, random));
        }

        public JsonArray Snapshot(TableSnapshot table) => [];

        public int Draws { get; private set; }

        public object Draw(DealRequest request, IRandomSource random)
        {
            Draws++;
            return request.Seats.ToDictionary(dealt => dealt.Seat, _ => (long)random.NextBelow(1_000_000));
        }

        public long Strength(object drawn, int seat) =>
            StrengthThrows ? throw new InvalidOperationException("A game's strength that breaks.") : ((Dictionary<int, long>)drawn)[seat];

        public bool Holds(object drawn, int seat, string named) => LuckyEver && named == Lucky && IsLucky(((Dictionary<int, long>)drawn)[seat]);

        public ITableRound Round(DealRequest request, object drawn) =>
            new StrengthRound([.. request.Seats.Select(dealt => ((Dictionary<int, long>)drawn)[dealt.Seat])]);
    }

    // A deal of TwoSeats: seat 0's strength, then seat 2's.
    private static Dictionary<int, long> Lucky(long first, long second) => new() { [0] = first, [2] = second };

    /// <summary>A <see cref="StrengthGame"/> that BUILDS its named hand: each build the next of <paramref name="builds"/>, the last one again and again.</summary>
    private sealed class BuildingGame(params Dictionary<int, long>[] builds) : ITableGame, ISteerableDeal
    {
        private readonly StrengthGame _game = new();

        public int Built { get; private set; }

        public int Draws => _game.Draws;

        public int Deals => _game.Deals;

        public int GameId => _game.GameId;

        public TableRules Rules => _game.Rules;

        public IReadOnlySet<long> RoomCommands => _game.RoomCommands;

        public ImmutableArray<string> NamedHands => _game.NamedHands;

        public long HoldFor(long stake, int dealt) => _game.HoldFor(stake, dealt);

        public string ParametersOf(DealRequest request) => _game.ParametersOf(request);

        public ITableRound Deal(DealRequest request, IRandomSource random) => _game.Deal(request, random);

        public JsonArray Snapshot(TableSnapshot table) => _game.Snapshot(table);

        public object Draw(DealRequest request, IRandomSource random) => _game.Draw(request, random);

        public long Strength(object drawn, int seat) => _game.Strength(drawn, seat);

        public bool Holds(object drawn, int seat, string named) => _game.Holds(drawn, seat, named);

        public ITableRound Round(DealRequest request, object drawn) => _game.Round(request, drawn);

        public object? DrawHolding(DealRequest request, IRandomSource random, int seat, string named) => builds[Math.Min(Built++, builds.Length - 1)];
    }
}
