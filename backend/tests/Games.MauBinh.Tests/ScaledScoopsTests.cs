using System.Collections.Immutable;
using Games.MauBinh.FlatScoops;
using Games.MauBinh.ScaledScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

/// <summary>
/// The money of the Go88 version (docs/cong/SO-LUAT-NHOM-A.md §13.3): the help image's row bonuses, "Sập Hầm" and "Sập Làng"
/// by what the rows lost, "Binh Lủng" by what the other seat's rows are worth, and the hold that follows: 144 chi from each
/// other seat. Its "Binh Lủng" itself is held to the Go88 client by <see cref="Go88ClientOracleTests"/>.
/// </summary>
public sealed class ScaledScoopsTests
{
    // Thirteen cards with a royal flush and A-2-3-4-5 of one suit: both 558 to the clients. Sunwin's rules lay the royal flush
    // in the middle, which the Go88 client calls "Binh lủng" (§13.1); Go88's lay it in "Chi 1", and score the ace-to-five 549
    // (the help image's lowest straight flush, ScaledScoopsRules.AceLowStraightFlushMark).
    private const string TwoStraightFlushes = "As 2s 3s 4s 5s Ah Kh Qh Jh Th 9d 7c 6d";

    private static readonly int[] AceToFiveRanks = [Card.AceRank, 2, 3, 4, 5];
    private static readonly int[] OddRanks = [7, 9, 11];

    /// <summary>What Go88 pays for each round built by hand, worked out from its rules (§13.3).</summary>
    private static readonly ImmutableDictionary<string, string> Expected = new Dictionary<string, string>
    {
        // The bonus row wins its own bonus — "Chi 1" four of a kind 8, straight flush 10; middle full house 4, four of a kind 16,
        // straight flush 20; three-card triple 6 — and the two rows lost are 1 each.
        ["bonus: Chi 1 four of a kind"] = "0: 8 / -1 / -1 | sh 0 sl 0 rp 0 = 6; 1: -8 / 1 / 1 | sh 0 sl 0 rp 0 = -6",
        ["bonus: Chi 1 straight flush"] = "0: 10 / -1 / -1 | sh 0 sl 0 rp 0 = 8; 1: -10 / 1 / 1 | sh 0 sl 0 rp 0 = -8",
        ["bonus: middle full house"] = "0: -1 / 4 / -1 | sh 0 sl 0 rp 0 = 2; 1: 1 / -4 / 1 | sh 0 sl 0 rp 0 = -2",
        ["bonus: middle four of a kind"] = "0: 8 / 16 / -1 | sh 0 sl 0 rp 0 = 23; 1: -8 / -16 / 1 | sh 0 sl 0 rp 0 = -23",

        // Seat 1's royal flush in "Chi 1" takes its own 10.
        ["bonus: middle straight flush"] = "0: -10 / 20 / -1 | sh 0 sl 0 rp 0 = 9; 1: 10 / -20 / 1 | sh 0 sl 0 rp 0 = -9",
        ["bonus: three-card row triple"] = "0: -1 / -1 / 6 | sh 0 sl 0 rp 0 = 4; 1: 1 / 1 / -6 | sh 0 sl 0 rp 0 = -4",

        ["rows: a tied row"] = "0: -1 / 0 / -1 | sh 0 sl 0 rp 0 = -2; 1: 1 / 0 / 1 | sh 0 sl 0 rp 0 = 2",

        // Without a bonus the rows lost are 3: "Sập Hầm" 3 and "Sập Làng" 6, Sunwin's numbers.
        ["rows: sap ham"] = "0: 1 / 1 / 1 | sh 3 sl 0 rp 0 = 6; 1: -1 / -1 / -1 | sh -3 sl 0 rp 0 = -6",
        ["rows: sap lang"] =
            "0: 1 1 / 1 1 / 1 1 | sh 6 sl 12 rp 0 = 24; 1: -1 -1 / -1 1 / -1 -1 | sh -3 sl -6 rp 0 = -13; 2: -1 1 / -1 -1 / -1 1 | sh -3 sl -6 rp 0 = -11",
        ["rows: scoop one of two"] =
            "0: 1 1 / 1 1 / 1 -1 | sh 3 sl 0 rp 0 = 7; 1: -1 -1 / -1 1 / -1 -1 | sh -3 sl 0 rp 0 = -7; 2: -1 1 / -1 -1 / 1 1 | sh 0 sl 0 rp 0 = 0",

        // Rows 8 + 4 + 6 = 18, and "Sập Hầm" the same 18.
        ["rows: sap ham with bonuses"] = "0: 8 / 4 / 6 | sh 18 sl 0 rp 0 = 36; 1: -8 / -4 / -6 | sh -18 sl 0 rp 0 = -36",

        // Seat 0 takes 18 by rows, 18 and 36 from each: 72 each. Seat 2 scoops seat 1 by three rows of 1: 3 and 3.
        ["rows: sap lang with bonuses"] =
            "0: 8 8 / 4 4 / 6 6 | sh 36 sl 72 rp 0 = 144; 1: -8 -1 / -4 -1 / -6 -1 | sh -21 sl -36 rp 0 = -78; 2: -8 1 / -4 1 / -6 1 | sh -15 sl -36 rp 0 = -66",

        // Seat 0: rows 10 + 20 + 6 = 36, 36 and 72 from each of three: 144 each, the hold. Seat 1 scoops seats 2 and 3 with a
        // middle full house (1 + 4 + 1, and as much again), seat 2 scoops seat 3 the same way.
        ["rows: the hold"] =
            "0: 10 10 10 / 20 20 20 / 6 6 6 | sh 108 sl 216 rp 0 = 432; 1: -10 1 1 / -20 4 4 / -6 1 1 | sh -24 sl -72 rp 0 = -120; "
            + "2: -10 -1 1 / -20 -4 4 / -6 -1 1 | sh -36 sl -72 rp 0 = -144; 3: -10 -1 -1 / -20 -4 -4 / -6 -1 -1 | sh -48 sl -72 rp 0 = -168",

        // The same as "sap lang"; the foul pays each seat twice its rows, 2 × 3, and is in nobody's scoop.
        ["rows: sap lang beside a foul"] =
            "0: 1 1 0 / 1 1 0 / 1 1 0 | sh 6 sl 12 rp 6 = 30; 1: -1 -1 0 / -1 1 0 / -1 -1 0 | sh -3 sl -6 rp 6 = -7; "
            + "2: -1 1 0 / -1 -1 0 / -1 1 0 | sh -3 sl -6 rp 6 = -5; 3 F: 0 0 0 / 0 0 0 / 0 0 0 | sh 0 sl 0 rp -18 = -18",

        // Naturals.Payout, the family's: 8, 8, 8, 10, 30, 50, 100.
        ["natural: three straights"] = "0 ThreeStraights: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: three flushes"] = "0 ThreeFlushes: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: six pairs"] = "0 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: five pairs and a triple"] = "0 FivePairsAndTriple: 0 / 0 / 0 | sh 0 sl 0 rp 10 = 10; 1: 0 / 0 / 0 | sh 0 sl 0 rp -10 = -10",
        ["natural: one colour"] = "0 OneColor: 0 / 0 / 0 | sh 0 sl 0 rp 30 = 30; 1: 0 / 0 / 0 | sh 0 sl 0 rp -30 = -30",
        ["natural: dragon"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["natural: dragon of one suit"] = "0 DragonOneSuit: 0 / 0 / 0 | sh 0 sl 0 rp 100 = 100; 1: 0 / 0 / 0 | sh 0 sl 0 rp -100 = -100",

        ["pair: a higher Mau Binh over a lower one"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["pair: equal Mau Binh draw"] = "0 ThreeStraights: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0; 1 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0",
        ["pair: a Mau Binh over a foul"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1 F: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["pair: two fouls"] = "0 F: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0; 1 F: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0",

        // Twice the rows met: four of a kind in "Chi 1" 8, a middle full house 4, the three-card row 1 — 2 × 13.
        ["pair: a foul against bonus rows"] = "0 F: 0 / 0 / 0 | sh 0 sl 0 rp -26 = -26; 1: 0 / 0 / 0 | sh 0 sl 0 rp 26 = 26",
        ["pair: a foul against rows"] = "0 F: 0 / 0 / 0 | sh 0 sl 0 rp -6 = -6; 1: 0 / 0 / 0 | sh 0 sl 0 rp 6 = 6",
        ["pair: a Mau Binh, a foul and rows"] =
            "0 Dragon: 0 0 / 0 0 / 0 0 | sh 0 sl 0 rp 100 = 100; 1 F: 0 0 / 0 0 / 0 0 | sh 0 sl 0 rp -56 = -56; 2: 0 0 / 0 0 / 0 0 | sh 0 sl 0 rp -44 = -44",
    }.ToImmutableDictionary(StringComparer.Ordinal);

    public static TheoryData<string> HandBuilt() => HandBuiltRounds.Names();

    [Theory]
    [MemberData(nameof(HandBuilt))]
    public void A_round_built_by_hand_settles_as_worked_out(string name)
    {
        var plays = HandBuiltRounds.All[name];
        foreach (var play in plays)
        {
            // Built as rows or as a foul under both clients' tests: the cells are about the money alone.
            Assert.Equal(FlatScoopsRules.Rules.IsFouled(play.Arrangement), ScaledScoopsRules.Rules.IsFouled(play.Arrangement));
        }

        Assert.Equal(Expected[name], HandBuiltRounds.Describe(Settlement.Settle(plays, ScaledScoopsRules.Rules, stake: 1_000)));
    }

    [Fact]
    public void Every_round_built_by_hand_has_its_numbers_and_shows_every_bonus()
    {
        Assert.Equal(HandBuiltRounds.All.Keys.Order(StringComparer.Ordinal), Expected.Keys.Order(StringComparer.Ordinal));

        var settled = HandBuiltRounds.All.Values.Select(plays => Settlement.Settle(plays, ScaledScoopsRules.Rules, stake: 1)).ToArray();
        var cells = settled.SelectMany(s => s.Seats.SelectMany(seat => seat.Rows.Select((row, position) => (row, position)))
            .SelectMany(x => x.row.Where(cell => cell.Chi > 0).Select(cell => ((RowPosition)x.position, cell.Chi)))).ToHashSet();
        foreach (var bonus in new[] { (RowPosition.Back, 8), (RowPosition.Back, 10), (RowPosition.Middle, 4), (RowPosition.Middle, 16), (RowPosition.Middle, 20), (RowPosition.Front, 6) })
        {
            Assert.Contains(bonus, cells);
        }
    }

    /// <summary>The image's table at both edges of every band of the client's score, in every row.</summary>
    [Fact]
    public void A_row_wins_the_multiplier_of_the_help_image()
    {
        var bonuses = new Dictionary<(RowPosition, RowKind), int>
        {
            [(RowPosition.Back, RowKind.FourOfAKind)] = 8,
            [(RowPosition.Back, RowKind.StraightFlush)] = 10,
            [(RowPosition.Middle, RowKind.FullHouse)] = 4,
            [(RowPosition.Middle, RowKind.FourOfAKind)] = 16,
            [(RowPosition.Middle, RowKind.StraightFlush)] = 20,
            [(RowPosition.Front, RowKind.Triple)] = 6,
        };
        int[] bands = [0, RowMark.PairBand, RowMark.TwoPairBand, RowMark.TripleBand, RowMark.StraightBand, RowMark.FlushBand, RowMark.FullHouseBand, RowMark.FourOfAKindBand, RowMark.StraightFlushBand, 558];
        foreach (var position in Enum.GetValues<RowPosition>())
        {
            for (var kind = 0; kind < bands.Length - 1; kind++)
            {
                foreach (var mark in new[] { kind == 0 ? 0 : bands[kind] + 1, bands[kind + 1] })
                {
                    Assert.Equal((RowKind)kind, RowMark.KindOf(mark));
                    Assert.Equal(bonuses.GetValueOrDefault((position, (RowKind)kind), 1), ScaledScoopsRules.Rules.RowMultiplier(mark, position));
                }
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => ScaledScoopsRules.Rules.RowMultiplier(0, (RowPosition)3));
    }

    // ---- The help image's order of straight flushes (lead, 2026-12-14): A-2-3-4-5 of one suit is the lowest ----

    /// <summary>
    /// "Sảnh bắt đầu từ quân A là sảnh nhỏ nhất" and "Thùng phá sảnh lớn: 10, J, Q, K, A đồng chất" alone on top
    /// (luatCHoiMauBinh.png): the ace-to-five straight flush loses to every other straight flush, 2-3-4-5-6 up to the royal. Sunwin's
    /// rules keep its client's order, the ace-to-five above all but the royal (558, RowTests).
    /// </summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    public void The_ace_to_five_straight_flush_loses_to_every_other_straight_flush_under_go88(int top)
    {
        var aceToFive = Row("As 2s 3s 4s 5s");
        var other = Enumerable.Range(top - 4, 5).Select(rank => Card.Of(rank, Suit.Hearts)).ToArray();
        var go88 = ScaledScoopsRules.Rules;

        Assert.Equal(ScaledScoopsRules.AceLowStraightFlushMark, RowMark.Of(aceToFive, go88));
        Assert.Equal(RowMark.StraightFlushBand + top, RowMark.Of(other, go88));
        Assert.Equal(-1, RowContest.Compare(aceToFive, other, go88));
        Assert.Equal(1, RowContest.Compare(other, aceToFive, go88));

        // Sunwin: unchanged.
        Assert.Equal(top == Card.AceRank ? -1 : 1, RowContest.Compare(aceToFive, other, FlatScoopsRules.Rules));
    }

    [Fact]
    public void The_ace_to_five_straight_flush_ties_itself_and_is_still_a_straight_flush()
    {
        var go88 = ScaledScoopsRules.Rules;
        Assert.Equal(0, RowContest.Compare(Row("As 2s 3s 4s 5s"), Row("5h 4h 3h 2h Ah"), go88));
        Assert.Equal(549, ScaledScoopsRules.AceLowStraightFlushMark);
        Assert.Equal(RowKind.StraightFlush, RowMark.KindOf(ScaledScoopsRules.AceLowStraightFlushMark));
        Assert.Equal(ScaledScoopsRules.BackStraightFlushChi, go88.RowMultiplier(ScaledScoopsRules.AceLowStraightFlushMark, RowPosition.Back));
        Assert.Equal(ScaledScoopsRules.MiddleStraightFlushChi, go88.RowMultiplier(ScaledScoopsRules.AceLowStraightFlushMark, RowPosition.Middle));
        // The same five cards as a plain straight were the lowest straight already, at both portals.
        Assert.Equal(277, RowMark.Of(Row("As 2c 3d 4h 5s"), go88));
    }

    /// <summary>
    /// Every row of three and of five cards the deck holds: Go88's score is the client's, but for the four ace-to-five straight
    /// flushes (558 → 549) — nothing else moves, no full house, four of a kind or plain straight. Sunwin's is the client's, every one.
    /// </summary>
    [Fact]
    public void Every_row_scores_as_the_client_scores_it_but_the_four_ace_to_five_straight_flushes()
    {
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).ToArray();
        var moved = new List<string>();
        var (fives, threes, sunwinMoved) = (0, 0, 0);
        Span<Card> row = stackalloc Card[5];
        for (var a = 0; a < deck.Length; a++)
        {
            for (var b = a + 1; b < deck.Length; b++)
            {
                for (var c = b + 1; c < deck.Length; c++)
                {
                    (row[0], row[1], row[2]) = (deck[a], deck[b], deck[c]);
                    threes++;
                    Tally(row[..3]);
                    for (var d = c + 1; d < deck.Length; d++)
                    {
                        for (var e = d + 1; e < deck.Length; e++)
                        {
                            (row[3], row[4]) = (deck[d], deck[e]);
                            fives++;
                            Tally(row);
                        }
                    }
                }
            }
        }

        void Tally(ReadOnlySpan<Card> cards)
        {
            var client = ClientRules.Mark(cards);
            var go88 = ScaledScoopsRules.Rules.Mark(cards);
            if (go88 != client)
            {
                moved.Add($"{string.Join(' ', cards.ToArray().OrderBy(card => card.Code))}: {client} -> {go88}");
            }

            sunwinMoved += FlatScoopsRules.Rules.Mark(cards) != client ? 1 : 0;
        }

        Assert.Equal((2_598_960, 22_100), (fives, threes));
        Assert.Equal(0, sunwinMoved);
        Assert.Equal(
            [.. Enum.GetValues<Suit>().Select(suit => $"{string.Join(' ', AceToFiveRanks.Select(rank => Card.Of(rank, suit)).OrderBy(card => card.Code))}: 558 -> 549")],
            moved);
    }

    /// <summary>
    /// The row a seat loses by it: a king-high straight flush in "Chi 1" beats an ace-to-five one at Go88 and takes its 10; at
    /// Sunwin the ace-to-five wins and takes Sunwin's 5. The other rows tie.
    /// </summary>
    [Fact]
    public void A_king_high_straight_flush_takes_the_row_from_an_ace_to_five_one()
    {
        SeatPlay[] plays =
        [
            Play(0, "9h Th Jh Qh Kh | 6c 6d 8c 8d Ac | Jc 9c 3c"),
            Play(1, "As 2s 3s 4s 5s | 6h 6s 8h 8s Ad | Jd 9d 3d"),
        ];
        Assert.All(plays, play => Assert.False(ScaledScoopsRules.Rules.IsFouled(play.Arrangement)));
        Assert.All(plays, play => Assert.False(FlatScoopsRules.Rules.IsFouled(play.Arrangement)));

        Assert.Equal(
            "0: 10 / 0 / 0 | sh 0 sl 0 rp 0 = 10; 1: -10 / 0 / 0 | sh 0 sl 0 rp 0 = -10",
            HandBuiltRounds.Describe(Settlement.Settle(plays, ScaledScoopsRules.Rules, stake: 1)));
        Assert.Equal(
            "0: -5 / 0 / 0 | sh 0 sl 0 rp 0 = -5; 1: 5 / 0 / 0 | sh 0 sl 0 rp 0 = 5",
            HandBuiltRounds.Describe(Settlement.Settle(plays, FlatScoopsRules.Rules, stake: 1)));
    }

    /// <summary>
    /// The server's own layout — what a seat that ran out of time is given — of every hand holding an ace-to-five straight flush and
    /// another straight flush (every two suits, every top from 6 to K, three odd cards of a third suit): at Go88 never a foul, the
    /// other straight flush in "Chi 1" and the ace-to-five in the middle. Sunwin's keeps the ace-to-five in "Chi 1".
    /// </summary>
    [Fact]
    public void The_server_lays_out_two_straight_flushes_without_a_foul_the_ace_to_five_in_the_middle()
    {
        var hands = 0;
        foreach (var low in Enum.GetValues<Suit>())
        {
            foreach (var high in Enum.GetValues<Suit>().Where(suit => suit != low))
            {
                var odd = Enum.GetValues<Suit>().First(suit => suit != low && suit != high);
                for (var top = 6; top <= 13; top++)
                {
                    var aceToFive = AceToFiveRanks.Select(rank => Card.Of(rank, low)).ToArray();
                    var other = Enumerable.Range(top - 4, 5).Select(rank => Card.Of(rank, high)).ToArray();
                    var three = OddRanks.Select(rank => Card.Of(rank, odd)).ToArray();
                    Card[] hand = [.. three, .. aceToFive, .. other];

                    var go88 = AutoArrange.Best(hand, ScaledScoopsRules.Rules);
                    Assert.False(ScaledScoopsRules.Rules.IsFouled(go88), $"Fouled under Go88: {go88}");
                    Assert.Equal(Codes(other), Codes(go88.Back));
                    Assert.Equal(Codes(aceToFive), Codes(go88.Middle));

                    var sunwin = AutoArrange.Best(hand, FlatScoopsRules.Rules);
                    Assert.Equal(Codes(aceToFive), Codes(sunwin.Back));
                    hands++;
                }
            }
        }

        Assert.Equal(4 * 3 * 8, hands);

        static int[] Codes(IEnumerable<Card> cards) => [.. cards.Select(card => card.Code).Order()];
    }

    [Theory]
    [InlineData(1L, 2, 144L)]
    [InlineData(1L, 3, 288L)]
    [InlineData(1L, 4, 432L)]
    [InlineData(1_000_000L, 4, 432_000_000L)]
    [InlineData(20_000_000_000_000L, 4, 8_640_000_000_000_000L)]
    public void The_hold_is_144_chi_from_each_other_seat(long stake, int dealt, long hold) =>
        Assert.Equal(hold, Settlement.MaximumLoss(ScaledScoopsRules.Rules, stake, dealt));

    [Fact]
    public void A_hold_past_what_the_client_can_show_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.MaximumLoss(ScaledScoopsRules.Rules, 20_900_000_000_000, 4));

    /// <summary>The hold is not slack: the round built for it takes exactly 144 chi from each other seat.</summary>
    [Fact]
    public void The_round_built_for_the_hold_reaches_it()
    {
        var settled = Settlement.Settle(HandBuiltRounds.All["rows: the hold"], ScaledScoopsRules.Rules, stake: 1);
        Assert.Equal(3 * ScaledScoopsRules.MaximumChiPerOpponent, settled.Seats[0].Total);
        Assert.Equal(Settlement.MaximumLoss(ScaledScoopsRules.Rules, 1, 4), settled.Seats[0].Total);
    }

    [Fact]
    public void The_money_rules_refuse_what_no_round_asks()
    {
        IMauBinhRules rules = ScaledScoopsRules.Rules;
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.ScoopChi(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.ScoopAllChi(-3));
        Assert.Throws<ArgumentOutOfRangeException>(() => rules.FouledChi(0));
    }

    [Fact]
    public void Every_arranger_under_the_go88_rules_lays_out_what_the_go88_client_calls_sound()
    {
        var rules = ScaledScoopsRules.Rules;
        var random = new TestGenerator(20261215);
        IArranger[] arrangers = [new NoviceArranger(rules), new BaselineArranger(rules), new ExpertArranger(rules, samples: 8, candidates: 6)];
        var superExpert = new SuperExpertArranger(rules, candidates: 12, givingTries: 200);
        for (var deal = 0; deal < 12; deal++)
        {
            var dealt = Deal.Shuffle([0, 1], random);
            var hand = dealt.Hands[0].Cards;
            var others = new[] { new SeenHand(1, dealt.Hands[1].Cards, Done: false, Natural: null, IsPerson: true) };
            var laid = arrangers.Select(arranger => arranger.Arrange(hand, 2, random))
                .Concat([superExpert.Arrange(hand, 0, others, RoundIntent.Win), superExpert.Arrange(hand, 0, others, RoundIntent.Give)]);
            foreach (var one in laid)
            {
                Assert.Equal(hand.Select(card => card.Code).Order(), one.Rows.Codes.Order());
                Assert.True(one.Natural is not null || !rules.IsFouled(one.Rows), $"Fouled under Go88: {one.Rows}");
            }

            Assert.False(rules.IsFouled(AutoArrange.Best(hand, rules)) && Naturals.Of(AutoArrange.Best(hand, rules)) is null);
        }
    }

    /// <summary>
    /// The rules reach the bots: the same thirteen cards, laid out by Sunwin's rules, are a hand the Go88 client calls fouled;
    /// by Go88's they are not.
    /// </summary>
    [Fact]
    public void The_bots_lay_out_by_the_version_they_play()
    {
        var hand = Row(TwoStraightFlushes);
        var royal = Row("Ah Kh Qh Jh Th").Select(card => card.Code).Order().ToArray();

        var sunwin = AutoArrange.Best(hand, FlatScoopsRules.Rules);
        Assert.True(ScaledScoopsRules.Rules.IsFouled(sunwin), $"Sunwin's layout {sunwin} is sound to Go88: the test lost its point.");

        foreach (var rows in new[]
        {
            AutoArrange.Best(hand, ScaledScoopsRules.Rules),
            new BaselineArranger(ScaledScoopsRules.Rules).Arrange(hand, 2, new TestGenerator(1)).Rows,
            new ExpertArranger(ScaledScoopsRules.Rules, samples: 8, candidates: 6).Arrange(hand, 2, new TestGenerator(1)).Rows,
        })
        {
            Assert.False(ScaledScoopsRules.Rules.IsFouled(rows), $"Fouled under Go88: {rows}");
            Assert.Equal(royal, rows.Back.Select(card => card.Code).Order());
        }
    }

    /// <summary>
    /// A round started under the Go88 rules lays out a seat that never said "Xếp Xong" by them, settles by them, and its record
    /// replays by them alone: read with Sunwin's, the server's layout is not the one Sunwin's rules would make.
    /// </summary>
    [Fact]
    public void A_round_keeps_the_go88_rules_from_the_deal_to_its_record()
    {
        var hand = Row(TwoStraightFlushes);
        var rest = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).Except(hand).Take(13).ToArray();
        var round = Round.Start(new Deal([new SeatHand(0, [.. hand]), new SeatHand(1, [.. rest])]), ScaledScoopsRules.Rules);

        var closed = round.Close(stake: 100);
        var laid = closed.Plays.Single(play => play.Seat == 0).Arrangement;
        Assert.False(ScaledScoopsRules.Rules.IsFouled(laid));
        Assert.Same(ScaledScoopsRules.Rules, closed.Settlement.Rules);

        var bytes = RoundTranscript.Of(round, closed).Encode();
        var read = RoundTranscript.Decode(bytes, ScaledScoopsRules.Rules);
        Assert.NotNull(read);
        Assert.Equal(closed.Settlement.Seats.Select(s => s.Net), read.Replay(100, Settlement.DefaultRakeBasisPoints).Seats.Select(s => s.Net));
        Assert.Null(RoundTranscript.Decode(bytes, FlatScoopsRules.Rules));
    }
}
