using System.Globalization;
using Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno 2415's guests (docs/cong/go88/HOP-DONG-KENO.md §6.1): every ticket they are shown placing is one a player could have placed — a gate
/// of the game, a stake the page sends, while its gates are open and no more than its board holds —, every line fits the page's box and is
/// said once, and nothing they say depends on a round's balls before the page has shown them.
/// </summary>
public sealed class KenoTwentyOfEightyGuestsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 13, 0, 0, TimeSpan.Zero);
    private static readonly TwentyOfEightySchedule Schedule = TwentyOfEightySchedule.Game;

    [Fact]
    public void A_ticket_is_one_a_player_could_have_placed()
    {
        var bets = new KenoTwentyOfEightyGuestBets(new Random(2415));
        var guests = Guests(40);
        var seen = new HashSet<TwentyOfEightyBetType>();
        var told = 0;
        for (var number = 1; number <= 400; number++)
        {
            var round = Open(number);
            var ofRound = new List<KenoTwentyOfEightyGuestBet>();
            for (var now = round.OpensAt; now < round.EndsAt; now = now.AddSeconds(1))
            {
                foreach (var bet in bets.Look(At(round, now), guests, betPercent: 25, now))
                {
                    Assert.Equal(round.Id, bet.RoundId);
                    Assert.InRange(bet.At, round.OpensAt + KenoTwentyOfEightyGuestBets.PageOpensAfter, round.ClosesAt - KenoTwentyOfEightyGuestBets.EndsBefore);
                    Assert.InRange(now, bet.At, bet.At.AddSeconds(1));
                    Assert.Equal(0, bet.Amount % TwentyOfEightyRules.CoinsPerUnit);
                    Assert.True(TwentyOfEightyRules.IsStakeUnits(bet.Amount / TwentyOfEightyRules.CoinsPerUnit), $"{bet.Amount}");
                    Assert.Contains(bet.Guest, guests);
                    ofRound.Add(bet);
                }
            }

            Assert.InRange(ofRound.Count, 0, KenoTwentyOfEightyGuestBets.MostARound);
            Assert.Equal(ofRound, bets.Told);

            // A guest on two gates is on two groups: nobody plays Tài against its own Xỉu.
            Assert.All(ofRound.GroupBy(bet => bet.Guest.PlayerId), own =>
                Assert.Equal(own.Count(), own.Select(bet => TwentyOfEightyBetTypes.GroupOf(bet.Type)).Distinct().Count()));
            seen.UnionWith(ofRound.Select(bet => bet.Type));
            told += ofRound.Count;
        }

        // About ten a round at the evening's peak; every gate of the game played by somebody.
        Assert.InRange(told / 400.0, 7, 13);
        Assert.Equal(TwentyOfEightyBetTypes.All.Order(), seen.Order());
    }

    [Fact]
    public void A_ticket_is_never_told_once_the_bets_are_closed_nor_for_nobody()
    {
        var bets = new KenoTwentyOfEightyGuestBets(new Random(7));
        Assert.Empty(bets.Look(null, Guests(40), betPercent: 100, Start));

        // The host sees the round open, then nothing for its whole betting window: what was drawn for it is late, and told to nobody.
        var round = Open(1);
        Assert.Empty(bets.Look(round, Guests(40), betPercent: 100, round.OpensAt));
        Assert.Empty(bets.Look(round, Guests(40), betPercent: 100, round.ClosesAt));
        Assert.Empty(bets.Look(At(round, round.SettlesAt), Guests(40), betPercent: 100, round.SettlesAt));
        Assert.Empty(bets.Told);

        // A round first seen in its last seconds, a round nobody is in, a dial at nought: nobody bets.
        foreach (var (number, guests, percent, from) in new[] { (2, 40, 100, 38), (3, 0, 100, 0), (4, 40, 0, 0) })
        {
            var other = Open(number);
            for (var second = from; second < 40; second++)
            {
                Assert.Empty(bets.Look(other, Guests(guests), percent, other.OpensAt.AddSeconds(second)));
            }
        }
    }

    [Fact]
    public void Nothing_said_depends_on_the_balls_before_the_round_is_settled_nor_names_them_before_they_have_fallen()
    {
        // Two hosts of one seed over a round that differs in its draw alone. Its row holds the balls from the close on: until the settlement
        // tells them, the two say the very same.
        var (early, late) = (0, 0);
        for (var seed = 0; seed < 80; seed++)
        {
            var (one, other) = (Host(seed), Host(seed));
            var round = Open(1);
            var (balls, others) = (Draw(1_000 + seed), Draw(2_000 + seed));
            Assert.NotEqual(balls.Total, others.Total);
            for (var now = round.OpensAt; now < round.SettlesAt; now = now.AddSeconds(1))
            {
                var said = one(At(round, now, balls), now);
                Assert.Equal(said, other(At(round, now, others), now));
                early += said.Count;
            }

            // Told, but still falling on the page: nobody reads the total out yet.
            var total = balls.Total.ToString(CultureInfo.InvariantCulture);
            for (var now = round.SettlesAt; now < round.EndsAt; now = now.AddSeconds(1))
            {
                var naming = one(At(round, now, balls), now).Count(line => line.Line.Contains(total, StringComparison.Ordinal));
                Assert.True(naming == 0 || now >= round.SettlesAt + KenoTwentyOfEightyGuestTalk.BallsFall, $"{total} named at {now - round.OpensAt}");
                late += naming;
            }
        }

        // The check looked at something: lines before the settlement, and totals read out after it.
        Assert.True(early > 200 && late > 10, $"{early} lines before, {late} totals after");
    }

    [Fact]
    public void The_room_says_no_line_twice_and_keeps_to_its_lines_a_minute()
    {
        var bets = new KenoTwentyOfEightyGuestBets(new Random(11));
        var talk = new KenoTwentyOfEightyGuestTalk(new Random(12));
        var guests = Guests(40);
        var said = new List<(DateTimeOffset At, long By, string Line)>();
        var now = Start;
        for (var number = 1; number <= 150; number++)
        {
            var round = Open(number);
            for (now = round.OpensAt; now < round.EndsAt; now = now.AddSeconds(1))
            {
                var state = At(round, now, Draw(number));
                bets.Look(state, guests, betPercent: 25, now);
                said.AddRange(talk.Look(state, bets.Told, guests, perMinute: 4, lateNight: false, now).Select(line => (now, line.Guest.PlayerId, line.Line)));
            }
        }

        // Three hours: about four lines a minute at most, and most of them said.
        Assert.InRange(said.Count / (now - Start).TotalMinutes, 2, 4.2);
        Assert.All(said, line => Assert.InRange(line.Line.Length, 1, KenoTwentyOfEightyGuestLines.MostLength));
        foreach (var (at, _, line) in said)
        {
            Assert.DoesNotContain(said, other => other.Line == line && other.At > at && other.At < at + KenoTwentyOfEightyGuestTalk.Remembered);
        }

        // No minute shouts: a burst of three on top of the minute's own.
        for (var minute = Start; minute < now; minute = minute.AddMinutes(1))
        {
            Assert.InRange(said.Count(line => line.At >= minute && line.At < minute.AddMinutes(1)), 0, 8);
        }

        // Many of the room speak, none of them all the time.
        Assert.True(said.Select(line => line.By).Distinct().Count() >= 30);
    }

    [Theory]
    [InlineData("Idle")]
    [InlineData("Call")]
    [InlineData("Run")]
    [InlineData("Result")]
    [InlineData("Won")]
    [InlineData("Lost")]
    public void Every_line_is_whole_and_fits_the_pages_box(string topicName)
    {
        var topic = Enum.Parse<KenoTwentyOfEightyTopic>(topicName);
        var random = new Random(5);
        var lines = new HashSet<string>();
        for (var number = 0; number < 6_000; number++)
        {
            var outcome = TwentyOfEightyOutcome.Of(Draw(number));
            var type = TwentyOfEightyBetTypes.All[random.Next(TwentyOfEightyBetTypes.All.Count)];
            if (topic == KenoTwentyOfEightyTopic.Won)
            {
                type = outcome.WinnerOf(TwentyOfEightyBetTypes.GroupOf(type));
            }
            else if (topic == KenoTwentyOfEightyTopic.Lost && outcome.Wins(type))
            {
                continue;
            }

            var told = topic switch
            {
                KenoTwentyOfEightyTopic.Idle => new KenoTwentyOfEightyTold(),
                KenoTwentyOfEightyTopic.Call => new KenoTwentyOfEightyTold(type, 50_000),
                KenoTwentyOfEightyTopic.Run => new KenoTwentyOfEightyTold(type, Count: random.Next(3, 9)),
                KenoTwentyOfEightyTopic.Result => new KenoTwentyOfEightyTold(Outcome: outcome),
                _ => new KenoTwentyOfEightyTold(type, 1_500_000, outcome),
            };
            var line = KenoTwentyOfEightyGuestLines.Say(topic, told, guestId: random.Next(1, 5_000), lateNight: number % 2 == 0, random);
            Assert.NotNull(line);
            Assert.InRange(line.Length, 1, KenoTwentyOfEightyGuestLines.MostLength);
            Assert.True(line.IndexOfAny(['{', '}', '(', '|']) < 0 || line.EndsWith(":((", StringComparison.Ordinal) || line.EndsWith("=((", StringComparison.Ordinal), line);
            Assert.DoesNotContain("  ", line, StringComparison.Ordinal);
            lines.Add(line);
        }

        Assert.True(lines.Count > 300, $"{lines.Count} different lines");
    }

    [Fact]
    public void A_half_runs_from_three_rounds_on_and_only_when_its_start_was_seen()
    {
        // (total, balls of 1..40): 900 Tài chẵn, 901 Tài lẻ, 700 Xỉu chẵn, 701 Xỉu lẻ.
        Assert.Null(Run());
        Assert.Null(Run(700, 900, 901));
        Assert.Equal((TwentyOfEightyBetType.Big, 3), Run(700, 900, 901, 902));
        Assert.Equal((TwentyOfEightyBetType.Even, 4), Run(701, 900, 700, 902, 702));
        Assert.Equal((TwentyOfEightyBetType.Small, 3), Run(900, 700, 701, 703));

        // All it has seen is Tài: it may have run longer than this host knows.
        Assert.Null(Run(900, 901, 902, 903));

        static (TwentyOfEightyBetType, int)? Run(params int[] totals) =>
            KenoTwentyOfEightyGuestTalk.RunOf([.. totals.Select(total => TwentyOfEightyOutcome.Of(total, 10))]);
    }

    [Theory]
    [InlineData(10_000, "10k")]
    [InlineData(950_000, "950k")]
    [InlineData(1_000_000, "1tr")]
    [InlineData(1_500_000, "1tr5")]
    [InlineData(1_850_000, "1tr8")]
    [InlineData(45_000_000, "45tr")]
    public void Coins_are_typed_as_players_type_them(long coins, string typed) => Assert.Equal(typed, KenoTwentyOfEightyGuestLines.Money(coins));

    // One host's guests over a table: a look a second, the lines it says.
    private static Func<KenoTwentyOfEightyRoundRecord, DateTimeOffset, IReadOnlyList<(long By, string Line)>> Host(int seed)
    {
        var bets = new KenoTwentyOfEightyGuestBets(new Random(seed));
        var talk = new KenoTwentyOfEightyGuestTalk(new Random(seed + 1));
        var guests = Guests(40);
        return (round, now) =>
        {
            bets.Look(round, guests, betPercent: 40, now);
            return [.. talk.Look(round, bets.Told, guests, perMinute: 20, lateNight: false, now).Select(line => (line.Guest.PlayerId, line.Line))];
        };
    }

    private static CrowdName[] Guests(int count) =>
        [.. Enumerable.Range(1, count).Select(number => new CrowdName(1_000 + number, $"guest{number:000}", Start.AddDays(-number)))];

    private static TwentyOfEightyDraw Draw(int seed)
    {
        var balls = Enumerable.Range(1, TwentyOfEightyBalls.Count).ToArray();
        new Random(seed).Shuffle(balls);
        return TwentyOfEightyDraw.FromOrder(balls.Take(TwentyOfEightyBalls.Drawn));
    }

    private static KenoTwentyOfEightyRoundRecord Open(int number)
    {
        var opens = Start + ((number - 1) * Schedule.Ends);
        return new KenoTwentyOfEightyRoundRecord(
            number, TwentyOfEightyGame.TableId, number, KenoTwentyOfEightyRoundStatus.Open, opens, opens + Schedule.Closes, opens + Schedule.Settles,
            opens + Schedule.Ends, ClosedAt: null, SettledAt: null, VoidedAt: null, Balls: null, Steered: false);
    }

    // The round's row as it stands at a moment: its balls in it from its close on, three seconds before they are told.
    private static KenoTwentyOfEightyRoundRecord At(KenoTwentyOfEightyRoundRecord round, DateTimeOffset now, TwentyOfEightyDraw? balls = null)
    {
        balls ??= Draw((int)round.Id);
        return now < round.ClosesAt ? round
            : now < round.SettlesAt ? round with { Status = KenoTwentyOfEightyRoundStatus.Closed, ClosedAt = round.ClosesAt, Balls = balls }
            : round with { Status = KenoTwentyOfEightyRoundStatus.Settled, ClosedAt = round.ClosesAt, SettledAt = round.SettlesAt, Balls = balls };
    }
}
