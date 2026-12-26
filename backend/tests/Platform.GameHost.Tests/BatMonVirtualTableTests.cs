using Games.BatMon;
using Platform.Core.Time;
using Platform.GameHost.Games.BatMon;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn's virtual table, pure (docs/cong/go88/HOP-DONG-BAT-MON.md §8.5): the same round gives the same entries on every host, the table's own
/// chips on one to three gates a guest, all down by nine tenths of the betting; what it hands the jackpot at the close is what it showed, name by
/// name; its guests leave with the game. And its chat: true to the guest's own round and to the road, one line of text, never the same while the
/// last ones stand.
/// </summary>
public sealed class BatMonVirtualTableTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(22);
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 26, 13, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<BatMonGuest> Guests = [.. Enumerable.Range(1, 600).Select(i => new BatMonGuest(20_000 + i, $"guest{i:000}"))];

    [Fact]
    public void A_round_draws_the_same_entries_on_every_host_with_the_tables_chips_all_down_before_the_close()
    {
        var once = BatMonVirtualPlan.ForRound(77_001, Betting, Guests);

        Assert.Equal(once.Bets, BatMonVirtualPlan.ForRound(77_001, Betting, Guests).Bets);
        Assert.NotEqual(once.Bets, BatMonVirtualPlan.ForRound(77_002, Betting, Guests).Bets);
        Assert.All(once.Bets, bet =>
        {
            Assert.InRange(bet.At, TimeSpan.Zero, Betting * BatMonVirtualPlan.LastShare);
            Assert.InRange(bet.Amount, BetAdmission.LeastStake, BetAdmission.MostPerGate);
            Assert.True(BatMonVirtualPlan.Chips.Any(chip => bet.Amount % chip == 0 && bet.Amount / chip is >= 1 and <= 3), $"{bet.Amount} is no click of the table's chips");
        });
        Assert.All(once.Bets.GroupBy(bet => bet.PlayerId), guest =>
        {
            Assert.InRange(guest.Count(), 1, 3);
            Assert.Equal(guest.Count(), guest.Select(bet => bet.Gate).Distinct().Count());
        });
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 480, 540);
        Assert.Equal(once.All, once.ShownAt(Betting * BatMonVirtualPlan.LastShare));
        Assert.True(once.ShownAt(Betting / 2).Sum() < once.All.Sum());
        Assert.All(once.All, gate => Assert.True(gate > 0));
        Assert.Empty(BatMonVirtualPlan.ForRound(1, Betting, Guests, betChance: 0).Bets);
        Assert.Empty(BatMonVirtualPlan.ForRound(1, TimeSpan.Zero, Guests).Bets);
    }

    /// <summary>What the pool grows by: one hundredth of the shown stakes (V750). The day's mean is about seven tenths of a full table's.</summary>
    [Fact]
    public void A_full_table_shows_some_tens_of_millions_a_round()
    {
        var mean = Enumerable.Range(1, 300).Average(round => (double)BatMonVirtualPlan.ForRound(round, Betting, Guests).All.Sum());
        TestContext.Current.TestOutputHelper?.WriteLine($"mean shown a round at 600 guests: {mean:N0}; pool a day at 0.68 full: {mean * 0.68 / 100 * 86_400 / 43:N0}");

        Assert.InRange(mean, 30_000_000, 200_000_000);
    }

    [Fact]
    public void A_guests_gold_is_its_own_and_drifts_by_a_tenth_at_most()
    {
        foreach (var guest in Guests)
        {
            var wealth = BatMonGuestPurse.Wealth(guest.PlayerId);
            Assert.InRange(wealth, BatMonGuestPurse.Least, BatMonGuestPurse.Least * 10_000.0);
            for (var counter = 1L; counter < 200; counter += 7)
            {
                Assert.InRange(BatMonGuestPurse.GoldOf(guest.PlayerId, counter), (wealth * 0.9) - 1_000, (wealth * 1.1) + 1_000);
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
            Enumerable.Range(0, Wheels.Gates).Where(gate => shown[gate] > 0).Select(gate => (gate, shown[gate])),
            told.Gates.Select(gate => (gate.Gate, gate.Stake)));
        Assert.All(told.Gates, gate => Assert.InRange(gate.People, 1, told.People));
        Assert.Empty(table.ToldToAdmins(round, round.OpensAt - TimeSpan.FromSeconds(1))!.Gates);
        Assert.Null(table.ToldToAdmins(null, half));
    }

    [Fact]
    public void The_close_hands_the_jackpot_what_the_table_showed_and_the_guests_leave_with_the_game()
    {
        var (table, round) = TableOf(Guests);
        var closed = round with { Status = BatMonRoundStatus.Closed };

        var shown = table.ShownToTheClose(round)!;
        var gates = table.ShownAt(closed, round.ClosesAt);

        Assert.Equal(gates.Sum(), shown.VirtualStake);
        Assert.True(shown.VirtualStake > 0);
        for (var gate = 0; gate < Wheels.Gates; gate++)
        {
            Assert.Equal(gates[gate], shown.NamesByGate[gate].Sum(name => name.Amount));
            Assert.All(shown.NamesByGate[gate], name => Assert.False(name.Wallet));
            Assert.All(shown.NamesByGate[gate], name => Assert.Equal(Guests.Single(guest => guest.PlayerId == name.PlayerId).DisplayName, name.DisplayName));
        }

        // Nothing down as the bets open; the count and the list hold the same guests; none once no round follows.
        Assert.Equal(0, table.ShownAt(round, round.OpensAt - TimeSpan.FromSeconds(1)).Sum());
        var count = table.GuestsAt(round, round.OpensAt).Count;
        Assert.True(count > 0);
        Assert.Equal(count, table.PlayersAt(round, round.OpensAt).Count);
        var paid = round with { Status = BatMonRoundStatus.Settled, SettledAt = round.SettlesAt, Outcome = Outcome.Of([0, 1, 2, 3]), Bonus = BonusCells.Of([0, 0, 0, 0]) };
        Assert.Equal(count, table.GuestsAt(paid, paid.EndsAt).Count);
        Assert.Empty(table.GuestsAt(paid, paid.EndsAt + BatMonVirtualTable.LeftAfter));
        Assert.Empty(table.GuestsAt(null, round.OpensAt));
    }

    [Fact]
    public void Switched_off_it_shows_nobody_and_hands_the_jackpot_nothing()
    {
        var (table, round) = TableOf(Guests, on: false);

        Assert.Equal(0, table.ShownAt(round, round.ClosesAt).Sum());
        Assert.Empty(table.GuestsAt(round, round.OpensAt));
        Assert.Empty(table.PlayersAt(round, round.OpensAt));
        Assert.Same(Platform.Infrastructure.Games.Jackpot.JackpotClose.Nothing, table.ShownToTheClose(round));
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
        Assert.Same(Platform.Infrastructure.Games.Jackpot.JackpotClose.Nothing, table.ShownToTheClose(round));

        crowd.Know(NamesOf(Guests));
        Assert.True(table.ShownToTheClose(round)!.VirtualStake > 0);
    }

    /// <summary>What a guest says of the result is what the game paid it: the paytable's own words, worked out by hand.</summary>
    [Fact]
    public void A_guest_speaks_of_its_own_round()
    {
        BatMonGuestBet[] bets = [new(1, 4, 10_000, default), new(1, 6, 50_000, default)];
        var drawn = new BatMonDrawnRound(new BatMonVirtualRound(1, Betting, bets), [new BatMonGuest(1, "one")]);
        var noBonus = BonusCells.Of([0, 0, 0, 0]);

        // Violet once: 50,000 × 2 = 100,000 back of 60,000.
        Assert.Equal(new BatMonTopic(BatMonTalk.Won, 6, Amount: 40_000), BatMonGuestChatter.OfTheResult(1, bets, drawn, Outcome.Of([6, 1, 2, 3]), noBonus));
        // Red once: 20,000 back of 60,000 — a gate came, and it lost on the round.
        Assert.Equal(new BatMonTopic(BatMonTalk.WonLittle, 4), BatMonGuestChatter.OfTheResult(1, bets, drawn, Outcome.Of([4, 1, 2, 3]), noBonus));
        // Violet three times: 50,000 × 5 = 250,000 back of 60,000.
        Assert.Equal(new BatMonTopic(BatMonTalk.WonBig, 6, Count: 3, Amount: 190_000), BatMonGuestChatter.OfTheResult(1, bets, drawn, Outcome.Of([6, 6, 6, 3]), noBonus));
        // Neither: the green that came twice named beside the gate it had most on.
        Assert.Equal(new BatMonTopic(BatMonTalk.Lost, 6, 1, Amount: 60_000), BatMonGuestChatter.OfTheResult(1, bets, drawn, Outcome.Of([1, 1, 2, 3]), noBonus));
        Assert.Null(BatMonGuestChatter.OfTheResult(2, [], drawn, Outcome.Of([1, 1, 2, 3]), noBonus));
    }

    [Fact]
    public void The_road_is_read_as_it_stands()
    {
        // Gate 7 came six rounds ago and not since; gate 2 in each of the last three; every other gate twice in the last five.
        BatMonPast[] road =
        [
            Past(1, 7, 0, 1, 3), Past(2, 0, 1, 3, 4), Past(3, 5, 6, 0, 1), Past(4, 2, 3, 4, 5), Past(5, 2, 6, 0, 1), Past(6, 2, 3, 4, 5),
        ];
        var said = Enumerable.Range(0, 50).Select(seed => BatMonGuestChatter.OfTheRoad(road, new Random(seed))!.Value).ToHashSet();

        Assert.Equal([new BatMonTopic(BatMonTalk.Hot, 2), new BatMonTopic(BatMonTalk.Cold, 7, Count: 5)], said.OrderBy(topic => topic.Gate));
        Assert.Null(BatMonGuestChatter.OfTheRoad([], new Random(1)));
        // A gate the whole road has not got: how long it has been gone is not known.
        Assert.DoesNotContain(
            Enumerable.Range(0, 50).Select(seed => BatMonGuestChatter.OfTheRoad([.. road.Skip(1)], new Random(seed))!.Value), topic => topic.Gate == 7);

        static BatMonPast Past(long sid, params int[] gates) => new(sid, Wheels.CellsOfGates(gates));
    }

    [Fact]
    public void A_line_is_one_the_client_shows_and_reads_as_somebodys_own()
    {
        var random = new Random(7);
        var lines = new List<string>();
        foreach (var talk in Enum.GetValues<BatMonTalk>())
        {
            for (var i = 0; i < 400; i++)
            {
                var topic = new BatMonTopic(talk, random.Next(8), random.Next(8), random.Next(2, 9), talk == BatMonTalk.Pool ? 1_234_000_000 : random.Next(1, 900) * 50_000L);
                if (BatMonChatComposer.Compose(topic, BatMonVoice.Of(random.Next(1, 100_000)), random.Next(24), random) is not { } line)
                {
                    continue;
                }

                Assert.Equal(line.Text, TaiXiuChatCommand.Line(line.Text.Trim()));
                Assert.InRange(line.Text.Length, 1, BatMonChatCommand.MaxLength);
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
        Assert.True(lines.Select(BatMonChatComposer.KeyOf).Distinct().Count() > lines.Count / 3);
        Assert.Equal(BatMonChatComposer.KeyOf("Vào ĐỎ điii =))"), BatMonChatComposer.KeyOf("vao do di"));
        Assert.Equal("350k", BatMonChatComposer.Money(350_900, random));
    }

    private static (BatMonVirtualTable Table, BatMonRoundRecord Round) TableOf(IReadOnlyList<BatMonGuest> names, bool on = true)
    {
        var (table, round, crowd) = UnreadTable(on);
        crowd.Know(NamesOf(names));
        return (table, round);
    }

    private static IReadOnlyList<BatMonCrowdName> NamesOf(IReadOnlyList<BatMonGuest> names) =>
        [.. names.Select(name => new BatMonCrowdName(name.PlayerId, name.DisplayName, OpensAt.AddDays(-30)))];

    private static (BatMonVirtualTable Table, BatMonRoundRecord Round, BatMonCrowd Crowd) UnreadTable(bool on = true)
    {
        // Half the names at the table, the whole of their stint.
        var uses = CrowdUses.Of(
            Guests.Count,
            [new CrowdUse(BatMonGame.GameId, CrowdPlace.None, new CrowdPlace(Guests.Count / 2, CrowdNames.StintMinutes), 0)],
            new Dictionary<long, IReadOnlyList<short>>(),
            []);
        var crowd = new BatMonCrowd(new BatMonBotOptions { Enabled = on }, uses, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        var round = new BatMonRoundRecord(
            901, 77, BatMonRoundStatus.Open, OpensAt, OpensAt + Betting, OpensAt.AddSeconds(25), OpensAt.AddSeconds(43), null, null, null, null, null, false, false);
        return (new BatMonVirtualTable(crowd), round, crowd);
    }
}
