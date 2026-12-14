using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.SamLoc.FoursOnly;
using Games.SamLoc.PairStraights;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Tables;
using static Platform.GameHost.Tests.SamLoc.TestCards;
using static Platform.GameHost.Tests.SamLoc.TestTables;
using SamRound = Games.SamLoc.Round;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// The Hitclub and Go88 version of Sâm Lốc (2002, <see cref="PairStraightsRules"/>) at the same tables as Sunwin's: held, played,
/// settled and recorded under its own rules; the plays its client never sends refused as any play that does not beat; each chop's
/// 703 carrying what the chop moves — a chain's whole price where the chain is paid to its last chopper —; and its bots reading
/// that chain from those public 703s.
/// </summary>
public sealed partial class SamLocGameTests
{
    private static readonly SamLocGame HitGo = new(SamLocVariants.PairStraightsGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

    // Seat 0 leads four sevens, seat 1 chops them with four pairs in a row and goes out on two singles seat 0 lets by — the second
    // with seat 1 down to one card, so seat 0, the gatekeeper, pays ("Báo 1").
    private static readonly Deal FourPairsOnAFour = DealOf(
        firstSeat: 0,
        "7s 7c 7d 7h 9s Jc Kd Ah 2d 10h",
        "3h 3d 4h 4d 5h 5d 6h 6d 8c Qs");

    private static Run BegunAt(SamLocGame game, Deal deal, long stake = 1_000) =>
        new(Assert.IsType<RoundStep.Moved>(game.Deal(Request(deal, stake, memory: null), new DealingSource(deal)).Begin()));

    // Every seat of the deal declines, and the deal animation ends: the play is open.
    private static Run Opened(Run run, Deal deal)
    {
        foreach (var hand in deal.Hands)
        {
            run.Does(hand.Seat, Answer(declare: false));
        }

        run.Elapses();
        return run;
    }

    [Fact]
    public void Each_version_is_held_for_the_most_its_own_prices_can_cost_and_an_id_no_version_has_is_refused()
    {
        Assert.Equal((SamLocVariants.PairStraightsGameId, PairStraightsRules.DefaultRakeBasisPoints), (HitGo.GameId, HitGo.Rules.RakeBasisPoints));
        var hitGo = new Dictionary<int, long> { [2] = 55, [3] = 70, [4] = 85, [5] = 100 };
        var sunwin = new Dictionary<int, long> { [2] = 45, [3] = 60, [4] = 75, [5] = 90 };
        foreach (var stake in HitGo.Rules.Stakes)
        {
            foreach (var dealt in hitGo.Keys)
            {
                Assert.Equal(hitGo[dealt] * stake, HitGo.HoldFor(stake, dealt));
                Assert.Equal(sunwin[dealt] * stake, Game.HoldFor(stake, dealt));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new SamLocGame(3, global::Platform.Protocol.Tables.TableWireKind.Sunwin));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SamLocBotGame(SamLocVariants.PairStraightsGameId + 1));
        Assert.Equal(SamLocVariants.PairStraightsGameId, new SamLocBotGame(SamLocVariants.PairStraightsGameId).GameId);
    }

    [Fact]
    public void The_hitclub_versions_deal_goes_out_weakest_first_for_its_client_lays_a_hand_out_as_it_comes()
    {
        // The gen-B client sorts no dealt hand (CardSet.setListGameCard, T602/CardSet.ts:238-294, places the cards as they come):
        // 3 … K, A, 2, and ♠ ♣ ♦ ♥ in a rank, written out, not computed from the same order the frame is built with.
        var begun = BegunAt(HitGo, FourPairsOnAFour).Last;
        var told = Assert.IsType<Narration.Private>(begun.Tell[0]);
        Assert.Equal(0, told.Frame.Seat);
        Assert.Equal("""{"cmd":700,"cs":[24,25,26,27,32,39,41,50,3,6],"lpi":["1001","1002"]}""", Body(told.Frame.ToWire()));
    }

    [Fact]
    public void A_round_of_the_hitclub_version_is_played_and_recorded_under_its_rules_and_sunwins_tables_refuse_its_plays()
    {
        var run = Opened(BegunAt(HitGo, FourPairsOnAFour), FourPairsOnAFour);
        run.Does(0, Play("7s 7c 7d 7h"));

        // Four pairs in a row chop the four: its price, ten cards, on the chop's 703.
        Assert.Equal(
            $$$"""{"cmd":703,"fP":{"uid":"1002","pS":1,"dCs":{{{Wire("3h 3d 4h 4d 5h 5d 6h 6d")}}},"mX":10000},"tP":{"uid":"1001"}}""",
            Told(Assert.Single(run.Does(1, Play("3h 3d 4h 4d 5h 5d 6h 6d")).Tell)));
        run.Does(0, Pass());
        run.Does(1, Play("8c"));
        run.Does(0, Pass());
        var end = Assert.IsType<RoundEnd>(run.Does(1, Play("Qs")).Finished);

        // The record plays again under the version's rules to the same end — and under Sunwin's not at all.
        var transcript = SamLocRoundTranscript.Decode(end.Record.Format, end.Record.Bytes.Span);
        var replayed = transcript.Replay(SamLocVariants.Of(SamLocVariants.PairStraightsGameId).Rules);
        Assert.Equal((RoundEnding.GatekeeperPays, 1), (replayed.Outcome!.Ending, replayed.Outcome.FinisherSeat));
        Assert.Throws<InvalidOperationException>(() => transcript.Replay(FoursOnlyRules.Rules));

        // At Sunwin's table the same four pairs are no play.
        var sunwin = Opened(BegunAt(Game, FourPairsOnAFour), FourPairsOnAFour);
        sunwin.Does(0, Play("7s 7c 7d 7h"));
        Assert.Equal(SamLocWords.BadPlay, sunwin.Refused(1, Play("3h 3d 4h 4d 5h 5d 6h 6d")));
    }

    // Seat 1 chops what seat 0 leads, seat 2 chops that chop: a four with four pairs in a row, then higher four pairs at Hitclub's
    // and Go88's tables (three pairs in a row chop no two there: only a four does). At Sunwin's a four chops the two, and a higher
    // four beats that four for nothing: nothing chops a chop there.
    private static readonly Deal PairsOnPairsOnAFour = DealOf(
        firstSeat: 0,
        "7s 7c 7d 7h 9s Jc Kd Ah 2d 10h",
        "3h 3d 4h 4d 5h 5d 6h 6d 8c Qs",
        "8h 8d 9h 9d 10s 10d Jh Jd Qc Kc");

    private static readonly Deal FourOnAFourOnATwo = DealOf(
        firstSeat: 0,
        "2s 9h Jh Kc 7d 10c Qd Ad 8s 5c",
        "3h 3d 3s 3c 5h 5d Kd Jc 9c 10h",
        "6h 6d 6s 6c 8h 8d 9s 9d Qs Ah");

    [Fact]
    public void Four_pairs_in_a_row_on_four_pairs_that_chopped_a_four_say_they_move_the_fours_price_though_the_play_they_chop_costs_nothing()
    {
        var rules = PairStraightsRules.Rules;
        Assert.Equal(0, rules.ChopPriceInCards(rules.Classify(Cards("3h 3d 4h 4d 5h 5d 6h 6d"))!));
        var run = Opened(BegunAt(HitGo, PairsOnPairsOnAFour), PairsOnPairsOnAFour);
        run.Does(0, Play("7s 7c 7d 7h"));
        Assert.Equal(
            $$$"""{"cmd":703,"fP":{"uid":"1002","pS":1,"dCs":{{{Wire("3h 3d 4h 4d 5h 5d 6h 6d")}}},"mX":10000},"tP":{"uid":"1003"}}""",
            Told(Assert.Single(run.Does(1, Play("3h 3d 4h 4d 5h 5d 6h 6d")).Tell)));

        // The chain is paid to its last chopper: the four's ten cards, though the four pairs it chops cost nothing.
        Assert.Equal(
            $$$"""{"cmd":703,"fP":{"uid":"1003","pS":1,"dCs":{{{Wire("8h 8d 9h 9d 10s 10d Jh Jd")}}},"mX":10000},"tP":{"uid":"1001"}}""",
            Told(Assert.Single(run.Does(2, Play("8h 8d 9h 9d 10s 10d Jh Jd")).Tell)));
    }

    [Fact]
    public void A_sunwin_bot_reads_no_chain_where_each_chop_is_paid_on_its_own_and_one_of_the_hitclub_version_reads_it()
    {
        foreach (var (game, rules, deal, plays) in new (SamLocGame, SamLocRules, Deal, string[])[]
        {
            (Game, FoursOnlyRules.Rules, FourOnAFourOnATwo, ["2s", "3h 3d 3s 3c", "6h 6d 6s 6c"]),
            (HitGo, PairStraightsRules.Rules, PairsOnPairsOnAFour, ["7s 7c 7d 7h", "3h 3d 4h 4d 5h 5d 6h 6d", "8h 8d 9h 9d 10s 10d Jh Jd"]),
        })
        {
            // The bot as the table's bot game seats it: its rules are those of the game's version.
            var bot = Assert.IsType<SamLocBotPlayer>(new SamLocBotGame(game.GameId).NewPlayer(PlayerAt(2), CardBotSkill.Baseline, buyIn: 100_000));
            var run = BegunAt(game, deal);
            Tell(bot, 2, run.Last);
            foreach (var hand in deal.Hands)
            {
                Tell(bot, 2, run.Does(hand.Seat, Answer(declare: false)));
            }

            Tell(bot, 2, run.Elapses());
            var read = new List<int>();
            for (var seat = 0; seat < plays.Length; seat++)
            {
                Tell(bot, 2, run.Does(seat, Play(plays[seat])));
                var chain = bot.MemoryNow().ChopChain;
                read.Add(chain.IsDefault ? 0 : chain.Length);
            }

            // A chain is told only where it is paid to its last chopper; at Sunwin's, where each chop is paid on its own, never.
            Assert.Equal(rules.ChainedChops == ChainedChopPayee.LastChopper ? [0, 1, 2] : [0, 0, 0], read);
        }
    }

    [Theory]
    [InlineData("3h 3d 4h 4d 5h 5d 6h 6d 9c Jd", "3h 3d 4h 4d 5h 5d 6h 6d", MoveRefusal.FourPairStraightFromTheTablesLowestPair)]
    [InlineData("Qh Qd Kh Kd Ah Ad 2h 2d 9c Jd", "Qh Qd Kh Kd Ah Ad 2h 2d", MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs)]
    [InlineData("Kh Kd Ah Ad 2h 2d 6h 9c Jd 10d", "Kh Kd Ah Ad 2h 2d", MoveRefusal.ThreePairStraightWithTwos)]
    public void The_plays_the_gen_b_client_never_sends_are_refused_as_any_play_that_does_not_beat(string hand, string play, MoveRefusal named)
    {
        // Three pairs in a row from the three on the table, and the play its client hides: the rules refuse it by name.
        var deal = DealOf(firstSeat: 0, "3s 3c 4s 4c 5s 5c 9h Jh Kc 7d", hand);
        var state = SamRound.Start(deal, PairStraightsRules.Rules).State;
        state = SamRound.Answer(SamRound.Answer(state, 0, false).State, 1, false).State;
        state = SamRound.Apply(SamRound.OpenPlay(state).State, 0, Move.Play(Cards("3s 3c 4s 4c 5s 5c"))).State;
        Assert.Equal(named, SamRound.Check(state, 1, Move.Play(Cards(play))));

        // The table answers it with the words of any play that does not beat.
        var run = Opened(BegunAt(HitGo, deal), deal);
        run.Does(0, Play("3s 3c 4s 4c 5s 5c"));
        Assert.Equal(SamLocWords.BadPlay, run.Refused(1, Play(play)));
    }

    /// <summary>
    /// Random rounds rich in bombs at 2–5 seats: every chop's 703 carries what the chop moves — under the chain paid to its last
    /// chopper, the whole chain's price; nothing (no <c>mX</c>) for a chop that moves nothing —, so that adding them up for each seat
    /// comes to its chop lines at the settlement; and a bot of the version reads, from the frames its seat is told alone, the chain
    /// the round holds after every move.
    /// </summary>
    [Theory]
    [InlineData(2, 150)]
    [InlineData(3, 150)]
    [InlineData(4, 120)]
    [InlineData(5, 100)]
    public void Each_chops_703_carries_what_it_moves_and_the_bots_read_the_chain_from_the_public_frames(int seats, int rounds)
    {
        const long stake = 1_000;
        var rules = PairStraightsRules.Rules;
        var random = new Random(20261216 + seats);
        var (settled, chained, free, compared) = (0, 0, 0, 0);
        for (var round = 0; round < rounds; round++)
        {
            var deal = BombDeal(seats, random);
            var state = SamRound.Start(deal, rules).State;
            if (state.IsFinished)
            {
                continue;
            }

            foreach (var hand in deal.Hands)
            {
                state = SamRound.Answer(state, hand.Seat, false).State;
            }

            state = SamRound.OpenPlay(state).State;
            var watcher = random.Next(seats);
            var bot = new SamLocBotPlayer(PlayerAt(watcher), rules, new BaselineBrain(rules), new CryptoShuffleSource());
            var run = BegunAt(HitGo, deal, stake);
            Tell(bot, watcher, run.Last);
            foreach (var hand in deal.Hands)
            {
                Tell(bot, watcher, run.Does(hand.Seat, Answer(declare: false)));
            }

            Tell(bot, watcher, run.Elapses());
            var moved = new long[seats];
            for (var moves = 0; !state.IsFinished; moves++)
            {
                Assert.True(moves < 300, "A round that does not end.");
                var seat = state.TurnSeat!.Value;
                var move = ChopFirst(state, rules, random);
                var choppedSeat = state.OnTableSeat;
                var result = SamRound.Apply(state, seat, move);
                Assert.True(result.Accepted, $"round {round}: seat {seat} {move} refused with {result.Refusal}");
                var step = run.Does(seat, move.IsPass ? Pass() : Play(Codes(move.Cards)));
                Tell(bot, watcher, step);
                state = result.State;

                // What the chop's 703 says it moves, from the seat that played the play chopped to the chopper.
                var amount = step.Tell.OfType<Narration.Public>().Select(told => told.Frame.ToWire()[1]!["fP"]?["mX"]).SingleOrDefault(node => node is not null);
                if (result.Chop is { } chop)
                {
                    chained += chop.ChopsAChop ? 1 : 0;
                    free += amount is null ? 1 : 0;
                    var value = amount?.GetValue<long>() ?? 0;
                    moved[seat] += value;
                    moved[choppedSeat!.Value] -= value;
                }
                else
                {
                    Assert.Null(amount);
                }

                // The bot's chain is the round's, after every move, read from the frames its seat was told.
                if (!state.IsFinished)
                {
                    var expected = ChainOf(state).Select(link => new ChoppedPlay(link.ChoppedSeat == watcher ? null : PlayerAt(link.ChoppedSeat), link.Chopped));
                    var read = bot.MemoryNow().ChopChain;
                    Assert.Equal(expected, read.IsDefault ? [] : read);
                    compared++;
                }
            }

            var lines = Settlement.Settle(state.Outcome!, stake, PairStraightsRules.DefaultRakeBasisPoints).Seats.ToDictionary(line => line.Seat);
            foreach (var hand in deal.Hands)
            {
                var line = lines[hand.Seat];
                var chops = line.Receives.Where(l => l.Reason == SettlementReason.ChopReceived).Sum(l => l.Amount)
                    - line.Owes.Where(l => l.Reason == SettlementReason.ChopPaid).Sum(l => l.Amount);
                Assert.True(chops == moved[hand.Seat], $"round {round}, seat {hand.Seat}: the 703s moved {moved[hand.Seat]}, the settlement {chops}");
            }

            settled++;
        }

        // Two seats chain a chop rarely: one seat chops, the other chops back.
        Assert.True(settled > rounds / 2 && chained > (seats == 2 ? 0 : 10) && free > 10 && compared > 1_000, $"{settled} rounds, {chained} chops of a chop, {free} chops that moved nothing, {compared} chains compared");
    }

    // The frames the watching seat is told of a step: those to everybody and its own.
    private static void Tell(SamLocBotPlayer bot, int watcher, RoundStep.Moved step)
    {
        foreach (var told in step.Tell)
        {
            var frame = told switch
            {
                Narration.Public all => all.Frame.ToWire(),
                Narration.Private own when own.Frame.Seat == watcher => own.Frame.ToWire(),
                _ => null,
            };
            if (frame is not null)
            {
                bot.Read((JsonArray)JsonNode.Parse(frame.ToJsonString())!);
            }
        }
    }

    // The chops of the chain the play on the table ends, first to last.
    private static List<Chop> ChainOf(SamLocRoundState state)
    {
        var chain = new List<Chop>();
        for (var i = state.Chops.Length - 1; state.OnTableIsAChop && i >= 0; i--)
        {
            chain.Insert(0, state.Chops[i]);
            if (!state.Chops[i].ChopsAChop)
            {
                break;
            }
        }

        return chain;
    }

    // A chop when there is one, a single two or a bomb half the time otherwise, else a pass or any play the rules take.
    private static Move ChopFirst(SamLocRoundState state, SamLocRules rules, Random random)
    {
        var seat = state.TurnSeat!.Value;
        var plays = new HandAnalysis(state.HandOf(seat), rules).Legal(state.OnTable)
            .Select(play => Move.Play(play.Cards))
            .Where(move => SamRound.Check(state, seat, move) is null)
            .ToList();
        var chops = state.OnTable is { } onTable ? plays.FindAll(move => rules.IsChopOf(rules.Classify(move.Cards)!, onTable)) : [];
        if (chops.Count > 0 && random.Next(10) < 9)
        {
            return chops[random.Next(chops.Count)];
        }

        var bombs = plays.FindAll(move => rules.ChopPriceInCards(rules.Classify(move.Cards)!) is not null);
        if (bombs.Count > 0 && random.Next(2) == 0)
        {
            return bombs[random.Next(bombs.Count)];
        }

        var pass = state.OnTable is not null && SamRound.Check(state, seat, Move.Pass) is null;
        return pass && (plays.Count == 0 || random.Next(3) == 0) ? Move.Pass : plays[random.Next(plays.Count)];
    }

    // Every seat a bomb — a four, three or four pairs in a row — and most a two; the rest at random.
    private static Deal BombDeal(int seats, Random random)
    {
        var free = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToList();
        var hands = new List<Card>[seats];
        for (var seat = 0; seat < seats; seat++)
        {
            hands[seat] = [];
            var kind = random.Next(3);
            var length = kind == 0 ? 1 : kind + 2;
            var low = Card.LowestRank + random.Next(Card.TwoRank - Card.LowestRank - length + 2);
            var bomb = kind == 0
                ? free.Where(card => card.Rank == low).ToList()
                : [.. Enumerable.Range(low, length).SelectMany(rank => free.Where(card => card.Rank == rank).Take(2))];
            if (bomb.Count == (kind == 0 ? 4 : length * 2))
            {
                hands[seat].AddRange(bomb);
                free.RemoveAll(bomb.Contains);
            }

            if (random.Next(3) > 0 && free.FirstOrDefault(card => card.Rank == Card.TwoRank) is { Rank: Card.TwoRank } two)
            {
                hands[seat].Add(two);
                free.Remove(two);
            }
        }

        for (var seat = 0; seat < seats; seat++)
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                var at = random.Next(free.Count);
                hands[seat].Add(free[at]);
                free.RemoveAt(at);
            }
        }

        return new Deal(hands.Select((hand, seat) => new SeatHand(seat, CardSet.Of([.. hand]))), random.Next(seats));
    }
}
