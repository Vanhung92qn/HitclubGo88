using Games.RussianRoulette;
using Platform.Core.Time;
using Platform.GameHost.Games.RussianRoulette;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// Cò Quay Nga's virtual table, pure (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5): the same round gives the same gates on every host, the
/// table's own chips on one to three gates a guest, all down by nine tenths of the betting; what it hands the jackpot at the close is what it
/// showed, name by name; its guests leave with the game. And its chat: true to the guest's own round and to the road, one line of text, never
/// the same while the last ones stand — and 🔴 never a word of the result before the client has fired the live chamber.
/// </summary>
public sealed class RussianRouletteVirtualTableTests
{
    /// <summary>The game's own betting window (§4: bets close at 17 s, the settlement at 20 s).</summary>
    private static readonly TimeSpan Betting = RoundSchedule.Game.Closes;

    private static readonly DateTimeOffset OpensAt = new(2026, 12, 27, 13, 0, 0, TimeSpan.Zero);

    private const string Key = "aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09";

    private static readonly IReadOnlyList<RussianRouletteGuest> Guests =
        [.. Enumerable.Range(1, 240).Select(i => new RussianRouletteGuest(30_000 + i, $"guest{i:000}"))];

    [Fact]
    public void A_round_draws_the_same_gates_on_every_host_with_the_tables_chips_all_down_before_the_close()
    {
        var once = RussianRouletteVirtualPlan.ForRound(88_001, Betting, Guests);

        Assert.Equal(once.Bets, RussianRouletteVirtualPlan.ForRound(88_001, Betting, Guests).Bets);
        Assert.NotEqual(once.Bets, RussianRouletteVirtualPlan.ForRound(88_002, Betting, Guests).Bets);
        Assert.All(once.Bets, bet =>
        {
            Assert.True(Entries.IsEntry(bet.Gate), $"{bet.Gate} is no gate of this game");
            Assert.InRange(bet.At, TimeSpan.Zero, Betting * RussianRouletteVirtualPlan.LastShare);
            Assert.InRange(bet.Amount, BetAdmission.LeastStake, BetAdmission.MostPerGate);
            Assert.Equal(0, bet.Amount % BetAdmission.Step);
            Assert.True(
                RussianRouletteVirtualPlan.Chips.Any(chip => bet.Amount % chip == 0 && bet.Amount / chip is >= 1 and <= 3),
                $"{bet.Amount} is no click of the table's chips");
        });
        Assert.All(once.Bets.GroupBy(bet => bet.PlayerId), guest =>
        {
            Assert.InRange(guest.Count(), 1, 3);
            Assert.Equal(guest.Count(), guest.Select(bet => bet.Gate).Distinct().Count());
        });
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 180, 220);
        Assert.Equal(once.All, once.ShownAt(Betting * RussianRouletteVirtualPlan.LastShare));
        Assert.True(once.ShownAt(Betting / 2).Sum() < once.All.Sum());
        Assert.All(once.All, gate => Assert.True(gate > 0));
        Assert.Empty(RussianRouletteVirtualPlan.ForRound(1, Betting, Guests, betChance: 0).Bets);
        Assert.Empty(RussianRouletteVirtualPlan.ForRound(1, TimeSpan.Zero, Guests).Bets);

        // The two gunmen are the headline buttons: most of the money goes there, and every chamber still gets some.
        var all = once.All;
        var colours = all[Entries.IndexOf(Entries.Green)] + all[Entries.IndexOf(Entries.Red)];
        Assert.True(colours > all.Sum() / 3, $"the gunmen hold {colours} of {all.Sum()}");
    }

    /// <summary>What the pool grows by: one hundredth of the shown stakes (V930). A round is about a minute (§4).</summary>
    [Fact]
    public void A_full_table_shows_some_millions_a_round()
    {
        var mean = Enumerable.Range(1, 300).Average(round => (double)RussianRouletteVirtualPlan.ForRound(round, Betting, Guests).All.Sum());
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"mean shown a round at {Guests.Count} guests: {mean:N0}; pool a day at 0.68 full: {mean * 0.68 / 100 * 86_400 / 58:N0}");

        Assert.InRange(mean, 10_000_000, 200_000_000);
    }

    [Fact]
    public void A_guests_gold_is_its_own_and_drifts_by_a_tenth_at_most()
    {
        foreach (var guest in Guests)
        {
            var wealth = RussianRouletteGuestPurse.Wealth(guest.PlayerId);
            Assert.InRange(wealth, RussianRouletteGuestPurse.Least, RussianRouletteGuestPurse.Least * 10_000.0);
            for (var counter = 1L; counter < 200; counter += 7)
            {
                Assert.InRange(RussianRouletteGuestPurse.GoldOf(guest.PlayerId, counter), (wealth * 0.9) - 1_000, (wealth * 1.1) + 1_000);
            }
        }
    }

    /// <summary>The admin page's figures (V975) are the table's own: its guests, and by gate the money it shows with the guests who hold some.</summary>
    [Fact]
    public void The_admin_page_is_told_what_the_table_shows_the_gates_with_money_alone()
    {
        var (table, round) = TableOf(Guests);
        var half = round.OpensAt + (Betting / 2);
        var told = table.ToldToAdmins(round, half)!;

        Assert.Equal((round.Id, table.GuestsAt(round, half).Count), (told.RoundId, told.People));
        Assert.True(told.People > 0 && told.Gates.Count > 0);
        var shown = table.ShownAt(round, half);
        Assert.Equal(
            Entries.All.Where(gate => shown[Entries.IndexOf(gate)] > 0).Select(gate => (gate, shown[Entries.IndexOf(gate)])),
            told.Gates.Select(gate => (gate.Gate, gate.Stake)));
        Assert.All(told.Gates, gate => Assert.InRange(gate.People, 1, told.People));
        Assert.Empty(table.ToldToAdmins(round, round.OpensAt - TimeSpan.FromSeconds(1))!.Gates);
        Assert.Null(table.ToldToAdmins(null, half));
    }

    [Fact]
    public void The_close_hands_the_jackpot_what_the_table_showed_and_the_guests_leave_with_the_game()
    {
        var (table, round) = TableOf(Guests);
        var closed = round with { Status = RussianRouletteRoundStatus.Closed };

        var shown = table.ShownToTheClose(round)!;
        var gates = table.ShownAt(closed, round.ClosesAt);

        Assert.Equal(gates.Sum(), shown.VirtualStake);
        Assert.True(shown.VirtualStake > 0);
        foreach (var gate in Entries.All)
        {
            Assert.Equal(gates[Entries.IndexOf(gate)], shown.NamesByGate[gate].Sum(name => name.Amount));
            Assert.All(shown.NamesByGate[gate], name => Assert.False(name.Wallet));
            Assert.All(
                shown.NamesByGate[gate],
                name => Assert.Equal(Guests.Single(guest => guest.PlayerId == name.PlayerId).DisplayName, name.DisplayName));
        }

        // Nothing down as the bets open; the count and the list hold the same guests; none once no round follows.
        Assert.Equal(0, table.ShownAt(round, round.OpensAt - TimeSpan.FromSeconds(1)).Sum());
        var count = table.GuestsAt(round, round.OpensAt).Count;
        Assert.True(count > 0);
        Assert.Equal(count, table.PlayersAt(round, round.OpensAt).Count);
        var paid = Paid(round, Outcome.Of(Entries.Green, 3));
        Assert.Equal(count, table.GuestsAt(paid, paid.EndsAt!.Value).Count);
        Assert.Empty(table.GuestsAt(paid, paid.EndsAt.Value + RussianRouletteVirtualTable.LeftAfter));
        Assert.Empty(table.GuestsAt(null, round.OpensAt));
    }

    /// <summary>A guest's gold in 8016 is its purse less what it has down, and what the round gave it back once it is paid.</summary>
    [Fact]
    public void A_guests_gold_follows_its_own_stakes_and_what_the_round_paid()
    {
        var (table, round) = TableOf(Guests);
        var drawn = table.DrawnOf(round)!;
        var bettor = drawn.Plan.Bets[0].PlayerId;
        var staked = drawn.BetsOf(bettor).Sum(bet => bet.Amount);
        var purse = RussianRouletteGuestPurse.GoldOf(bettor, round.Counter);
        var outcome = Outcome.Of(Entries.Green, 3);

        Assert.Equal(purse - staked, table.PlayersAt(round, round.ClosesAt).Single(player => player.PlayerId == bettor).Gold);
        Assert.Equal(
            purse - staked + drawn.ReturnOf(bettor, outcome),
            table.PlayersAt(Paid(round, outcome), round.SettlesAt).Single(player => player.PlayerId == bettor).Gold);
    }

    [Fact]
    public void Switched_off_it_shows_nobody_and_hands_the_jackpot_nothing()
    {
        var (table, round) = TableOf(Guests, on: false);

        Assert.Equal(0, table.ShownAt(round, round.ClosesAt).Sum());
        Assert.Empty(table.GuestsAt(round, round.OpensAt));
        Assert.Empty(table.PlayersAt(round, round.OpensAt));
        Assert.Same(JackpotClose.Nothing, table.ShownToTheClose(round));
    }

    /// <summary>
    /// A host that has not read the crowd yet cannot say who is at the table: null, and the close decides no pop — never "nobody", which would
    /// share the whole pool to the wallets. Read and none found is nobody, and says so: the pool grows by the players alone.
    /// </summary>
    [Fact]
    public void Before_the_crowd_is_read_it_cannot_say_what_it_showed()
    {
        var (table, round, crowd) = UnreadTable();
        Assert.Null(table.ShownToTheClose(round));

        crowd.Know([]);
        Assert.Same(JackpotClose.Nothing, table.ShownToTheClose(round));

        crowd.Know(NamesOf(Guests));
        Assert.True(table.ShownToTheClose(round)!.VirtualStake > 0);
    }

    /// <summary>
    /// 🔴 The round's row carries the outcome from its settlement, but the player sees it only when the live chamber fires, deep inside the
    /// client's show (§4): the chatter waits that long, and seven seconds more on a popped round. Checked against the contract's own table —
    /// the wait is always shorter than the show, so there is a window to speak in, and always longer than the coin toss.
    /// </summary>
    [Fact]
    public void Nothing_is_said_of_the_result_before_the_live_chamber_fires()
    {
        foreach (var chamber in Entries.Chambers6)
        {
            foreach (var popped in (bool[])[false, true])
            {
                var round = Paid(RoundAt(OpensAt), Outcome.Of(Entries.Green, chamber), popped);
                var waits = RussianRouletteGuestChatter.Turning(round);

                Assert.Equal(RussianRouletteGuestChatter.BulletAt(chamber) + (popped ? RussianRouletteGuestChatter.JackpotRun : TimeSpan.Zero), waits);
                Assert.True(waits > RussianRouletteGuestChatter.BeforeTheShots, $"chamber {chamber}: spoken of before the first shot");
                var show = RoundSchedule.ShowsFor(chamber, popped);
                Assert.InRange(show - waits, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(14));
            }
        }

        // A round whose result this host has not read yet waits the longest any round could.
        var unread = RoundAt(OpensAt) with { Status = RussianRouletteRoundStatus.Settled, SettledAt = OpensAt + RoundSchedule.Game.Settles };
        Assert.Equal(
            RussianRouletteGuestChatter.BulletAt(Entries.Chambers) + RussianRouletteGuestChatter.JackpotRun,
            RussianRouletteGuestChatter.Turning(unread));
    }

    /// <summary>What a guest says of the result is what the game paid it: the paytable's own words, worked out by hand.</summary>
    [Fact]
    public void A_guest_speaks_of_its_own_round()
    {
        RussianRouletteGuestBet[] bets = [new(1, Entries.Green, 10_000, default), new(1, 3, 50_000, default)];
        var drawn = new RussianRouletteDrawnRound(
            new RussianRouletteVirtualRound(1, Betting, bets), [new RussianRouletteGuest(1, "one")]);
        var random = new Random(3);

        // Green standing, chamber 2: 10,000 × 2 = 20,000 back of 60,000 — a gate came, and it lost on the round.
        Assert.Equal(
            new RussianRouletteTopic(RussianRouletteTalk.WonLittle, Entries.Green),
            RussianRouletteGuestChatter.OfTheResult(1, bets, drawn, Outcome.Of(Entries.Green, 2), random));

        // Chamber 3 live and green standing (odd chamber ⇒ the other gunman survives... red fired it): 50,000 × 6 + 10,000 × 2 = 320,000
        // back of 60,000.
        var both = Outcome.Of(Entries.Red, 3);
        Assert.Equal(Entries.Green, both.Winner);
        Assert.Equal(
            new RussianRouletteTopic(RussianRouletteTalk.WonBig, 3, Amount: 260_000),
            RussianRouletteGuestChatter.OfTheResult(1, bets, drawn, both, random));

        // Neither: red standing on chamber 4 — the gate it had most on named beside one that came.
        var lost = Outcome.Of(Entries.Red, 4);
        var said = RussianRouletteGuestChatter.OfTheResult(1, bets, drawn, lost, random)!.Value;
        Assert.Equal(new RussianRouletteTopic(RussianRouletteTalk.Lost, 3, said.Other, Amount: 60_000), said);
        Assert.Contains(said.Other, (int[])[Entries.Red, 4]);

        Assert.Null(RussianRouletteGuestChatter.OfTheResult(2, [], drawn, lost, random));
    }

    [Fact]
    public void The_road_is_read_as_it_stands()
    {
        // Chamber 5 was live in the first round of twenty and not since (a chamber comes one round in six: cold after twelve); every other
        // chamber came within the last five; green stood in each of the last three, and red three rounds ago.
        RussianRoulettePast[] road =
        [
            Past(1, Entries.Red, 5), Past(2, Entries.Red, 1), Past(3, Entries.Green, 2), Past(4, Entries.Red, 3), Past(5, Entries.Green, 4),
            Past(6, Entries.Red, 6), Past(7, Entries.Green, 1), Past(8, Entries.Red, 2), Past(9, Entries.Green, 3), Past(10, Entries.Red, 4),
            Past(11, Entries.Green, 6), Past(12, Entries.Red, 1), Past(13, Entries.Green, 2), Past(14, Entries.Red, 3),
            Past(15, Entries.Green, 4), Past(16, Entries.Red, 6), Past(17, Entries.Red, 1), Past(18, Entries.Green, 2),
            Past(19, Entries.Green, 3), Past(20, Entries.Green, 4),
        ];
        var said = Enumerable.Range(0, 60).Select(seed => RussianRouletteGuestChatter.OfTheRoad(road, new Random(seed))!.Value).ToHashSet();

        Assert.Equal(
            [new RussianRouletteTopic(RussianRouletteTalk.Hot, Entries.Green), new RussianRouletteTopic(RussianRouletteTalk.Cold, 5, Count: 19)],
            said.OrderBy(topic => Entries.IndexOf(topic.Gate)));
        Assert.Null(RussianRouletteGuestChatter.OfTheRoad([], new Random(1)));

        // A gate the whole road has not got: how long it has been gone is not known.
        Assert.DoesNotContain(
            Enumerable.Range(0, 60).Select(seed => RussianRouletteGuestChatter.OfTheRoad([.. road.Skip(1)], new Random(seed))!.Value),
            topic => topic.Gate == 5);

        static RussianRoulettePast Past(long sid, int winner, int chamber)
        {
            var outcome = Outcome.Of(chamber % 2 == 0 ? winner : Entries.OtherColour(winner), chamber);
            return new RussianRoulettePast(sid, outcome.Starter, outcome.Winner, outcome.Chamber);
        }
    }

    [Fact]
    public void A_line_is_one_the_client_shows_and_reads_as_somebodys_own()
    {
        var random = new Random(7);
        var lines = new List<string>();
        foreach (var talk in Enum.GetValues<RussianRouletteTalk>())
        {
            for (var i = 0; i < 400; i++)
            {
                var topic = new RussianRouletteTopic(
                    talk,
                    Entries.All[random.Next(Entries.All.Count)],
                    Entries.All[random.Next(Entries.All.Count)],
                    random.Next(2, 9),
                    talk == RussianRouletteTalk.Pool ? 1_234_000_000 : random.Next(1, 900) * 50_000L);
                if (RussianRouletteChatComposer.Compose(topic, RussianRouletteVoice.Of(random.Next(1, 100_000)), random.Next(24), random)
                    is not { } line)
                {
                    continue;
                }

                Assert.Equal(line.Text, TaiXiuChatCommand.Line(line.Text.Trim()));
                Assert.InRange(line.Text.Length, 1, RussianRouletteChatComposer.MaxLength);
                Assert.DoesNotContain(line.Text, letter => letter is '{' or '}' or '<' or '>' or '&');
                lines.Add(line.Text);
                if (i < 14)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine($"{talk}: {line.Text}");
                }
            }
        }

        // As many people: thousands of lines, most of them read once.
        Assert.True(lines.Count > 6_000, $"{lines.Count} lines");
        Assert.True(lines.Select(RussianRouletteChatComposer.KeyOf).Distinct().Count() > lines.Count / 3);
        Assert.Equal(RussianRouletteChatComposer.KeyOf("Vào VIÊN 3 điii =))"), RussianRouletteChatComposer.KeyOf("vao vien 3 di"));
        Assert.Equal("350k", RussianRouletteChatComposer.Money(350_900, random));
    }

    private static (RussianRouletteVirtualTable Table, RussianRouletteRoundRecord Round) TableOf(
        IReadOnlyList<RussianRouletteGuest> names, bool on = true)
    {
        var (table, round, crowd) = UnreadTable(on);
        crowd.Know(NamesOf(names));
        return (table, round);
    }

    private static IReadOnlyList<RussianRouletteCrowdName> NamesOf(IReadOnlyList<RussianRouletteGuest> names) =>
        [.. names.Select(name => new RussianRouletteCrowdName(name.PlayerId, name.DisplayName, OpensAt.AddDays(-30)))];

    private static (RussianRouletteVirtualTable Table, RussianRouletteRoundRecord Round, RussianRouletteCrowd Crowd) UnreadTable(bool on = true)
    {
        // Half the names at the table, the whole of their stint.
        var uses = CrowdUses.Of(
            Guests.Count,
            [new CrowdUse(RussianRouletteGame.GameId, CrowdPlace.None, new CrowdPlace(Guests.Count / 2, CrowdNames.StintMinutes), 0)],
            new Dictionary<long, IReadOnlyList<short>>(),
            []);
        var crowd = new RussianRouletteCrowd(
            new RussianRouletteBotOptions { Enabled = on }, uses, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        return (new RussianRouletteVirtualTable(crowd), RoundAt(OpensAt), crowd);
    }

    private static RussianRouletteRoundRecord RoundAt(DateTimeOffset opensAt) => new(
        902,
        88,
        RussianRouletteRoundStatus.Open,
        opensAt,
        opensAt + RoundSchedule.Game.Closes,
        opensAt + RoundSchedule.Game.Settles,
        null,
        null,
        null,
        null,
        Commitment.Of(88, Outcome.Of(Entries.Green, 1), Key),
        null);

    /// <summary>The round settled on <paramref name="outcome"/>, its show as long as the client plays it.</summary>
    private static RussianRouletteRoundRecord Paid(RussianRouletteRoundRecord round, Outcome outcome, bool popped = false) => round with
    {
        Status = RussianRouletteRoundStatus.Settled,
        SettledAt = round.SettlesAt,
        EndsAt = round.OpensAt + RoundSchedule.Game.EndsFor(outcome.Chamber, popped),
        Reveal = new RussianRouletteReveal(
            outcome,
            popped ? ResultSource.Jackpot : ResultSource.Drawn,
            popped ? JackpotReels.Pop(outcome) : JackpotReels.Of([1, 2, 3]),
            Key),
    };
}
