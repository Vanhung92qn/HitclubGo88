using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.SamLoc.FoursOnly;
using Platform.GameHost.Games.SamLoc;
using Platform.GameHost.Tables;
using Platform.Protocol;
using Platform.Protocol.SamLoc;
using static Platform.GameHost.Tests.SamLoc.TestCards;
using static Platform.GameHost.Tests.SamLoc.TestTables;

namespace Platform.GameHost.Tests.SamLoc;

/// <summary>
/// The chop money of Sâm as the table is TOLD it: <c>703 fP.mX</c>, the price of the twos a play chopped times the stake
/// (docs/HOP-DONG-SAM-LOC.md §6). Seeded rounds of two to five seats, many of them dealt loaded with fours of a kind and
/// twos, are played through the real game class, and every 703 is read off its bytes in BOTH codecs the client speaks —
/// the JSON text and the MessagePack bytes, each decoded again. Each must say the same: no amount on a play that chopped
/// nothing and on a pass, and on a chop ten stakes for each two chopped ("Tứ Quý chém 2: Tính 10 lá", lc_sam.png; owner,
/// answer S8), worked out here from the cards on the table and not by the rules' price. Every chop is told so, but the
/// one that ends the round: that one shows in the result's nets alone.
/// </summary>
public sealed class SamLocChopAmountCorpusTests
{
    private const int Seed = 20_261_213;
    private const int Rounds = 1_500;

    // "Tứ Quý chém 2: Tính 10 lá": stakes for each two chopped.
    private const int StakesPerChoppedTwo = 10;

    private static readonly SamLocGame Game = new(SamLocVariants.FoursOnlyGameId, global::Platform.Protocol.Tables.TableWireKind.Sunwin);

    [Fact]
    public void Every_chop_a_703_tells_is_ten_stakes_a_two_in_json_and_in_messagepack_and_no_other_703_has_an_amount()
    {
        var random = new Random(Seed);
        var (twos, pairsOfTwos, endedByAChop, toldTwice, turns) = (0, 0, 0, 0, 0);
        for (var round = 0; round < Rounds; round++)
        {
            int[] seats = [.. Enumerable.Range(0, SamLocWire.MaximumPlayers).OrderBy(_ => random.Next()).Take(2 + random.Next(4)).Order()];
            var deal = round % 2 == 0 ? Loaded(seats, random) : RandomDeal(random, seats);
            if (InstantWins.Winner(deal) is not null)
            {
                continue;
            }

            var stake = Game.Rules.Stakes[random.Next(Game.Rules.Stakes.Length)];
            var played = PlayOut(deal, stake, random);
            twos += played.Twos;
            pairsOfTwos += played.PairsOfTwos;
            endedByAChop += played.EndedByAChop ? 1 : 0;
            toldTwice += played.ToldTwice;
            turns += played.Turns;
        }

        var said = $"{twos} twos and {pairsOfTwos} pairs of twos chopped, {endedByAChop} rounds ended by a chop, {toldTwice} amounts read in both codecs, {turns} 703s";
        TestContext.Current.TestOutputHelper?.WriteLine(said);
        // The run of c6367e98: 552 twos and 60 pairs of twos chopped, 41 rounds ended by a chop, 58,908 703s.
        Assert.True(twos >= 330 && pairsOfTwos >= 36 && endedByAChop >= 20 && turns >= 35_000, said);
        Assert.Equal(twos + pairsOfTwos - endedByAChop, toldTwice);
    }

    /// <summary>One seat holds a four of a kind (or two) and another one twos (or a pair of them); the rest is dealt at random.</summary>
    private static Deal Loaded(int[] seats, Random random)
    {
        var order = seats.OrderBy(_ => random.Next()).ToArray();
        var (chopper, baiter) = (order[0], order[1]);
        var twoFours = random.Next(2) == 0;
        int[] ranks = [.. Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank + 1).OrderBy(_ => random.Next()).Take(twoFours ? 2 : 1)];
        var set = ranks.Aggregate(CardSet.Empty, (cards, rank) => cards.Union(CardSet.AllOfRank(rank)));
        var bait = CardSet.Of([.. CardSet.AllOfRank(Card.TwoRank).OrderBy(_ => random.Next()).Take(twoFours ? 2 : 1 + random.Next(2))]);
        var hands = seats.ToDictionary(seat => seat, seat => seat == chopper ? set : seat == baiter ? bait : CardSet.Empty);
        Card[] free = [.. CardSet.FullDeck.Except(set).Except(bait).OrderBy(_ => random.Next())];
        var next = 0;
        foreach (var seat in seats)
        {
            while (hands[seat].Count < Deal.HandSize)
            {
                hands[seat] = hands[seat].Union(CardSet.Of(free[next++]));
            }
        }

        return new Deal(seats.Select(seat => new SeatHand(seat, hands[seat])), seats[random.Next(seats.Length)]);
    }

    /// <summary>
    /// One round through the game class: every seat says "Không Sâm" while the deal animation runs, the play opens when it
    /// ends, then every move a seeded player makes for the seat to act — told by the game, and read off its bytes.
    /// </summary>
    private static Played PlayOut(Deal deal, long stake, Random random)
    {
        var step = Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal, stake), new DealingSource(deal)).Begin());
        var clock = Assert.IsType<ClockRequest.For>(step.Clock);
        var shadow = Round.Start(deal, FoursOnlyRules.Rules).State;
        foreach (var hand in deal.Hands)
        {
            step = Assert.IsType<RoundStep.Moved>(step.Next.Handle(hand.Seat, SamLocWire.Declare, Answer(declare: false)));
            shadow = Round.Answer(shadow, hand.Seat, declare: false).State;
            clock = step.Clock as ClockRequest.For ?? clock;
        }

        step = Assert.IsType<RoundStep.Moved>(step.Next.Elapsed(clock.Token));
        shadow = Round.OpenPlay(shadow).State;
        Assert.Equal(shadow.TurnSeat, Assert.IsType<ClockRequest.For>(step.Clock).Seat);

        var played = new Played();
        while (!shadow.IsFinished)
        {
            var seat = shadow.TurnSeat!.Value;
            var onTable = shadow.OnTable;
            var move = Choose(shadow, random);
            var taken = Round.Apply(shadow, seat, move);
            Assert.True(taken.Accepted, $"The chooser made a move the rules refuse: {taken.Refusal}.");
            shadow = taken.State;
            step = Assert.IsType<RoundStep.Moved>(move.IsPass ? step.Next.Handle(seat, SamLocWire.Pass, Pass()) : step.Next.Handle(seat, SamLocWire.Play, Play(Codes(move.Cards))));

            // What the table must be told of a chop: ten stakes a two on the table — on the play's own 703 unless the play
            // ended the round, which has no 703.
            long? expected = null;
            if (taken.Chop is not null)
            {
                var chopped = onTable!.Cards.CountOfRank(Card.TwoRank);
                Assert.Equal(onTable.Length, chopped);
                played.Twos += chopped == 1 ? 1 : 0;
                played.PairsOfTwos += chopped == 2 ? 1 : 0;
                played.EndedByAChop = shadow.IsFinished;
                expected = shadow.IsFinished ? null : (long)StakesPerChoppedTwo * chopped * stake;
            }

            if (shadow.IsFinished)
            {
                Assert.Empty(step.Tell);
                Assert.NotNull(step.Finished);
                break;
            }

            var told = Assert.IsType<Narration.Public>(Assert.Single(step.Tell)).Frame.ToWire();
            var inJson = WireCodec.DecodeJson(WireCodec.EncodeJson(told))![1]!.AsObject();
            var inMessagePack = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(told))![1]!.AsObject();
            foreach (var body in new[] { inJson, inMessagePack })
            {
                Assert.Equal(SamLocWire.Turn, (long)body["cmd"]!);
                Assert.Equal(expected, body["fP"]!["mX"] is { } amount ? (long?)amount : null);
            }

            played.Turns++;
            played.ToldTwice += expected is null ? 0 : 1;
        }

        return played;
    }

    // A four of a kind, or two, on twos four times in five; a lead of the seat's twos alone one time in three; else a pass
    // about one time in three when allowed, else any play the rules take (TestCards.LegalPlays: every subset offered). A
    // seat keeps its fours of a kind whole for a chop while it has anything else to play, so that some rounds end on one.
    private static Move Choose(SamLocRoundState state, Random random)
    {
        var hand = state.HandOf(state.TurnSeat!.Value);
        var fours = Enumerable.Range(Card.LowestRank, Card.RankCount).Where(rank => hand.CountOfRank(rank) == Card.SuitCount)
            .Aggregate(CardSet.Empty, (cards, rank) => cards.Union(CardSet.AllOfRank(rank)));
        var legal = LegalPlays(state);
        var keeping = legal.Where(cards => !cards.Overlaps(fours)).ToList();
        var plays = keeping.Count > 0 && random.Next(10) != 0 ? keeping : legal;
        if (state.OnTable is { } onTable && onTable.Cards.CountOfRank(Card.TwoRank) == onTable.Length)
        {
            var chops = legal.Where(cards => Combination.Classify(cards)?.Kind is CombinationKind.FourOfAKind or CombinationKind.TwoFoursOfAKind).ToList();
            if (chops.Count > 0 && random.Next(5) != 0)
            {
                return Move.Play(chops[random.Next(chops.Count)]);
            }
        }

        if (state.OnTable is null && random.Next(3) == 0)
        {
            var ofTwos = plays.Where(cards => cards.CountOfRank(Card.TwoRank) == cards.Count).OrderByDescending(cards => cards.Count).ToList();
            if (ofTwos.Count > 0)
            {
                return Move.Play(ofTwos[0]);
            }
        }

        return state.OnTable is not null && (plays.Count == 0 || random.Next(100) < 35) ? Move.Pass : Move.Play(plays[random.Next(plays.Count)]);
    }

    private sealed class Played
    {
        public int Twos { get; set; }

        public int PairsOfTwos { get; set; }

        public bool EndedByAChop { get; set; }

        public int ToldTwice { get; set; }

        public int Turns { get; set; }
    }
}
