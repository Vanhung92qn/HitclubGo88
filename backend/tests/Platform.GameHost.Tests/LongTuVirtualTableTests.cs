using Games.LongTu;
using Platform.Core.Time;
using Platform.GameHost.Games.LongTu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LongTu;
using Platform.Protocol.LongTu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Long Tu's virtual table, pure (docs/cong/go88/HOP-DONG-LONG-TU.md §8.4): the same round gives the same entries on every host, each inside
/// the betting turn that quoted it and never on a cell the round shut; what the table shows, what its guests seem to hold and what the admin
/// page is told are one and the same; its guests leave with the game. And its chat: true to the guest's own round and to the road.
/// </summary>
public sealed class LongTuVirtualTableTests
{
    private static readonly RoundSchedule Schedule = RoundSchedule.Game;
    private static readonly TimeSpan Betting = Schedule.Settles;
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 27, 13, 0, 0, TimeSpan.Zero);

    /// <summary>Turn 3 takes nothing on blue (it cannot win, or its fair quote came out at 1.00 or less): the client's <c>eid -1</c>.</summary>
    private static readonly IReadOnlyList<TurnOdds> Quotes = [new(195, 195), new(160, 260), new(Odds.Closed, 850)];

    /// <summary>The cards turned over by the third betting turn: one a side a turn, the fourth of each only at the result.</summary>
    private static readonly int[] TurnedBlue = [0, 4, 8];

    private static readonly int[] TurnedRed = [1, 5, 9];

    /// <summary>Quotes in hundredths, as the wire carries them.</summary>
    private static readonly int[] Quoted = [195, 200, 1_000, 1_050, 105];

    private static readonly IReadOnlyList<LongTuGuest> Guests =
        [.. Enumerable.Range(1, 600).Select(i => new LongTuGuest(30_000 + i, $"guest{i:000}"))];

    [Fact]
    public void A_round_draws_the_same_entries_on_every_host_each_inside_the_turn_that_quoted_it()
    {
        var span = Betting / RoundRules.Turns;
        var once = LongTuVirtualPlan.ForRound(61_201, Betting, Quotes, Guests);

        Assert.Equal(once.Bets, LongTuVirtualPlan.ForRound(61_201, Betting, Quotes, Guests).Bets);
        Assert.NotEqual(once.Bets, LongTuVirtualPlan.ForRound(61_202, Betting, Quotes, Guests).Bets);

        // 🔴 Every entry is down inside its own turn and before that turn stops taking bets: the table never shows money the game would refuse.
        Assert.True(LongTuVirtualPlan.LastShare <= (Schedule.Turn - Schedule.Denies) / Schedule.Turn, "an entry could fall in the denied seconds");
        Assert.All(once.Bets, bet =>
        {
            var (turn, side) = CellIndex.At(bet.Cell);
            Assert.InRange(bet.At, span * turn, (span * turn) + (span * LongTuVirtualPlan.LastShare));
            Assert.True(Quotes[turn].Takes(side), $"turn {turn} takes nothing on {side}");
            Assert.InRange(bet.Amount, BetAdmission.LeastStake, BetAdmission.MostPerCell);
            Assert.Equal(0, bet.Amount % BetAdmission.Step);
            Assert.True(
                LongTuVirtualPlan.Chips.Any(chip => bet.Amount % chip == 0 && bet.Amount / chip is >= 1 and <= 3),
                $"{bet.Amount} is no click of the table's chips");
        });

        // One cell a turn, one to three turns a guest; about four in five of them bet.
        Assert.All(once.Bets.GroupBy(bet => bet.PlayerId), guest =>
        {
            Assert.InRange(guest.Count(), 1, RoundRules.Turns);
            Assert.Equal(guest.Count(), guest.Select(bet => CellIndex.At(bet.Cell).Turn).Distinct().Count());
        });
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 440, 540);
        Assert.Equal(once.Bets.OrderBy(bet => bet.At).Select(bet => bet.At), once.Bets.Select(bet => bet.At));

        // What it shows grows over the betting and stands still after it.
        Assert.Equal(once.All, once.ShownAt(Betting));
        Assert.True(once.ShownAt(span / 2).Sum() < once.All.Sum());
        Assert.Equal(0, once.ShownAt(TimeSpan.Zero - span).Sum());
        Assert.Equal(0, once.All[CellIndex.Of(2, BetSide.Blue)]);
        Assert.All(Enumerable.Range(0, Cells.Count).Where(cell => cell != CellIndex.Of(2, BetSide.Blue)), cell => Assert.True(once.All[cell] > 0));

        // A round nobody bets in, one with no time to bet in, and one quoted nothing at all.
        Assert.Empty(LongTuVirtualPlan.ForRound(1, Betting, Quotes, Guests, betChance: 0).Bets);
        Assert.Empty(LongTuVirtualPlan.ForRound(1, TimeSpan.Zero, Quotes, Guests).Bets);
        Assert.Empty(LongTuVirtualPlan.ForRound(1, Betting, [], Guests).Bets);
        Assert.Empty(LongTuVirtualPlan.ForRound(1, Betting, [new(0, 0), new(0, 0), new(0, 0)], Guests).Bets);
    }

    [Fact]
    public void A_guests_gold_is_its_own_and_drifts_by_a_tenth_at_most()
    {
        foreach (var guest in Guests)
        {
            var wealth = LongTuGuestPurse.Wealth(guest.PlayerId);
            Assert.InRange(wealth, LongTuGuestPurse.Least, LongTuGuestPurse.Least * 10_000.0);
            for (var counter = 1L; counter < 200; counter += 7)
            {
                Assert.InRange(LongTuGuestPurse.GoldOf(guest.PlayerId, counter), (wealth * 0.9) - 1_000, (wealth * 1.1) + 1_000);
            }
        }

        // Most hold under a million and a few over a billion, and the gold moves from round to round.
        var gold = Guests.Select(guest => LongTuGuestPurse.GoldOf(guest.PlayerId, 5)).ToList();
        Assert.InRange(gold.Count(one => one < 1_000_000) / (double)gold.Count, 0.5, 0.95);
        Assert.Contains(gold, one => one > 1_000_000_000);
        Assert.NotEqual(gold, [.. Guests.Select(guest => LongTuGuestPurse.GoldOf(guest.PlayerId, 6))]);
    }

    [Fact]
    public void The_table_shows_what_it_drew_its_cells_its_seats_and_what_came_back()
    {
        var (table, round) = TableOf();
        var drawn = table.DrawnOf(round)!;
        var half = OpensAt + (Betting / 2);

        var shown = table.ShownAt(round, half);
        Assert.Equal(drawn.Plan.ShownAt(Betting / 2), shown);
        Assert.True(shown.Sum() > 0 && shown.Sum() < table.ShownAt(round, OpensAt + Betting).Sum());

        // What each guest holds adds up, cell by cell, to what the table shows; only the guests with money down are in it.
        var held = table.HoldingsAt(round, half);
        Assert.All(held.Values, cells => Assert.Equal(Cells.Count, cells.Count));
        Assert.Equal(shown, Enumerable.Range(0, Cells.Count).Select(cell => held.Values.Sum(cells => cells[cell])).ToArray());
        Assert.All(held.Values, cells => Assert.True(cells.Sum() > 0));
        Assert.Empty(table.HoldingsAt(round, OpensAt - TimeSpan.FromSeconds(1)));
        Assert.Empty(table.HoldingsAt(null, half));

        // The players' list: what each seems to hold, less what it has put down.
        var guests = table.GuestsAt(round, half);
        var seats = table.SeatsAt(round, half);
        Assert.Equal(guests.Count, seats.Count);
        Assert.All(seats, seat => Assert.Equal(
            Math.Max(0, LongTuGuestPurse.GoldOf(seat.PlayerId, round.Counter) - (held.TryGetValue(seat.PlayerId, out var cells) ? cells.Sum() : 0)),
            seat.Gold));
        Assert.All(seats, seat => Assert.Equal(guests.Single(guest => guest.PlayerId == seat.PlayerId).DisplayName, seat.DisplayName));

        // Settled, the whole round is shown and what came back is on the gold — the game's own rule, nobody's wallet.
        var deal = Deal.Of([0, 4, 8, 12], [1, 5, 9, 17]);
        var paid = round with
        {
            Status = LongTuRoundStatus.Settled,
            SettledAt = round.SettlesAt,
            Reveal = new LongTuReveal(deal.Outcome, ResultSource.Drawn, "key", deal),
        };
        Assert.Equal(RoundOutcome.Red, deal.Outcome);
        Assert.Equal(drawn.Plan.All, table.ShownAt(paid, paid.SettledAt!.Value));
        var after = table.SeatsAt(paid, paid.EndsAt);
        Assert.All(after, seat => Assert.Equal(
            Math.Max(
                0,
                LongTuGuestPurse.GoldOf(seat.PlayerId, paid.Counter)
                    - drawn.BetsOf(seat.PlayerId).Sum(bet => bet.Amount)
                    + drawn.ReturnOf(seat.PlayerId, RoundOutcome.Red)),
            seat.Gold));
        Assert.Contains(after, seat => seat.Gold > LongTuGuestPurse.GoldOf(seat.PlayerId, paid.Counter));

        // The guests leave with the game: none before its first round, none once one ended and no other followed.
        Assert.NotEmpty(table.GuestsAt(paid, paid.EndsAt));
        Assert.Empty(table.GuestsAt(paid, paid.EndsAt + LongTuVirtualTable.LeftAfter));
        Assert.Empty(table.GuestsAt(null, half));
        Assert.Empty(table.SeatsAt(null, half));
    }

    /// <summary>The admin page's figures (V975) are the table's own: its guests, and by cell the money it shows with the guests who hold some.</summary>
    [Fact]
    public void The_admin_page_is_told_what_the_table_shows_the_cells_with_money_alone()
    {
        var (table, round) = TableOf();
        var half = OpensAt + (Betting / 2);

        var told = table.ToldToAdmins(round, half)!;

        Assert.Equal((round.Id, table.GuestsAt(round, half).Count), (told.RoundId, told.People));
        Assert.True(told.People > 0 && told.Gates.Count > 0);
        var shown = table.ShownAt(round, half);
        Assert.Equal(
            Enumerable.Range(0, Cells.Count).Where(cell => shown[cell] > 0).Select(cell => (cell, shown[cell])),
            told.Gates.Select(cell => (cell.Gate, cell.Stake)));
        Assert.All(told.Gates, cell => Assert.InRange(cell.People, 1, told.People));
        Assert.DoesNotContain(told.Gates, cell => cell.Gate == CellIndex.Of(2, BetSide.Blue));
        Assert.Empty(table.ToldToAdmins(round, OpensAt - TimeSpan.FromSeconds(1))!.Gates);
        Assert.Null(table.ToldToAdmins(null, half));
    }

    /// <summary>
    /// Off, the table is not there at all. And a host that has not read the crowd yet draws no round: it would show nobody while another host
    /// shows its guests, so it waits and draws it once it can.
    /// </summary>
    [Fact]
    public void Switched_off_or_before_the_crowd_is_read_it_shows_nobody()
    {
        var (off, round, offCrowd) = UnreadTable(on: false);
        offCrowd.Know(NamesOf(Guests));
        Assert.False(off.Enabled);
        Assert.Null(off.DrawnOf(round));
        Assert.Equal(0, off.ShownAt(round, round.ClosesAt).Sum());
        Assert.Empty(off.GuestsAt(round, round.OpensAt));
        Assert.Empty(off.SeatsAt(round, round.OpensAt));

        var (table, _, crowd) = UnreadTable();
        Assert.Null(table.DrawnOf(round));
        Assert.Equal(0, table.ShownAt(round, round.ClosesAt).Sum());

        crowd.Know([]);
        Assert.Null(table.DrawnOf(round));

        crowd.Know(NamesOf(Guests));
        Assert.NotNull(table.DrawnOf(round));
        Assert.True(table.ShownAt(round, round.ClosesAt).Sum() > 0);

        // Drawn once: the round the host kept is the one it keeps telling, whoever asks again.
        Assert.Same(table.DrawnOf(round), table.DrawnOf(round));
    }

    /// <summary>What a guest says of the result is what the game paid its entries: the paytable's own rule, worked out by hand.</summary>
    [Fact]
    public void A_guest_speaks_of_its_own_round()
    {
        // 10,000 on blue at turn 1 (×1.95) and 50,000 on red at turn 2 (×2.60): 60,000 down.
        LongTuGuestBet[] bets = [new(1, CellIndex.Of(0, BetSide.Blue), 10_000, default), new(1, CellIndex.Of(1, BetSide.Red), 50_000, default)];
        var round = Round(LongTuRoundStatus.Settled);
        var drawn = new LongTuDrawnRound(new LongTuVirtualRound(1, Betting, bets), [new LongTuGuest(1, "one")], Quotes);

        // Red: 50,000 × 2.6 = 130,000 back of 60,000 — ahead by 70,000, at the quote it took.
        Assert.Equal(
            new LongTuTopic(LongTuTalk.Won, (int)BetSide.Red, Amount: 70_000, Odds: 260),
            LongTuGuestChatter.OfTheResult(1, bets, drawn, round, RoundOutcome.Red));

        // Blue: its blue came in at 19,500 and its bigger red went — a side won and it still lost the round.
        Assert.Equal(
            new LongTuTopic(LongTuTalk.Lost, (int)BetSide.Red, (int)RoundOutcome.Blue, Amount: 60_000),
            LongTuGuestChatter.OfTheResult(1, bets, drawn, round, RoundOutcome.Blue));

        // Level: every stake comes back, on whichever side.
        Assert.Equal(
            new LongTuTopic(LongTuTalk.Draw, (int)BetSide.Red, Amount: 60_000),
            LongTuGuestChatter.OfTheResult(1, bets, drawn, round, RoundOutcome.Draw));

        // 10,000 on red at turn 3 (×8.50): 85,000 back, more than three times what went down.
        LongTuGuestBet[] big = [new(2, CellIndex.Of(2, BetSide.Red), 10_000, default)];
        var one = new LongTuDrawnRound(new LongTuVirtualRound(1, Betting, big), [new LongTuGuest(2, "two")], Quotes);
        Assert.Equal(
            new LongTuTopic(LongTuTalk.WonBig, (int)BetSide.Red, Amount: 75_000, Odds: 850),
            LongTuGuestChatter.OfTheResult(2, big, one, round, RoundOutcome.Red));

        // A guest that sat the round out says nothing of it, except that it was a draw.
        Assert.Null(LongTuGuestChatter.OfTheResult(3, [], drawn, round, RoundOutcome.Red));
        Assert.Equal(new LongTuTopic(LongTuTalk.Draw), LongTuGuestChatter.OfTheResult(3, [], drawn, round, RoundOutcome.Draw));
    }

    [Fact]
    public void The_road_is_read_as_it_stands()
    {
        // Red came seven rounds ago and not since; blue has every round after it.
        LongTuPast[] road = [Past(1, RoundOutcome.Red), .. Enumerable.Range(2, 6).Select(sid => Past(sid, RoundOutcome.Blue))];
        var said = Enumerable.Range(0, 50).Select(seed => LongTuGuestChatter.OfTheRoad(road, new Random(seed))!.Value).ToHashSet();

        Assert.Equal(
            [new LongTuTopic(LongTuTalk.Hot, (int)BetSide.Blue), new LongTuTopic(LongTuTalk.Cold, (int)BetSide.Red, Count: 6)],
            said.OrderBy(topic => topic.Side));
        Assert.Null(LongTuGuestChatter.OfTheRoad([], new Random(1)));
        Assert.Null(LongTuGuestChatter.OfTheRoad([Past(1, RoundOutcome.Blue), Past(2, RoundOutcome.Red)], new Random(1)));

        // A side the whole road has not shown: how long it has been gone is not known, so it is not said.
        Assert.DoesNotContain(
            Enumerable.Range(0, 50).Select(seed => LongTuGuestChatter.OfTheRoad([.. road.Skip(1)], new Random(seed))!.Value),
            topic => topic.Talk == LongTuTalk.Cold);

        static LongTuPast Past(long sid, RoundOutcome result) => new(sid, (int)result, [1, 2, 3, 4], [1, 2, 3, 4]);
    }

    [Fact]
    public void A_line_is_one_the_client_shows_and_reads_as_somebodys_own()
    {
        var random = new Random(7);
        var lines = new List<string>();
        foreach (var talk in Enum.GetValues<LongTuTalk>())
        {
            for (var i = 0; i < 400; i++)
            {
                var topic = new LongTuTopic(
                    talk, random.Next(1, 3), random.Next(1, 3), random.Next(2, 9), random.Next(1, 900) * 50_000L, random.Next(105, 2_000));
                if (LongTuChatComposer.Compose(topic, LongTuVoice.Of(random.Next(1, 100_000)), random.Next(24), random) is not { } line)
                {
                    continue;
                }

                Assert.Equal(line.Text, TaiXiuChatCommand.Line(line.Text.Trim()));
                Assert.InRange(line.Text.Length, 1, LongTuChatComposer.MaxLength);
                Assert.DoesNotContain(line.Text, letter => letter is '{' or '}' or '<' or '>' or '&');
                lines.Add(line.Text);
                if (i < 12)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine($"{talk}: {line.Text}");
                }
            }
        }

        // As many people: thousands of lines, most of them read once.
        var keys = lines.Select(LongTuChatComposer.KeyOf).GroupBy(key => key).ToList();
        var most = keys.MaxBy(key => key.Count())!;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"{lines.Count} lines, {keys.Count} of them read apart; the commonest ({most.Key}) {most.Count()} times");
        Assert.True(lines.Count > 5_000, $"{lines.Count} lines");
        Assert.True(keys.Count > 1_500, $"{keys.Count} of {lines.Count} lines read apart");
        Assert.True(most.Count() < lines.Count / 100, $"\"{most.Key}\" is {most.Count()} of {lines.Count} lines");
        Assert.Equal(LongTuChatComposer.KeyOf("Vào XANH điii =))"), LongTuChatComposer.KeyOf("vao xanh di"));

        // A quote as the table prints it, and an amount as a player writes it.
        Assert.Equal(["1,95", "2", "10", "10,5", "1,05"], Quoted.Select(LongTuChatComposer.Quote));
        Assert.Equal("350k", LongTuChatComposer.Money(350_900, random));
    }

    private static (LongTuVirtualTable Table, LongTuRoundRecord Round) TableOf()
    {
        var (table, round, crowd) = UnreadTable();
        crowd.Know(NamesOf(Guests));
        return (table, round);
    }

    private static IReadOnlyList<CrowdName> NamesOf(IReadOnlyList<LongTuGuest> guests) =>
        [.. guests.Select(guest => new CrowdName(guest.PlayerId, guest.DisplayName, OpensAt.AddDays(-30)))];

    private static (LongTuVirtualTable Table, LongTuRoundRecord Round, LongTuCrowd Crowd) UnreadTable(bool on = true)
    {
        // Half the names at the table, the whole of their stint.
        var uses = CrowdUses.Of(
            Guests.Count,
            [new CrowdUse(LongTuGame.GameId, CrowdPlace.None, new CrowdPlace(Guests.Count / 2, CrowdNames.StintMinutes), 0)],
            new Dictionary<long, IReadOnlyList<short>>(),
            []);
        var crowd = new LongTuCrowd(
            new LongTuBotOptions { Enabled = on }, uses, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        return (new LongTuVirtualTable(crowd), Round(LongTuRoundStatus.Open), crowd);
    }

    private static LongTuRoundRecord Round(LongTuRoundStatus status) => new(
        9_012,
        77,
        status,
        OpensAt,
        OpensAt + Schedule.Closes,
        OpensAt + Schedule.Settles,
        OpensAt + Schedule.Ends,
        null,
        null,
        null,
        "0000000000000000000000000000000000000000000000000000000000000000",
        Quotes,
        TurnedBlue,
        TurnedRed,
        null);
}
