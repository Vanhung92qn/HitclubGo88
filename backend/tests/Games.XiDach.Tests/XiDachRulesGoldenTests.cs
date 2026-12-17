using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Games.XiDach.Tests;

/// <summary>
/// Xì Dách's rules pinned as they play AutoDrawTo21 (game 2422): every constant and every length of its clock written out as words;
/// every hand of two cards and a stream of longer ones; the showdown between a fixed set of hands; "chống non" at every target, the ones
/// refused too; the bet rules on a stream of asks; twenty thousand rounds of every shape dealt as the store deals them — players,
/// guests, the dealer's plan, the settlement and its clock —; and the admin's levers on fixed deals. Each part is hashed by block into the golden file, the words as they
/// are, the tally of what the run saw as its last line.
/// <para>
/// What a solo table plays — its clock, its bets on three hands, its rounds — is recorded apart: its own streams, its own tally, every line
/// of it starting "solo ". The public table's lines never draw from a solo stream, nor print a hand's number: taking the solo table away
/// takes its lines away and leaves every other line as it is.
/// </para>
/// <para>
/// The golden file holds what the rules write: a change that changes anything a round does is red here, block by block. It is written
/// only by hand, from rules known to be right: set <c>XIDACH_WRITE_RULES_GOLDEN=1</c> and run this class once. Rewriting it to make the
/// test green defeats it.
/// </para>
/// </summary>
public sealed class XiDachRulesGoldenTests
{
    private const string GoldenName = "xidach-rules-golden.txt";

    private const string WriteVariable = "XIDACH_WRITE_RULES_GOLDEN";

    private const int Rounds = 20_000;

    private const int SoloRounds = 5_000;

    private const int RoundsPerLine = 40;

    // An odd stake among them, and one past what a table takes: the rules count whatever they are given.
    private static readonly long[] MainStakes = [1_000, 5_000, 7, 200_000, 1_000_000_000];

    private static readonly long[] PairStakes = [1_000, 3, 50_000];

    [Fact]
    public void Every_rule_does_what_it_did_before()
    {
        var lines = new List<string>();
        var tally = new Dictionary<string, int>(StringComparer.Ordinal);
        var soloTally = new Dictionary<string, int>(StringComparer.Ordinal);
        void Saw(string what) => tally[what] = tally.GetValueOrDefault(what) + 1;
        void SoloSaw(string what) => soloTally[what] = soloTally.GetValueOrDefault(what) + 1;

        RecordConstants(lines);
        RecordClock(lines);
        RecordHands(lines, Saw);
        RecordShowdown(lines, Saw);
        RecordAutoDraw(lines, Saw);
        RecordBets(lines, Saw);
        RecordSoloBets(lines, SoloSaw);
        RecordRounds(lines, Saw, solo: false);
        RecordRounds(lines, SoloSaw, solo: true);
        RecordLevers(lines, Saw);
        RecordGuests(lines, Saw);

        // What the record holds, as its last lines: pinned with the rest.
        lines.Add("seen " + Seen(tally));
        lines.Add("solo seen " + Seen(soloTally));

        var path = GoldenPath();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            AssertSawEnough(tally, Floors);
            AssertSawEnough(soloTally, SoloFloors);
            File.WriteAllText(path, string.Join('\n', lines) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        // The golden first — a change shows as the line it changed —, then what the run saw.
        var golden = File.ReadAllLines(path);
        for (var i = 0; i < Math.Min(golden.Length, lines.Count); i++)
        {
            Assert.True(golden[i] == lines[i], $"Line {i + 1} of {GoldenName}: the rules wrote '{golden[i]}', these write '{lines[i]}'.");
        }

        Assert.Equal(golden.Length, lines.Count);
        AssertSawEnough(tally, Floors);
        AssertSawEnough(soloTally, SoloFloors);
    }

    private static string Seen(Dictionary<string, int> tally) =>
        string.Join(", ", tally.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => Inv($"{x.Key} {x.Value}")));

    /// <summary>It saw every way a hand, a bet and a round can go: about half of what the run that wrote the golden file met (its last lines).</summary>
    private static void AssertSawEnough(Dictionary<string, int> tally, (string What, int Floor)[] floors)
    {
        foreach (var (what, floor) in floors)
        {
            Assert.True(tally.GetValueOrDefault(what) >= floor, $"Saw {what} {tally.GetValueOrDefault(what)} times, fewer than {floor}.");
        }
    }

    private static readonly (string What, int Floor)[] Floors =
    [
        ("Win", 12_000), ("Lose", 19_000), ("Tie", 3_400), ("WinDouble", 680), ("LoseDouble", 590),
        ("public", 10_000), ("withGuests", 5_300), ("withCrosses", 7_000),
        ("dealerNatural", 530), ("dealerDoubleAces", 48), ("dealerBlackjack", 480), ("dealerFiveCards", 180), ("dealerBusted", 2_500), ("dealerPair", 590),
        ("handBlackjack", 1_800), ("handDoubleAces", 170), ("handFiveCards", 510), ("handBusted", 6_900), ("handOverPoint", 500), ("handUnderage", 6_500), ("handPair", 2_100),
        ("stepReveal", 9_400), ("stepDraw", 8_400), ("stepCheck", 14_000), ("stepCheckAll", 8_300),
        ("autoDrawInRound", 6_700), ("autoDrew", 1_200), ("autoDrawTarget", 6), ("autoDrawRefused", 4),
        ("kindBlackjack", 64), ("kindDoubleAces", 6), ("kindFiveCards", 500), ("kindOverPoint", 12_000), ("kindBusted", 8_000), ("kindPoint", 9_000),
        ("showdownWin", 4_500), ("showdownWinDouble", 2_300), ("showdownLose", 10_000), ("showdownLoseDouble", 2_000), ("showdownTie", 3_800), ("showdownRefused", 5_000),
        ("betTaken", 980), ("betNoChange", 2_500), ("TooSmall", 620), ("TooLarge", 1_800), ("NotEnoughMoney", 570), ("KeepForDoubleLoss", 750), ("NeedsMainBet", 1_300),
        ("TargetHasNoMainBet", 650), ("OwnHand", 700),
        ("leverFirstTwo", 30), ("leverFirstTwoNone", 9), ("leverDraws", 30), ("leverDrawsNone", 78), ("autoLose", 12),
        ("guestDraws", 480), ("guestStands", 1_500),
    ];

    private static readonly (string What, int Floor)[] SoloFloors =
    [
        ("solo", 2_500), ("Win", 1_600), ("Lose", 2_700), ("Tie", 440), ("WinDouble", 87), ("LoseDouble", 54),
        ("dealerNatural", 130), ("handUnderage", 1_000), ("stepReveal", 2_300), ("stepDraw", 1_900), ("stepCheck", 1_800), ("stepCheckAll", 1_700),
        ("betTaken", 110), ("betNoChange", 330), ("NeedsMainBet", 160), ("NeedsMiddleHand", 47), ("DealerPairOnHandZeroOnly", 330), ("NoSuchHand", 930),
    ];

    // ---------------------------------------------------------------------------------------------------------------------
    // Words: the constants, the paytable, the clock
    // ---------------------------------------------------------------------------------------------------------------------

    private static void RecordConstants(List<string> lines)
    {
        lines.Add("cards " + string.Join(' ', Enumerable.Range(0, Card.Count).Select(index => new Card(index).Code)));
        lines.Add(Inv($"hand best {Hand.Best} most {Hand.MostCards} playerAge {Hand.PlayerAge} dealerAge {Hand.DealerAge} overPointFrom {Hand.OverPointFrom}"));
        lines.Add(Inv($"solo hands {HandKey.SoloHands}"));
        lines.Add("aces " + string.Join(' ', Enumerable.Range(2, Hand.MostCards - 1).Select(cards =>
        {
            var (low, high) = Hand.AceValues(cards);
            return Inv($"{cards}:{low}/{high}");
        })));
        lines.Add(Inv($"autoDraw least {AutoDraw.LeastTarget} most {XiDachVariants.AutoDrawTo21.AutoDrawMost}"));
        lines.Add(Inv($"dealerPlan checksAloneFrom {DealerPlan.ChecksAloneFrom} drawsOnAtMost {DealerPlan.DrawsOnAtMost} mostDraws {DealerTurns.MostDraws}"));
        lines.Add(Inv($"dealerTarget least {DealerTarget.LeastPoints} most {DealerTarget.MostPoints}"));
        lines.Add(Inv($"guest unsure {GuestBrain.Unsure} autoDraw {GuestBrain.AutoDrawTarget} pause {Span(GuestBrain.LeastPause)} {Span(GuestBrain.MostPause)}"));
        lines.Add(Inv($"paytable pairReturn {Paytable.PairReturnMultiple} pair {Paytable.PairReturned(1_000, pair: true)} noPair {Paytable.PairReturned(1_000, pair: false)}"));
        lines.Add("paytable main " + string.Join(' ', Enum.GetValues<HandResult>().Select(result =>
            Inv($"{result}:{Paytable.MainReturned(1_000, result)}+{Paytable.MainExtra(1_000, result)}"))));
    }

    private static void RecordClock(List<string> lines)
    {
        var clock = XiDachTimings.AutoDrawTo21;
        lines.Add(Inv($"clock betting {Span(clock.Betting)} draw {Span(clock.Draw)} drawEarliestEnd {Span(clock.DrawEarliestEnd)} drawQuiet {Span(clock.DrawQuiet)} autoDrawLead {Span(clock.AutoDrawLead)} naturalDraw {Span(clock.NaturalDraw)}"));
        lines.Add(Inv($"clock result {Span(clock.Result)} end {Span(clock.End)}"));
        lines.Add(Inv($"clock start {Span(clock.Start(solo: false))} endBetting {Span(clock.EndBetting(solo: false))} hostLead {Span(clock.HostLead(solo: false))} hostWithoutPlan {Span(clock.Host(null, solo: false))} finish {Span(clock.Finish(solo: false, doubleLoss: false))} finishDoubleLoss {Span(clock.Finish(solo: false, doubleLoss: true))}"));
        lines.Add("clock deal " + string.Join(' ', Enumerable.Range(1, 7).Select(hands => Inv($"{hands}:{Bounded(() => clock.Deal(hands, solo: false))}"))));
        lines.Add("clock step " + string.Join(' ', Enum.GetValues<DealerStepKind>().Select(kind => Inv($"{kind}:{Span(clock.StepLength(kind))}"))));

        lines.Add(Inv($"solo clock turn {Span(clock.SoloTurn)} afterDraw {Span(clock.SoloAfterDraw)} afterStand {Span(clock.SoloAfterStand)}"));
        lines.Add(Inv($"solo clock start {Span(clock.Start(solo: true))} endBetting {Span(clock.EndBetting(solo: true))} hostLead {Span(clock.HostLead(solo: true))} hostWithoutPlan {Span(clock.Host(null, solo: true))} finish {Span(clock.Finish(solo: true, doubleLoss: false))} finishDoubleLoss {Span(clock.Finish(solo: true, doubleLoss: true))}"));
        lines.Add("solo clock deal " + string.Join(' ', Enumerable.Range(1, 7).Select(hands => Inv($"{hands}:{Bounded(() => clock.Deal(hands, solo: true))}"))));
        lines.Add("solo clock drawMost " + string.Join(' ', Enumerable.Range(0, 6).Select(hands => Inv($"{hands}:{Bounded(() => clock.SoloDrawMost(hands))}"))));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Hands and their showdown
    // ---------------------------------------------------------------------------------------------------------------------

    private static void RecordHands(List<string> lines, Action<string> saw)
    {
        // Every two cards, both ways round: every natural, every ace counted two ways.
        for (var first = 0; first < Card.Count; first++)
        {
            var block = new StringBuilder();
            for (var second = 0; second < Card.Count; second++)
            {
                if (second != first)
                {
                    block.Append(Describe(Hand.Of([new Card(first), new Card(second)]), saw)).Append('\n');
                }
            }

            lines.Add(Inv($"two {new Card(first).Code} {Hash(block)}"));
        }

        var random = new GoldenGenerator(20261215);
        for (var size = 3; size <= Hand.MostCards; size++)
        {
            for (var line = 0; line < 20; line++)
            {
                var block = new StringBuilder();
                for (var i = 0; i < 1_000; i++)
                {
                    block.Append(Describe(Hand.Of(Draw(size, random)), saw)).Append('\n');
                }

                lines.Add(Inv($"hands {size} {line} {Hash(block)}"));
            }
        }
    }

    // A fixed set of hands, each against each as the player and the dealer: the whole table of THIET-KE §4.2 over them.
    private static void RecordShowdown(List<string> lines, Action<string> saw)
    {
        var random = new GoldenGenerator(20261216);
        var hands = new List<Hand>();
        while (hands.Count < 240)
        {
            // Two to five cards; the longer ones drawn to stay near 21, so that a five-card hand under it comes up often.
            var size = 2 + (hands.Count % 4);
            var cards = new List<Card>();
            while (cards.Count < size)
            {
                cards.Add(Deck.Draw(cards, random));
                if (cards.Count >= 2 && cards.Count < size && Hand.Of(cards).Total >= Hand.Best)
                {
                    cards.Clear();
                }
            }

            hands.Add(Hand.Of(cards));
        }

        foreach (var (player, index) in hands.Select((hand, index) => (hand, index)))
        {
            var block = new StringBuilder(Codes(player.Cards));
            foreach (var dealer in hands)
            {
                // Past the deal the dealer checks only from 15: a plan that checks earlier is refused (rule 16).
                var refused = !dealer.IsNatural && !player.IsNatural && dealer.IsUnderage(Hand.DealerAge);
                if (refused)
                {
                    Assert.Throws<InvalidOperationException>(() => Showdown.Of(player, dealer));
                    block.Append(" x");
                    saw("showdownRefused");
                    continue;
                }

                var result = Showdown.Of(player, dealer);
                block.Append(' ').Append((int)result);
                saw("showdown" + result);
            }

            lines.Add(Inv($"showdown {index} {Hash(block)}"));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // "Chống non" and the bet rules
    // ---------------------------------------------------------------------------------------------------------------------

    private static void RecordAutoDraw(List<string> lines, Action<string> saw)
    {
        // A fixed range, wider than the targets: a bound that moves changes a line, never how many there are.
        for (var target = 13; target <= 22; target++)
        {
            // The same hands for every target, drawn from the same stream.
            var random = new GoldenGenerator(20261217);
            var block = new StringBuilder();
            var refused = false;
            for (var i = 0; i < 2_000 && !refused; i++)
            {
                var cards = Draw(2 + random.NextBelow(3), random);
                if (Hand.Of(cards).Total > Hand.Best && cards.Count > 2)
                {
                    cards.RemoveAt(cards.Count - 1);
                }

                var used = new List<Card>(cards);
                try
                {
                    var drawn = AutoDraw.Draws(cards, target, XiDachVariants.AutoDrawTo21.AutoDrawMost, Deck.Drawer(used, random));
                    block.Append(Codes(cards)).Append(" + ").Append(Codes(drawn)).Append('\n');
                    saw(drawn.Count > 0 ? "autoDrew" : "autoDrewNothing");
                }
                catch (ArgumentOutOfRangeException)
                {
                    refused = true;
                }
            }

            saw(refused ? "autoDrawRefused" : "autoDrawTarget");
            lines.Add(refused ? Inv($"autoDraw {target} refused") : Inv($"autoDraw {target} {Hash(block)}"));
        }
    }

    /// <summary>The public tables' three tiers (V721): one hand each.</summary>
    private static readonly TableLimits[] Limits =
    [
        new(1_000, 200_000, 1_000, 20_000, 1),
        new(10_000, 2_000_000, 10_000, 200_000, 1),
        new(100_000, 20_000_000, 100_000, 2_000_000, 1),
    ];

    private static readonly TableLimits SoloLimits = new(1_000, 200_000_000, 1_000, 20_000_000, HandKey.SoloHands);

    /// <summary>A public table's asks: the player's one hand, as the gen-B client always names it.</summary>
    private static void RecordBets(List<string> lines, Action<string> saw)
    {
        var random = new GoldenGenerator(20261218);
        for (var line = 0; line < 20; line++)
        {
            var block = new StringBuilder();
            for (var i = 0; i < 1_000; i++)
            {
                var limits = Limits[random.NextBelow(Limits.Length)];
                long main = random.NextBelow(3) == 0 ? 0 : limits.Stake * (1 + random.NextBelow(5));
                long pair = main > 0 && random.NextBelow(3) == 0 ? limits.SideLeast * (1 + random.NextBelow(3)) : 0;
                var dealerPair = main > 0 && random.NextBelow(3) == 0 ? limits.SideLeast : 0;
                var crosses = new Dictionary<long, long>();
                if (random.NextBelow(3) == 0)
                {
                    crosses[2] = limits.SideLeast * (1 + random.NextBelow(2));
                }

                var stakes = new PlayerStakes([main], [pair], dealerPair, crosses);
                var gate = (BetGate)(1 + random.NextBelow(4));
                long target = 1 + random.NextBelow(3);
                var (total, wallet) = TotalAndWallet(limits, main, random);
                var targetHasMain = random.NextBelow(2) == 0;
                var verdict = BetRules.Admit(1, new BetAsk(gate, 0, target, total), stakes, limits, wallet, targetHasMain);
                block.Append(Inv($"{limits.Stake} {main} {pair} {dealerPair} {string.Join(',', crosses.Select(c => $"{c.Key}:{c.Value}"))} | {gate} {target} {total} {wallet} {targetHasMain} => {verdict.Delta} {verdict.Refusal?.ToString() ?? "-"}\n"));
                saw(verdict.Refusal?.ToString() ?? (verdict.IsNoChange ? "betNoChange" : "betTaken"));
            }

            lines.Add(Inv($"bets {line} {Hash(block)}"));
        }
    }

    /// <summary>A solo table's asks: three hands, a hand named past them too; no cross bet.</summary>
    private static void RecordSoloBets(List<string> lines, Action<string> saw)
    {
        var random = new GoldenGenerator(20261222);
        var limits = SoloLimits;
        for (var line = 0; line < 5; line++)
        {
            var block = new StringBuilder();
            for (var i = 0; i < 1_000; i++)
            {
                var mains = new long[limits.Hands];
                var pairs = new long[limits.Hands];
                for (var hand = 0; hand < limits.Hands; hand++)
                {
                    mains[hand] = random.NextBelow(3) == 0 ? 0 : limits.Stake * (1 + random.NextBelow(5));
                    pairs[hand] = mains[hand] > 0 && random.NextBelow(3) == 0 ? limits.SideLeast * (1 + random.NextBelow(3)) : 0;
                }

                var dealerPair = mains[0] > 0 && random.NextBelow(3) == 0 ? limits.SideLeast : 0;
                var stakes = new PlayerStakes(mains, pairs, dealerPair, new Dictionary<long, long>());
                var gate = (BetGate)(1 + random.NextBelow(4));
                var handNo = random.NextBelow(limits.Hands + 1);
                long target = 1 + random.NextBelow(3);
                var (total, wallet) = TotalAndWallet(limits, stakes.MainTotal, random);
                var targetHasMain = random.NextBelow(2) == 0;
                var verdict = BetRules.Admit(1, new BetAsk(gate, handNo, target, total), stakes, limits, wallet, targetHasMain);
                block.Append(Inv($"{string.Join(',', mains)} {string.Join(',', pairs)} {dealerPair} | {gate} {handNo} {target} {total} {wallet} {targetHasMain} => {verdict.Delta} {verdict.Refusal?.ToString() ?? "-"}\n"));
                saw(verdict.Refusal?.ToString() ?? (verdict.IsNoChange ? "betNoChange" : "betTaken"));
            }

            lines.Add(Inv($"solo bets {line} {Hash(block)}"));
        }
    }

    /// <summary>The total asked — none, one short of the least, one past a most, or a plain one — and a wallet around it.</summary>
    private static (long Total, long Wallet) TotalAndWallet(TableLimits limits, long mains, GoldenGenerator random)
    {
        long total = random.NextBelow(6) switch
        {
            0 => 0,
            1 => limits.Stake - 1,
            2 => limits.MainMost + 1,
            3 => limits.SideMost + 1,
            _ => limits.Stake * (1 + random.NextBelow(8)),
        };
        long wallet = random.NextBelow(4) switch
        {
            0 => 0,
            1 => total,
            2 => total + mains,
            _ => limits.MainMost * 10,
        };
        return (total, wallet);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rounds, as the store deals and plays them
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The rounds of one kind of table, each from its own stream: a public table's 20,000, then a solo table's 5,000. A public hand is
    /// written by its player alone, a solo one by its player and its number.
    /// </summary>
    private static void RecordRounds(List<string> lines, Action<string> saw, bool solo)
    {
        var random = new GoldenGenerator(solo ? 20261223 : 20261219);
        string Name(HandKey key) => solo ? Inv($"{key.PlayerId}.{key.HandNo}") : Inv($"{key.PlayerId}");
        var block = new StringBuilder();
        var rounds = solo ? SoloRounds : Rounds;
        for (var r = 0; r < rounds; r++)
        {
            List<HandKey> players = solo
                ? [.. Enumerable.Range(0, 1 + random.NextBelow(HandKey.SoloHands)).Select(handNo => new HandKey(1, handNo))]
                : [.. Enumerable.Range(1, 1 + random.NextBelow(5)).Select(id => new HandKey(id, 0))];
            // A public table seats five: guests take what the players leave, two at most here.
            List<HandKey> guests = solo ? [] : [.. Enumerable.Range(0, Math.Min(random.NextBelow(3), 5 - players.Count)).Select(i => new HandKey(100 + i, 0))];
            var keys = players.Concat(guests).OrderBy(key => key.PlayerId).ThenBy(key => key.HandNo).ToList();

            // The store's deal (XiDachRoundStore.DealAsync): a first card each in order, the dealer's, a second card each, the dealer's.
            var used = new List<Card>();
            var draw = Deck.Drawer(used, random);
            var first = keys.ToDictionary(key => key, _ => draw(used));
            var dealerFirst = draw(used);
            var cards = keys.ToDictionary(key => key, key => new List<Card> { first[key], draw(used) });
            List<Card> dealerTwo = [dealerFirst, draw(used)];
            var dealerNatural = Hand.Of(dealerTwo).IsNatural;

            // The draws: nobody draws past a dealer's natural (Q5); a natural never draws.
            if (!dealerNatural)
            {
                foreach (var key in keys.Where(key => !Hand.Of(cards[key]).IsNatural))
                {
                    if (guests.Contains(key))
                    {
                        while (GuestBrain.Draws(cards[key], random))
                        {
                            cards[key].Add(draw(cards[key]));
                        }

                        continue;
                    }

                    switch (random.NextBelow(4))
                    {
                        case 0:
                            // Stands as dealt.
                            break;
                        case 1:
                            DrawTo(cards[key], 12 + random.NextBelow(9), draw);
                            break;
                        case 2:
                            cards[key].AddRange(AutoDraw.Draws(cards[key], AutoDraw.LeastTarget + random.NextBelow(XiDachVariants.AutoDrawTo21.AutoDrawMost - AutoDraw.LeastTarget + 1), XiDachVariants.AutoDrawTo21.AutoDrawMost, draw));
                            saw("autoDrawInRound");
                            break;
                        default:
                            DrawTo(cards[key], 12 + random.NextBelow(4), draw);
                            cards[key].AddRange(AutoDraw.Draws(cards[key], AutoDraw.LeastTarget, XiDachVariants.AutoDrawTo21.AutoDrawMost, draw));
                            break;
                    }
                }
            }

            // The dealer's turn as the store lays it (XiDachRoundStore.LayPlanAsync): none after its natural, else the plan over every hand
            // but the naturals — none at all when every hand is one.
            var open = dealerNatural ? [] : XiDachOpen(keys, cards);
            var plan = dealerNatural ? null : DealerPlan.Make(dealerTwo, open, draw);
            var dealerCards = plan?.DealerCards ?? dealerTwo;
            int DealerCount(HandKey key) => dealerNatural || Hand.Of(cards[key]).IsNatural ? 2 : plan!.CheckedAt[key];

            // The bets: a main stake on every hand of a player, now and then a pair, a dealer pair, a cross bet on a player or a guest.
            var hands = players.Select(key => new HandBets(
                key,
                cards[key],
                DealerCount(key),
                MainStakes[random.NextBelow(MainStakes.Length)],
                random.NextBelow(3) == 0 ? PairStakes[random.NextBelow(PairStakes.Length)] : 0)).ToList();
            var shown = guests.Select(key => new GuestHand(key.PlayerId, cards[key], DealerCount(key))).ToList();
            var bettors = players.Select(key => key.PlayerId).Distinct().ToList();
            var dealerPairs = bettors.Where(_ => random.NextBelow(4) == 0).Select(id => new DealerPairBet(id, PairStakes[random.NextBelow(PairStakes.Length)])).ToList();
            var crosses = solo
                ? []
                : bettors.SelectMany(id => keys.Select(key => key.PlayerId).Where(target => target != id && random.NextBelow(5) == 0)
                    .Select(target => new CrossBet(id, target, PairStakes[random.NextBelow(PairStakes.Length)]))).ToList();
            var settled = Settlement.Settle(dealerCards, hands, shown, dealerPairs, crosses);
            var doubleLoss = settled.Results.Values.Any(result => result == HandResult.LoseDouble);

            block.Append(Inv($"round {r}\n"));
            foreach (var key in keys)
            {
                var bets = hands.SingleOrDefault(h => h.Key == key);
                block.Append(Inv($"hand {Name(key)} {Codes(cards[key])} {(bets is null ? "guest" : $"{bets.MainStake} {bets.PlayerPairStake}")}\n"));
            }

            block.Append(Inv($"dealer {Codes(dealerCards)}\n"));
            if (plan is not null)
            {
                foreach (var step in plan.Steps)
                {
                    block.Append(Inv($"step {step.Kind} {step.DealerCount} {step.Card?.Code ?? "-"} {string.Join(',', step.Hands.Select(Name))}\n"));
                    saw("step" + step.Kind);
                }

                block.Append("checked " + string.Join(' ', plan.CheckedAt.OrderBy(c => c.Key.PlayerId).ThenBy(c => c.Key.HandNo).Select(c => Inv($"{Name(c.Key)}:{c.Value}"))) + "\n");
                block.Append("offsets " + string.Join(' ', XiDachTimings.AutoDrawTo21.StepOffsets(plan, solo).Select(Span)) + "\n");
                block.Append(Inv($"houseNet {AutoLose.HouseNetOf(plan, hands, shown, dealerPairs, crosses)}\n"));
            }

            block.Append(Inv($"host {Span(XiDachTimings.AutoDrawTo21.Host(plan, solo))} finish {Span(XiDachTimings.AutoDrawTo21.Finish(solo, doubleLoss))} deal {Span(XiDachTimings.AutoDrawTo21.Deal(keys.Count + 1, solo))}\n"));
            foreach (var (key, result) in settled.Results.OrderBy(x => x.Key.PlayerId).ThenBy(x => x.Key.HandNo))
            {
                block.Append(Inv($"result {Name(key)} {result}\n"));
                saw(result.ToString());
            }

            foreach (var player in settled.Players)
            {
                block.Append(Inv($"money {player.PlayerId} {player.Stake} {player.Returned} {player.ExtraDue}\n"));
            }

            block.Append(Inv($"dealerPair {settled.DealerPair} house {settled.HouseNet}\n"));
            Tally(solo, guests.Count, dealerCards, dealerNatural, keys.Select(key => Hand.Of(cards[key])), crosses.Count, saw);
            if ((r + 1) % RoundsPerLine == 0)
            {
                lines.Add(Inv($"{(solo ? "solo rounds" : "rounds")} {r + 1 - RoundsPerLine}-{r} {Hash(block)}"));
                block.Clear();
            }
        }
    }

    /// <summary>The hands the plan checks, in the store's order (XiDachRoundRow.PlannedHands): every hand but the naturals, by player and hand.</summary>
    private static List<OpenHand> XiDachOpen(List<HandKey> keys, Dictionary<HandKey, List<Card>> cards) =>
        [.. keys.Where(key => !Hand.Of(cards[key]).IsNatural).OrderBy(key => key.PlayerId).ThenBy(key => key.HandNo).Select(key => new OpenHand(key, cards[key].Count))];

    private static void Tally(bool solo, int guests, IReadOnlyList<Card> dealerCards, bool dealerNatural, IEnumerable<Hand> hands, int crosses, Action<string> saw)
    {
        saw(solo ? "solo" : "public");
        if (guests > 0)
        {
            saw("withGuests");
        }

        if (crosses > 0)
        {
            saw("withCrosses");
        }

        var dealer = Hand.Of(dealerCards);
        saw("dealer" + dealer.Kind);
        if (dealerNatural)
        {
            saw("dealerNatural");
        }

        if (Showdown.IsPair(dealerCards))
        {
            saw("dealerPair");
        }

        foreach (var hand in hands)
        {
            saw("hand" + hand.Kind);
            if (hand.IsUnderage(Hand.PlayerAge))
            {
                saw("handUnderage");
            }

            if (Showdown.IsPair(hand.Cards))
            {
                saw("handPair");
            }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The admin's levers (THIET-KE §18) and the guests' brain (§19.3)
    // ---------------------------------------------------------------------------------------------------------------------

    private static void RecordLevers(List<string> lines, Action<string> saw)
    {
        var targets = new List<DealerTarget>();
        for (var points = DealerTarget.LeastPoints; points <= DealerTarget.MostPoints; points++)
        {
            targets.Add(DealerTarget.Of(HandKind.Point, points, pair: false));
            targets.Add(DealerTarget.Of(HandKind.Point, points, pair: true));
        }

        foreach (var pair in new[] { false, true })
        {
            targets.Add(DealerTarget.Of(HandKind.Busted, null, pair));
            targets.Add(DealerTarget.Of(HandKind.FiveCards, null, pair));
        }

        targets.Add(DealerTarget.Of(HandKind.Blackjack, null, pair: false));
        targets.Add(DealerTarget.Of(HandKind.DoubleAces, null, pair: true));

        var random = new GoldenGenerator(20261220);
        for (var deal = 0; deal < 2; deal++)
        {
            // The deal: the players' two cards each are out; the dealer's two chosen for each target, with hands open and without.
            var outCards = Draw(2 * (1 + random.NextBelow(5)), random);
            var block = new StringBuilder(Codes(outCards)).Append('\n');
            foreach (var target in targets)
            {
                foreach (var handsOpen in new[] { true, false })
                {
                    var two = DealerLevers.FirstTwo(target, outCards, random, handsOpen);
                    block.Append(Inv($"{target} {handsOpen} => {(two is null ? "none" : Codes(two))}\n"));
                    saw(two is null ? "leverFirstTwoNone" : "leverFirstTwo");
                }
            }

            lines.Add(Inv($"levers deal {deal} {Hash(block)}"));
        }

        for (var round = 0; round < 12; round++)
        {
            // A public round as the plan finds it: one to four players, each hand dealt and drawn, the dealer two cards of no natural.
            var keys = Enumerable.Range(1, 1 + random.NextBelow(4)).Select(id => new HandKey(id, 0)).ToList();
            var used = new List<Card>();
            var draw = Deck.Drawer(used, random);
            var cards = keys.ToDictionary(key => key, _ => new List<Card> { draw(used), draw(used) });
            foreach (var key in keys.Where(key => !Hand.Of(cards[key]).IsNatural))
            {
                DrawTo(cards[key], 12 + random.NextBelow(8), draw);
            }

            List<Card> firstTwo = [draw(used), draw(used)];
            while (Hand.Of(firstTwo).IsNatural)
            {
                firstTwo = [draw(used), draw(used)];
            }

            var outCards = keys.SelectMany(key => cards[key]).ToList();
            var open = XiDachOpen(keys, cards);
            var block = new StringBuilder(Inv($"{string.Join(' ', keys.Select(key => Codes(cards[key])))} | {Codes(firstTwo)}\n"));
            foreach (var target in targets.Where(target => !target.IsNatural))
            {
                var draws = DealerLevers.DrawsFor(target, firstTwo, open, outCards, random);
                block.Append(Inv($"{target} => {(draws is null ? "none" : Codes(draws))}\n"));
                saw(draws is null ? "leverDrawsNone" : "leverDraws");
            }

            var hands = keys.Select(key => new HandBets(key, cards[key], 2, MainStakes[random.NextBelow(MainStakes.Length)], 0)).ToList();
            var dealerPairs = keys.Where(_ => random.NextBelow(3) == 0).Select(key => new DealerPairBet(key.PlayerId, 1_000)).ToList();
            var crosses = keys.Skip(1).Select(key => new CrossBet(keys[0].PlayerId, key.PlayerId, 1_000)).ToList();
            var lost = AutoLose.Draws(firstTwo, open, hands, dealerPairs, crosses, outCards, random);
            var laid = DealerTurns.Lay(firstTwo, open, lost);
            block.Append(Inv($"autoLose {Codes(lost)} houseNet {AutoLose.HouseNetOf(laid, hands, dealerPairs, crosses)} turns {DealerTurns.All(firstTwo, open, outCards).Count}\n"));
            saw("autoLose");
            lines.Add(Inv($"levers round {round} {Hash(block)}"));
        }

        lines.Add("autoLose strikes " + string.Join(' ', StrikePercents.SelectMany(percent =>
            StrikeRolls.Select(roll => Inv($"{percent}/{roll}:{(AutoLose.Strikes(percent, roll) ? 1 : 0)}")))));
    }

    private static readonly int[] StrikePercents = [-1, 0, 1, 50, 99, 100, 101];

    private static readonly int[] StrikeRolls = [0, 49, 50, 98, 99];

    private static void RecordGuests(List<string> lines, Action<string> saw)
    {
        var random = new GoldenGenerator(20261221);
        for (var line = 0; line < 4; line++)
        {
            var block = new StringBuilder();
            for (var i = 0; i < 1_000; i++)
            {
                var cards = Draw(2 + random.NextBelow(3), random);
                var draws = GuestBrain.Draws(cards, random);
                var pause = GuestBrain.Pause(random);
                block.Append(Inv($"{Codes(cards)} {draws} {Span(pause)}\n"));
                saw(draws ? "guestDraws" : "guestStands");
            }

            lines.Add(Inv($"guests {line} {Hash(block)}"));
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    private static string Describe(Hand hand, Action<string> saw)
    {
        saw("kind" + hand.Kind);
        return Inv($"{Codes(hand.Cards)} {hand.Total} {hand.Low} {hand.Lowest} {hand.Kind} {hand.CanDraw} {hand.HasTwoTotals} {hand.IsUnderage(Hand.PlayerAge)} {hand.IsUnderage(Hand.DealerAge)} {Showdown.LosesWhateverTheDealer(hand)} {Showdown.IsPair(hand.Cards)}");
    }

    /// <summary><paramref name="count"/> distinct cards, each a uniform draw of those not out yet.</summary>
    private static List<Card> Draw(int count, IRandomSource random)
    {
        var cards = new List<Card>(count);
        while (cards.Count < count)
        {
            cards.Add(Deck.Draw(cards, random));
        }

        return cards;
    }

    private static void DrawTo(List<Card> cards, int target, Func<IReadOnlyList<Card>, Card> draw)
    {
        var hand = Hand.Of(cards);
        while (hand.CanDraw && hand.Total < target)
        {
            cards.Add(draw(cards));
            hand = Hand.Of(cards);
        }
    }

    /// <summary>A length the clock gives, or "refused" where it refuses the count asked.</summary>
    private static string Bounded(Func<TimeSpan> length)
    {
        try
        {
            return Span(length());
        }
        catch (ArgumentOutOfRangeException)
        {
            return "refused";
        }
    }

    private static string Codes(IEnumerable<Card> cards) => string.Join(',', cards.Select(card => card.Code));

    private static string Span(TimeSpan span) => span.ToString("c", CultureInfo.InvariantCulture);

    private static string Inv(FormattableString text) => FormattableString.Invariant(text);

    private static string Hash(StringBuilder record) => Hash(record.ToString());

    private static string Hash(string record) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record)))[..16].ToLowerInvariant();

    private static string GoldenPath([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "TestData", GoldenName);
}
