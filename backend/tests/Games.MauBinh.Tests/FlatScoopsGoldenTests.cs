using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Games.MauBinh.FlatScoops;

namespace Games.MauBinh.Tests;

/// <summary>
/// Sunwin's Mậu Binh pinned to what its rules did before the family could hold a second variant (docs/cong/SO-LUAT-NHOM-A.md
/// §13): the scoops and the foul a fixed number of chi, the client's row bonuses, its foul check.
/// <list type="bullet">
/// <item>The rounds built by hand (<see cref="HandBuiltRounds"/>) settle to the numbers worked out beside them — every row
/// bonus, every Mậu Binh, each pair of standings. These are the rare cells random rounds seldom reach.</item>
/// <item>Twenty thousand seeded rounds of two to four seats, laid out at random, as dealt, grouped, grouped with a card swapped,
/// declared or left to the server: the deal, the rows, what was declared, the seats laid out at the close and every number of the
/// settlement are written down, and each block of rounds is hashed.</item>
/// <item>The foul check on a fixed stream of layouts; the server's own layout, the Mậu Binh search and every bot's rows on a
/// fixed set of hands.</item>
/// </list>
/// The golden file holds the hashes the rules wrote then: a change that changes anything a Sunwin round does is red here,
/// block by block. It is written only by hand, from rules known to be right: set <c>MAUBINH_WRITE_FLAT_SCOOPS_GOLDEN=1</c> and
/// run this class once. Rewriting it to make the test green defeats it.
/// </summary>
public sealed class FlatScoopsGoldenTests
{
    private const string GoldenName = "flat-scoops-golden.txt";

    private const string WriteVariable = "MAUBINH_WRITE_FLAT_SCOOPS_GOLDEN";

    private const int Rounds = 20_000;

    private const int RoundsPerLine = 20;

    // An odd stake among them, so that the rake is rounded down in the record too.
    private static readonly long[] Stakes = [100, 74, 1_000, 50_000, 1_000_000];

    private static readonly int[] RakesBasisPoints = [Settlement.DefaultRakeBasisPoints, 0, 350];

    /// <summary>What Sunwin pays for each round built by hand, worked out from its rules (docs/THIET-KE-MAU-BINH.md §3).</summary>
    private static readonly ImmutableDictionary<string, string> Expected = new Dictionary<string, string>
    {
        // The bonus row wins its own bonus; the two rows lost are 1 each.
        ["bonus: Chi 1 four of a kind"] = "0: 4 / -1 / -1 | sh 0 sl 0 rp 0 = 2; 1: -4 / 1 / 1 | sh 0 sl 0 rp 0 = -2",
        ["bonus: Chi 1 straight flush"] = "0: 5 / -1 / -1 | sh 0 sl 0 rp 0 = 3; 1: -5 / 1 / 1 | sh 0 sl 0 rp 0 = -3",
        ["bonus: middle full house"] = "0: -1 / 2 / -1 | sh 0 sl 0 rp 0 = 0; 1: 1 / -2 / 1 | sh 0 sl 0 rp 0 = 0",
        ["bonus: middle four of a kind"] = "0: 4 / 7 / -1 | sh 0 sl 0 rp 0 = 10; 1: -4 / -7 / 1 | sh 0 sl 0 rp 0 = -10",
        ["bonus: middle straight flush"] = "0: -5 / 9 / -1 | sh 0 sl 0 rp 0 = 3; 1: 5 / -9 / 1 | sh 0 sl 0 rp 0 = -3",
        ["bonus: three-card row triple"] = "0: -1 / -1 / 3 | sh 0 sl 0 rp 0 = 1; 1: 1 / 1 / -3 | sh 0 sl 0 rp 0 = -1",

        ["rows: a tied row"] = "0: -1 / 0 / -1 | sh 0 sl 0 rp 0 = -2; 1: 1 / 0 / 1 | sh 0 sl 0 rp 0 = 2",

        // Three rows and "Sập Hầm" 3.
        ["rows: sap ham"] = "0: 1 / 1 / 1 | sh 3 sl 0 rp 0 = 6; 1: -1 / -1 / -1 | sh -3 sl 0 rp 0 = -6",

        // Seat 0 takes three rows, 3 and 6 from each of two: 24. Seat 1 loses 1 to seat 2 by rows; seat 2 wins 1.
        ["rows: sap lang"] =
            "0: 1 1 / 1 1 / 1 1 | sh 6 sl 12 rp 0 = 24; 1: -1 -1 / -1 1 / -1 -1 | sh -3 sl -6 rp 0 = -13; 2: -1 1 / -1 -1 / -1 1 | sh -3 sl -6 rp 0 = -11",
        ["rows: scoop one of two"] =
            "0: 1 1 / 1 1 / 1 -1 | sh 3 sl 0 rp 0 = 7; 1: -1 -1 / -1 1 / -1 -1 | sh -3 sl 0 rp 0 = -7; 2: -1 1 / -1 -1 / 1 1 | sh 0 sl 0 rp 0 = 0",

        // The rows' bonuses 4, 2 and 3, and "Sập Hầm" its fixed 3.
        ["rows: sap ham with bonuses"] = "0: 4 / 2 / 3 | sh 3 sl 0 rp 0 = 12; 1: -4 / -2 / -3 | sh -3 sl 0 rp 0 = -12",

        // Seat 0 takes 9 by rows, 3 and 6 from each; seat 2 scoops seat 1 by three rows of 1.
        ["rows: sap lang with bonuses"] =
            "0: 4 4 / 2 2 / 3 3 | sh 6 sl 12 rp 0 = 36; 1: -4 -1 / -2 -1 / -3 -1 | sh -6 sl -6 rp 0 = -24; 2: -4 1 / -2 1 / -3 1 | sh 0 sl -6 rp 0 = -12",

        // Seat 0: 5 + 9 + 3 rows, 3 and 6 from each of three: 26 each, far under the hold of 100 each.
        ["rows: the hold"] =
            "0: 5 5 5 / 9 9 9 / 3 3 3 | sh 9 sl 18 rp 0 = 78; 1: -5 1 1 / -9 2 2 / -3 1 1 | sh 3 sl -6 rp 0 = -12; "
            + "2: -5 -1 1 / -9 -2 2 / -3 -1 1 | sh -3 sl -6 rp 0 = -26; 3: -5 -1 -1 / -9 -2 -2 / -3 -1 -1 | sh -9 sl -6 rp 0 = -40",

        // The same as "sap lang", and the foul pays 6 to each of the three.
        ["rows: sap lang beside a foul"] =
            "0: 1 1 0 / 1 1 0 / 1 1 0 | sh 6 sl 12 rp 6 = 30; 1: -1 -1 0 / -1 1 0 / -1 -1 0 | sh -3 sl -6 rp 6 = -7; "
            + "2: -1 1 0 / -1 -1 0 / -1 1 0 | sh -3 sl -6 rp 6 = -5; 3 F: 0 0 0 / 0 0 0 / 0 0 0 | sh 0 sl 0 rp -18 = -18",

        // Naturals.Payout: 8, 8, 8, 10, 30, 50, 100.
        ["natural: three straights"] = "0 ThreeStraights: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: three flushes"] = "0 ThreeFlushes: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: six pairs"] = "0 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp 8 = 8; 1: 0 / 0 / 0 | sh 0 sl 0 rp -8 = -8",
        ["natural: five pairs and a triple"] = "0 FivePairsAndTriple: 0 / 0 / 0 | sh 0 sl 0 rp 10 = 10; 1: 0 / 0 / 0 | sh 0 sl 0 rp -10 = -10",
        ["natural: one colour"] = "0 OneColor: 0 / 0 / 0 | sh 0 sl 0 rp 30 = 30; 1: 0 / 0 / 0 | sh 0 sl 0 rp -30 = -30",
        ["natural: dragon"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["natural: dragon of one suit"] = "0 DragonOneSuit: 0 / 0 / 0 | sh 0 sl 0 rp 100 = 100; 1: 0 / 0 / 0 | sh 0 sl 0 rp -100 = -100",

        ["pair: a higher Mau Binh over a lower one"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["pair: equal Mau Binh draw"] = "0 ThreeStraights: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0; 1 SixPairs: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0",

        // A Mậu Binh over a foul is its payout alone: the foul's 6 is paid to rows only.
        ["pair: a Mau Binh over a foul"] = "0 Dragon: 0 / 0 / 0 | sh 0 sl 0 rp 50 = 50; 1 F: 0 / 0 / 0 | sh 0 sl 0 rp -50 = -50",
        ["pair: two fouls"] = "0 F: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0; 1 F: 0 / 0 / 0 | sh 0 sl 0 rp 0 = 0",

        // The foul pays its fixed 6, whatever bonuses the rows it meets hold.
        ["pair: a foul against bonus rows"] = "0 F: 0 / 0 / 0 | sh 0 sl 0 rp -6 = -6; 1: 0 / 0 / 0 | sh 0 sl 0 rp 6 = 6",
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
        foreach (var play in plays.Where(play => play.Natural is null))
        {
            // A hand built as rows or as a foul is no Mậu Binh undeclared (the settlement checks the declared ones).
            Assert.Null(Naturals.Of(play.Arrangement));
        }

        Assert.Equal(Expected[name], HandBuiltRounds.Describe(Settlement.Settle(plays, FlatScoopsRules.Rules, stake: 1_000)));
    }

    [Fact]
    public void Every_round_built_by_hand_has_its_numbers_and_shows_every_cell()
    {
        Assert.Equal(HandBuiltRounds.All.Keys.Order(StringComparer.Ordinal), Expected.Keys.Order(StringComparer.Ordinal));

        var settled = HandBuiltRounds.All.Values.Select(plays => (Plays: plays, Settlement: Settlement.Settle(plays, FlatScoopsRules.Rules, stake: 1))).ToArray();
        var cells = settled.SelectMany(round => round.Settlement.Seats.SelectMany(seat => seat.Rows.Select((row, position) => (row, position)))
            .SelectMany(x => x.row.Where(cell => cell.Chi > 0).Select(cell => ((RowPosition)x.position, cell.Chi)))).ToHashSet();
        foreach (var bonus in new[] { (RowPosition.Back, 4), (RowPosition.Back, 5), (RowPosition.Middle, 2), (RowPosition.Middle, 7), (RowPosition.Middle, 9), (RowPosition.Front, 3) })
        {
            Assert.Contains(bonus, cells);
        }

        var naturals = settled.SelectMany(round => round.Plays).Select(play => play.Natural).OfType<NaturalKind>().ToHashSet();
        Assert.Equal(Enum.GetValues<NaturalKind>().ToHashSet(), naturals);
        var seats = settled.SelectMany(round => round.Settlement.Seats).ToArray();
        Assert.Contains(seats, seat => seat.Scoop > 0);
        Assert.Contains(seats, seat => seat.ScoopAll > 0);
        Assert.Contains(seats, seat => seat.Standing == SeatStanding.Fouled);
    }

    [Theory]
    [InlineData(1L, 2, 100L)]
    [InlineData(1L, 3, 200L)]
    [InlineData(1L, 4, 300L)]
    [InlineData(74L, 4, 22_200L)]
    [InlineData(1_000_000L, 2, 100_000_000L)]
    [InlineData(1_000_000L, 4, 300_000_000L)]
    [InlineData(30_000_000_000_000L, 4, 9_000_000_000_000_000L)]
    public void The_hold_is_a_hundred_chi_from_each_other_seat(long stake, int dealt, long hold) =>
        Assert.Equal(hold, Settlement.MaximumLoss(FlatScoopsRules.Rules, stake, dealt));

    [Fact]
    public void A_hold_past_what_the_client_can_show_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Settlement.MaximumLoss(FlatScoopsRules.Rules, 30_100_000_000_000, 4));

    [Fact]
    public void Every_round_and_every_layout_of_the_Sunwin_rules_does_what_it_did_before()
    {
        var lines = new List<string>();
        var tally = new Dictionary<string, int>(StringComparer.Ordinal);
        void Saw(string what) => tally[what] = tally.GetValueOrDefault(what) + 1;

        RecordRounds(lines, Saw);
        RecordFouls(lines, Saw);
        RecordLayouts(lines, Saw);

        // What the record holds, as its last line: pinned with the rest.
        lines.Add("seen " + string.Join(", ", tally.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Key} {x.Value}"))));

        // It saw every way a round can go, and the layouts every kind of answer: about half of what the run that wrote the
        // golden file met (its last line).
        foreach (var (what, floor) in new (string, int)[]
        {
            ("compared", 20_000), ("fouled", 8_000), ("natural", 800), ("scoop", 4_000), ("scoopAll", 600), ("tieRow", 250),
            ("arranged", 700), ("naturalVsNatural", 90), ("naturalVsFouled", 480), ("bonus", 900), ("rake", 9_000),
            ("layoutFouled", 6_000), ("layoutSound", 18_000), ("found", 6), ("gave", 8), ("took", 8),
        })
        {
            Assert.True(tally.GetValueOrDefault(what) >= floor, $"Saw {what} {tally.GetValueOrDefault(what)} times, fewer than {floor}.");
        }

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        var golden = File.ReadAllLines(path);
        Assert.Equal(golden.Length, lines.Count);
        for (var i = 0; i < lines.Count; i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the Sunwin rules wrote '{golden[i]}', these write '{lines[i]}'.");
        }
    }

    // Twenty thousand rounds through Round: every way a seat can finish, then the close.
    private static void RecordRounds(List<string> lines, Action<string> saw)
    {
        var random = new TestGenerator(20261214);
        var block = new StringBuilder();
        for (var r = 0; r < Rounds; r++)
        {
            var players = 2 + random.NextBelow(3);
            int[] seats = [.. Enumerable.Range(0, Settlement.MaximumPlayers).OrderBy(_ => random.Next()).Take(players)];
            var deal = random.NextBelow(12) == 0 ? NaturalDeal(seats, random) : Deal.Shuffle(seats, random);
            var round = Round.Start(deal, FlatScoopsRules.Rules);
            block.Append(CultureInfo.InvariantCulture, $"round {r}\n");
            foreach (var hand in deal.Hands)
            {
                var dealt = Codes(hand.Cards);
                var natural = Naturals.Of(Arrangement.Of(hand.Cards));
                var behaviour = natural is not null && random.NextBelow(5) != 0 ? 11 : random.NextBelow(40) == 0 ? 12 : random.NextBelow(12);
                RoundMove move;
                switch (behaviour)
                {
                    case < 3:
                        move = round.Submit(hand.Seat, [.. dealt.OrderBy(_ => random.Next())]);
                        break;
                    case < 5:
                        move = round.Submit(hand.Seat, dealt);
                        break;
                    case < 9:
                        move = round.Submit(hand.Seat, Grouped(hand.Cards));
                        break;
                    case < 11:
                        move = round.Submit(hand.Seat, Swapped(Grouped(hand.Cards), random));
                        break;
                    case 11:
                        move = round.Declare(hand.Seat, dealt);
                        if (!move.Accepted)
                        {
                            block.Append(CultureInfo.InvariantCulture, $"refused {hand.Seat} {move.Refusal}\n");
                            move = round.Submit(hand.Seat, Grouped(hand.Cards));
                        }

                        break;
                    default:
                        // Says nothing: laid out at the close.
                        move = new RoundMove(round, null);
                        break;
                }

                Assert.True(move.Accepted, $"refused: {move.Refusal}");
                round = move.Next;
            }

            var stake = Stakes[random.NextBelow(Stakes.Length)];
            var rake = RakesBasisPoints[random.NextBelow(RakesBasisPoints.Length)];
            var closed = round.Close(stake, rake);
            Write(block, closed);
            Tally(closed, saw);
            if ((r + 1) % RoundsPerLine == 0)
            {
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"rounds {r + 1 - RoundsPerLine}-{r} {Hash(block.ToString())}"));
                block.Clear();
            }
        }
    }

    // The foul check on layouts near its edge as well as far from it: random rows, grouped rows, grouped rows with one card
    // swapped between two rows.
    private static void RecordFouls(List<string> lines, Action<string> saw)
    {
        var random = new TestGenerator(20261215);
        for (var line = 0; line < 100; line++)
        {
            var record = new StringBuilder();
            for (var i = 0; i < 500; i++)
            {
                var hand = random.Deck()[..Arrangement.Size].Select(code => new Card(code)).ToArray();
                int[] codes = (i % 3) switch
                {
                    0 => [.. hand.Select(card => card.Code)],
                    1 => Grouped(hand),
                    _ => Swapped(Grouped(hand), random),
                };
                var fouled = FlatScoopsRules.Rules.IsFouled(Arrangement.Of(codes.Select(code => new Card(code))));
                saw(fouled ? "layoutFouled" : "layoutSound");
                record.Append(fouled ? '1' : '0');
            }

            lines.Add(string.Create(CultureInfo.InvariantCulture, $"fouls {line} {Hash(record.ToString())}"));
        }
    }

    // The server's own layout, the Mậu Binh search and every bot on fixed hands: dealt at random, and dealt to hold a Mậu Binh.
    private static void RecordLayouts(List<string> lines, Action<string> saw)
    {
        var hands = new List<Card[]>();
        var random = new TestGenerator(20261216);
        for (var i = 0; i < 40; i++)
        {
            hands.Add([.. random.Deck()[..Arrangement.Size].Select(code => new Card(code))]);
        }

        foreach (var natural in new[]
        {
            "Ts Jc Qd Kh As 5c 6d 7h 8s 9c 3d 4h 5s", // three straights, dealt out of order below
            "2h 5h 9h Jh Kh 2s 5s 8s Ts Qs 4c 7c Ac", // three flushes
            "6s 6h 5s 5h 8s 4s 4c 3s 3c 2s 2c 7s 7c", // six pairs
            "6s 6c 6d 5s 5c 4s 4c 3s 3c 7s 2s 2c 7c", // five pairs and a triple
            "Ah Kh Qh Jh 9h Ad Kd Qd Jd 9d 2h 2d 3h", // one colour
            "As Kc Qd Jh Ts 9s 8c 7d 6h 5s 4c 3d 2h", // a dragon
        })
        {
            hands.Add([.. TestCards.Row(natural).OrderBy(_ => random.Next())]);
        }

        for (var i = 0; i < hands.Count; i++)
        {
            var hand = hands[i];
            var auto = AutoArrange.Best(hand, FlatScoopsRules.Rules);
            var found = NaturalSearch.Find(hand, FlatScoopsRules.Rules);
            var novice = new NoviceArranger(FlatScoopsRules.Rules).Arrange(hand, 4, new TestGenerator(i));
            var baseline = new BaselineArranger(FlatScoopsRules.Rules).Arrange(hand, 4, new TestGenerator(i));
            saw(found is null ? "notFound" : "found");
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"hand {i} auto {Hash(Text(auto))} found {Hash(Text(found))} novice {Hash(Text(novice))} baseline {Hash(Text(baseline))}"));
        }

        var expert = new ExpertArranger(FlatScoopsRules.Rules);
        for (var i = 0; i < 12; i++)
        {
            var laid = expert.Arrange(hands[i * 3], 2 + (i % 3), new TestGenerator(100 + i));
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"expert {i} {Hash(Text(laid))}"));
        }

        var super = new SuperExpertArranger(FlatScoopsRules.Rules);
        var deals = new TestGenerator(20261217);
        for (var i = 0; i < 16; i++)
        {
            var players = 2 + (i % 3);
            var deal = Deal.Shuffle([.. Enumerable.Range(0, players)], deals);
            var others = deal.Hands.Skip(1).Select(hand =>
            {
                var done = deals.NextBelow(2) == 0;
                ImmutableArray<Card> cards = done ? [.. Grouped(hand.Cards).Select(code => new Card(code))] : hand.Cards;
                return new SeenHand(hand.Seat, cards, done, Natural: null, IsPerson: hand.Seat == 1 || deals.NextBelow(2) == 0);
            }).ToArray();
            var intent = i % 2 == 0 ? RoundIntent.Win : RoundIntent.Give;
            var laid = super.Arrange(deal.Hands[0].Cards, 0, others, intent);
            saw(intent == RoundIntent.Give ? "gave" : "took");
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"super {i} {intent} {Hash(Text(laid))}"));
        }
    }

    private static void Write(StringBuilder record, RoundClosed closed)
    {
        foreach (var play in closed.Plays)
        {
            record.Append(CultureInfo.InvariantCulture, $"play {play.Seat} {string.Join(',', play.Arrangement.Codes)} {play.Natural?.ToString() ?? "-"}\n");
        }

        record.Append(CultureInfo.InvariantCulture, $"arranged {string.Join(',', closed.Arranged)}\n");
        var s = closed.Settlement;
        record.Append(CultureInfo.InvariantCulture, $"settled stake {s.Stake} rake {s.RakeBasisPoints} collected {s.Collected} took {s.Rake} flags {s.AnyCompared} {s.AnyScoop} {s.AnyScoopAll} {s.AnyShowdown}\n");
        record.Append(HandBuiltRounds.Describe(s)).Append('\n');
        foreach (var seat in s.Seats)
        {
            record.Append(CultureInfo.InvariantCulture, $"money {seat.Seat} code {seat.Code?.ToString(CultureInfo.InvariantCulture) ?? "-"} gross {seat.Gross} rake {seat.Rake} net {seat.Net}\n");
        }
    }

    private static void Tally(RoundClosed closed, Action<string> saw)
    {
        var seats = closed.Settlement.Seats;
        foreach (var seat in seats)
        {
            saw(seat.Standing.ToString().ToLowerInvariant());
            if (seat.Scoop > 0)
            {
                saw("scoop");
            }

            if (seat.ScoopAll > 0)
            {
                saw("scoopAll");
            }

            if (seat.Rake > 0)
            {
                saw("rake");
            }

            foreach (var row in seat.Rows)
            {
                foreach (var cell in row)
                {
                    if (cell.Chi > 1)
                    {
                        saw("bonus");
                    }
                }
            }

            foreach (var other in seats.Where(x => x.Seat > seat.Seat))
            {
                if (seat.Standing == SeatStanding.Compared && other.Standing == SeatStanding.Compared)
                {
                    for (var row = 0; row < seat.Rows.Length; row++)
                    {
                        if (seat.Rows[row].Single(cell => cell.Opponent == other.Seat).Chi == 0)
                        {
                            saw("tieRow");
                        }
                    }
                }

                var pair = new[] { seat.Standing, other.Standing };
                if (pair.All(x => x == SeatStanding.Natural))
                {
                    saw("naturalVsNatural");
                }
                else if (pair.Contains(SeatStanding.Natural) && pair.Contains(SeatStanding.Fouled))
                {
                    saw("naturalVsFouled");
                }
            }
        }

        foreach (var _ in closed.Arranged)
        {
            saw("arranged");
        }
    }

    // A deal where the lowest seat holds a Mậu Binh that shows in any layout: a dragon, six pairs, thirteen of one colour, or
    // a dragon of one suit; the rest dealt from what is left.
    private static Deal NaturalDeal(int[] seats, TestGenerator random)
    {
        var ordered = seats.Order().ToArray();
        var deck = Enumerable.Range(0, Card.DeckSize).Select(code => new Card(code)).OrderBy(_ => random.Next()).ToList();
        var suit = deck[0].Suit;
        List<Card> first = random.NextBelow(4) switch
        {
            0 => [.. Enumerable.Range(2, 13).Select(rank => deck.First(card => card.Rank == rank))],
            1 => [.. deck.GroupBy(card => card.Rank).Take(6).SelectMany(group => group.Take(2)).Append(deck.First(card => card.Rank == deck.GroupBy(x => x.Rank).ElementAt(6).Key))],
            2 => [.. deck.Where(card => card.IsRed).Take(13)],
            _ => [.. deck.Where(card => card.Suit == suit)],
        };
        var rest = deck.Except(first).ToList();
        var hands = new List<SeatHand> { new(ordered[0], [.. first]) };
        for (var i = 1; i < ordered.Length; i++)
        {
            hands.Add(new SeatHand(ordered[i], [.. rest.Skip((i - 1) * Arrangement.Size).Take(Arrangement.Size)]));
        }

        return new Deal(hands);
    }

    private static int[] Codes(IEnumerable<Card> cards) => [.. cards.Select(card => card.Code)];

    // The cards held most often first, higher first among equals, by suit last: the "Chi 1" row takes the biggest groups.
    private static int[] Grouped(IReadOnlyList<Card> hand) =>
    [
        .. hand.GroupBy(card => card.Rank)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.Key)
            .SelectMany(group => group.OrderBy(card => card.Suit))
            .Select(card => card.Code),
    ];

    // One card of one row swapped with one card of another.
    private static int[] Swapped(int[] codes, TestGenerator random)
    {
        var swapped = codes.ToArray();
        var a = random.NextBelow(Arrangement.Size);
        var b = random.NextBelow(Arrangement.Size);
        (swapped[a], swapped[b]) = (swapped[b], swapped[a]);
        return swapped;
    }

    private static string Text(Arrangement arrangement) => string.Join(',', arrangement.Codes);

    private static string Text(ArrangedHand? laid) => laid is null ? "-" : $"{Text(laid.Rows)} {laid.Natural?.ToString() ?? "-"}";

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);
}
