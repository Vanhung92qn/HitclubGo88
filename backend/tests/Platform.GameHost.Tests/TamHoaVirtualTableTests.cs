using Games.TamHoa;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TamHoa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa's virtual table, pure (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5): the same round gives the same stakes on every host, the table's own
/// chips on one to three gates a guest, all down by nine tenths of the betting; what it hands the jackpot at the close is what it showed, name by
/// name; its guests leave with the game. And its chat: true to the guest's own round and to the road, nothing of a result before the wheel
/// stopped, one line of text, never the same while the last ones stand. Bát Môn's tests, on this game.
/// </summary>
public sealed class TamHoaVirtualTableTests
{
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(10);
    private static readonly DateTimeOffset OpensAt = new(2026, 12, 29, 13, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<TamHoaGuest> Guests = [.. Enumerable.Range(1, 600).Select(i => new TamHoaGuest(20_000 + i, $"guest{i:000}"))];

    /// <summary>
    /// The client asks 25 a page, draws 24 and counts its pages by 24 (<c>DW_PopupPlayerList.prefab:973</c>, DPL:31-36, 55): the server's pages
    /// must be 24 too, or every twenty-fifth player is never seen and the last page can be empty, which the client cannot leave (contract §12, TH3).
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(24)]
    [InlineData(25)]
    [InlineData(49)]
    [InlineData(50)]
    [InlineData(301)]
    public void The_list_of_players_turns_page_by_page_as_the_client_counts_them_with_everybody_on_it_once(int players)
    {
        const int Asked = 25;
        const int Drawn = 24;
        var all = Enumerable.Range(1, players).ToList();
        var pages = (players + Drawn - 1) / Drawn;

        var shown = Enumerable.Range(0, pages).Select(page => TamHoaNarrator.PageOf(all, page, Asked)).ToList();

        Assert.All(shown, page => Assert.InRange(page.Count, 1, Drawn));
        Assert.Equal(all, shown.SelectMany(page => page));
    }

    [Fact]
    public void A_round_draws_the_same_stakes_on_every_host_with_the_tables_chips_all_down_before_the_close()
    {
        var once = TamHoaVirtualPlan.ForRound(77_001, Betting, Guests);

        Assert.Equal(once.Bets, TamHoaVirtualPlan.ForRound(77_001, Betting, Guests).Bets);
        Assert.NotEqual(once.Bets, TamHoaVirtualPlan.ForRound(77_002, Betting, Guests).Bets);
        Assert.All(once.Bets, bet =>
        {
            Assert.True(Wheel.IsGate(bet.Gate));
            Assert.InRange(bet.At, TimeSpan.Zero, Betting * TamHoaVirtualPlan.LastShare);
            Assert.InRange(bet.Amount, BetAdmission.LeastStake, BetAdmission.MostPerGate);
            Assert.True(TamHoaVirtualPlan.Chips.Any(chip => bet.Amount % chip == 0 && bet.Amount / chip is >= 1 and <= 3), $"{bet.Amount} is no click of the table's chips");
        });
        Assert.All(once.Bets.GroupBy(bet => bet.PlayerId), guest =>
        {
            Assert.InRange(guest.Count(), 1, 3);
            Assert.Equal(guest.Count(), guest.Select(bet => bet.Gate).Distinct().Count());
        });
        // 85 % of six hundred.
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 480, 540);
        Assert.Equal(once.All, once.ShownAt(Betting * TamHoaVirtualPlan.LastShare));
        Assert.True(once.ShownAt(Betting / 2).Sum() < once.All.Sum());
        Assert.All(once.All, gate => Assert.True(gate > 0));
        Assert.Empty(TamHoaVirtualPlan.ForRound(1, Betting, Guests, betChance: 0).Bets);
        Assert.Empty(TamHoaVirtualPlan.ForRound(1, TimeSpan.Zero, Guests).Bets);
    }

    /// <summary>What the pool grows by: one hundredth of the shown stakes (V790), at the 300 guests V1130 gives the table at its fullest.</summary>
    [Fact]
    public void A_full_table_shows_some_tens_of_millions_a_round_and_no_gate_always_leads()
    {
        IReadOnlyList<TamHoaGuest> full = [.. Guests.Take(300)];
        var rounds = Enumerable.Range(1, 300).Select(round => TamHoaVirtualPlan.ForRound(round, Betting, full).All).ToList();
        var mean = rounds.Average(gates => (double)gates.Sum());
        TestContext.Current.TestOutputHelper?.WriteLine($"mean shown a round at 300 guests: {mean:N0}; pool a day at 0.68 full: {mean * 0.68 / 100 * 86_400 / 43:N0}");

        Assert.InRange(mean, 10_000_000, 120_000_000);
        Assert.All(Enumerable.Range(0, Wheel.Gates), gate => Assert.InRange(rounds.Count(gates => gates[gate] == gates.Max()), 60, 150));
    }

    [Fact]
    public void A_guests_gold_is_its_own_and_drifts_by_a_tenth_at_most()
    {
        foreach (var guest in Guests)
        {
            var wealth = TamHoaGuestPurse.Wealth(guest.PlayerId);
            Assert.InRange(wealth, TamHoaGuestPurse.Least, TamHoaGuestPurse.Least * 10_000.0);
            for (var counter = 1L; counter < 200; counter += 7)
            {
                Assert.InRange(TamHoaGuestPurse.GoldOf(guest.PlayerId, counter), (wealth * 0.9) - 1_000, (wealth * 1.1) + 1_000);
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
            Wheel.All.Where(gate => shown[gate - Wheel.First] > 0).Select(gate => (gate, shown[gate - Wheel.First])),
            told.Gates.Select(gate => (gate.Gate, gate.Stake)));
        var (onGate, betting) = table.BettorsAt(round, half);
        Assert.Equal(told.Gates.Select(gate => gate.People), told.Gates.Select(gate => onGate[gate.Gate - Wheel.First]));
        Assert.InRange(betting, onGate.Max(), told.People);
        Assert.Empty(table.ToldToAdmins(round, round.OpensAt - TimeSpan.FromSeconds(1))!.Gates);
        Assert.Null(table.ToldToAdmins(null, half));
    }

    [Fact]
    public void The_close_hands_the_jackpot_what_the_table_showed_and_the_guests_leave_with_the_game()
    {
        var (table, round) = TableOf(Guests);
        var closed = round with { Status = TamHoaRoundStatus.Closed };

        var shown = table.ShownToTheClose(round)!;
        var gates = table.ShownAt(closed, round.ClosesAt);

        Assert.Equal(gates.Sum(), shown.VirtualStake);
        Assert.True(shown.VirtualStake > 0);
        foreach (var gate in Wheel.All)
        {
            Assert.Equal(gates[gate - Wheel.First], shown.NamesByGate[gate].Sum(name => name.Amount));
            Assert.All(shown.NamesByGate[gate], name => Assert.False(name.Wallet));
            Assert.All(shown.NamesByGate[gate], name => Assert.Equal(Guests.Single(guest => guest.PlayerId == name.PlayerId).DisplayName, name.DisplayName));
        }

        // Nothing down as the bets open; the count and the list hold the same guests; none once no round follows.
        Assert.Equal(0, table.ShownAt(round, round.OpensAt - TimeSpan.FromSeconds(1)).Sum());
        var count = table.GuestsAt(round, round.OpensAt).Count;
        Assert.True(count > 0);
        Assert.Equal(count, table.PlayersAt(round, round.OpensAt).Count);
        var paid = Paid(round, 2, ResultSource.Drawn);
        Assert.Equal(count, table.GuestsAt(paid, paid.EndsAt).Count);
        Assert.Empty(table.GuestsAt(paid, paid.EndsAt + TamHoaVirtualTable.LeftAfter));
        Assert.Empty(table.GuestsAt(null, round.OpensAt));

        // Once paid, a guest's gold has what the game's paytable gives its stakes back.
        var before = table.PlayersAt(closed, round.ClosesAt).ToDictionary(player => player.DisplayName, player => player.Gold);
        var drawn = table.DrawnOf(round)!;
        Assert.All(table.PlayersAt(paid, paid.SettledAt!.Value), player =>
        {
            var id = Guests.Single(guest => guest.DisplayName == player.DisplayName).PlayerId;
            Assert.Equal(before[player.DisplayName] + (drawn.BetsOf(id).Where(bet => bet.Gate == 2).Sum(bet => bet.Amount) * 294 / 100), player.Gold);
        });
    }

    [Fact]
    public void Switched_off_it_shows_nobody_and_hands_the_jackpot_nothing()
    {
        var (table, round) = TableOf(Guests, on: false);

        Assert.Equal(0, table.ShownAt(round, round.ClosesAt).Sum());
        Assert.Equal(0, table.BettorsAt(round, round.ClosesAt).Betting);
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

    /// <summary>What a guest says of the result is what the game paid it: 2.94 on the gate shown, worked out by hand.</summary>
    [Fact]
    public void A_guest_speaks_of_its_own_round()
    {
        TamHoaGuestBet[] bets = [new(1, 1, 10_000, default), new(1, 3, 50_000, default)];
        var drawn = new TamHoaDrawnRound(new TamHoaVirtualRound(1, Betting, bets), [new TamHoaGuest(1, "one")]);

        // Blue: 50,000 × 2.94 = 147,000 back of 60,000.
        Assert.Equal(new TamHoaTopic(TamHoaTalk.Won, 3, Amount: 87_000), TamHoaGuestChatter.OfTheResult(1, bets, drawn, 3));
        // Red: 29,400 back of 60,000 — a gate came, and it lost on the round.
        Assert.Equal(new TamHoaTopic(TamHoaTalk.WonLittle, 1), TamHoaGuestChatter.OfTheResult(1, bets, drawn, 1));
        // Green, where it has nothing: the gate that came named beside the one it had most on.
        Assert.Equal(new TamHoaTopic(TamHoaTalk.Lost, 3, 2, Amount: 60_000), TamHoaGuestChatter.OfTheResult(1, bets, drawn, 2));
        Assert.Null(TamHoaGuestChatter.OfTheResult(2, [], drawn, 2));

        // Two million on green: 5,880,000 back, 3,880,000 ahead.
        TamHoaGuestBet[] large = [new(1, 2, 2_000_000, default)];
        var rich = new TamHoaDrawnRound(new TamHoaVirtualRound(1, Betting, large), [new TamHoaGuest(1, "one")]);
        Assert.Equal(new TamHoaTopic(TamHoaTalk.WonBig, 2, Amount: 3_880_000), TamHoaGuestChatter.OfTheResult(1, large, rich, 2));
    }

    /// <summary>
    /// 🔴 The result is out only once the wheel has stopped on the client: fourteen seconds from its 11006 (contract §4), and a pop's
    /// congratulation 4.2 seconds later. The chatter waits past both.
    /// </summary>
    [Fact]
    public void Nothing_is_said_of_a_result_before_the_wheel_has_stopped()
    {
        var (_, round) = TableOf(Guests);

        Assert.True(TamHoaGuestChatter.Turning(Paid(round, 1, ResultSource.Drawn)) > TimeSpan.FromSeconds(14));
        Assert.True(TamHoaGuestChatter.Turning(Paid(round, 1, ResultSource.Jackpot)) > TimeSpan.FromSeconds(18.2));
    }

    [Fact]
    public void The_road_is_read_as_it_stands()
    {
        // Blue once, seven rounds ago, and not since; red in each of the last three.
        int[] road = [2, 3, 1, 2, 2, 1, 2, 1, 1, 1];
        var said = Enumerable.Range(0, 50).Select(seed => TamHoaGuestChatter.OfTheRoad(Road(road), new Random(seed))!.Value).ToHashSet();

        Assert.Equal(
            [new TamHoaTopic(TamHoaTalk.Hot, 1, Count: 3), new TamHoaTopic(TamHoaTalk.Cold, 3, Count: 8)],
            said.OrderBy(topic => topic.Gate));
        Assert.Null(TamHoaGuestChatter.OfTheRoad([], new Random(1)));
        // Two in a row are no run, and five rounds without a gate are no absence.
        Assert.Null(TamHoaGuestChatter.OfTheRoad(Road([3, 2, 1, 2, 1, 1]), new Random(1)));
        // A gate the whole road has not got, or a road all of one: how long it has been is not known.
        Assert.DoesNotContain(
            Enumerable.Range(0, 50).Select(seed => TamHoaGuestChatter.OfTheRoad(Road([2, 1, 2, 2, 1, 2, 1, 1, 1]), new Random(seed))!.Value), topic => topic.Gate == 3);
        Assert.Null(TamHoaGuestChatter.OfTheRoad(Road([1, 1, 1]), new Random(1)));

        static IReadOnlyList<TamHoaPast> Road(int[] results) => [.. results.Select((result, i) => new TamHoaPast(i + 1, result))];
    }

    [Fact]
    public void A_line_is_one_the_client_shows_and_reads_as_somebodys_own()
    {
        var random = new Random(7);
        var lines = new List<string>();
        foreach (var talk in Enum.GetValues<TamHoaTalk>())
        {
            var made = 0;
            for (var i = 0; i < 400; i++)
            {
                var gate = random.Next(1, 4);
                var topic = new TamHoaTopic(talk, gate, (gate % 3) + 1, random.Next(2, 9), talk == TamHoaTalk.Pool ? 1_234_000_000 : random.Next(1, 900) * 50_000L);
                if (TamHoaChatComposer.Compose(topic, TamHoaVoice.Of(random.Next(1, 100_000)), random.Next(24), random) is not { } line)
                {
                    continue;
                }

                Assert.Equal(line.Text, TaiXiuChatCommand.Line(line.Text.Trim()));
                Assert.InRange(line.Text.Length, 1, TamHoaChatCommand.MaxLength);
                Assert.DoesNotContain(line.Text, letter => letter is '{' or '}' or '<' or '>' or '&');
                lines.Add(line.Text);
                if (made++ < 14)
                {
                    TestContext.Current.TestOutputHelper?.WriteLine($"{talk}: {line.Text}");
                }
            }

            Assert.True(made > 350, $"{talk}: {made} lines of 400");
        }

        // As many people: thousands of lines, and over a thousand a reader tells apart — fewer than Bát Môn's, whose gates are eight.
        Assert.True(lines.Count > 6_000, $"{lines.Count} lines");
        var read = lines.Select(TamHoaChatComposer.KeyOf).Distinct().Count();
        Assert.True(read > lines.Count / 5, $"{read} lines a reader tells apart, of {lines.Count}");
        Assert.Equal(TamHoaChatComposer.KeyOf("Vào ĐỎ điii =))"), TamHoaChatComposer.KeyOf("vao do di"));
        Assert.Equal("350k", TamHoaChatComposer.Money(350_900, random));
    }

    /// <summary>Two gates of one line are called in the same way, whichever it is: the coin's colour, short or long, or its kingdom.</summary>
    [Fact]
    public void Two_gates_of_a_line_are_called_the_same_way()
    {
        var plain = new TamHoaVoice(Accents: true, ShortForms: false, Capital: false, Slang: false, Laugh: string.Empty, Sigh: string.Empty);
        var said = Enumerable.Range(0, 400)
            .Select(seed => TamHoaChatComposer.Compose(new TamHoaTopic(TamHoaTalk.CallTwo, 1, 3), plain, 15, new Random(seed)))
            .Where(line => line is { Pattern: "{g} {h}" })
            .Select(line => line!.Value.Text.ToLowerInvariant())
            .ToList();
        string[] called = ["đỏ xanh dương", "đỏ dương", "ngô ngụy"];

        Assert.All(said, line => Assert.Contains(called, pair => line.StartsWith(pair, StringComparison.Ordinal)));
        Assert.All(called, pair => Assert.Contains(said, line => line.StartsWith(pair, StringComparison.Ordinal)));
    }

    private static TamHoaRoundRecord Paid(TamHoaRoundRecord round, int result, ResultSource source) => round with
    {
        Status = TamHoaRoundStatus.Settled,
        ClosedAt = round.ClosesAt,
        SettledAt = round.SettlesAt,
        Reveal = new TamHoaReveal(result, source, source == ResultSource.Jackpot ? JackpotReels.Jackpot(result) : JackpotReels.Of([1, 2, 3, 4]), "key"),
    };

    private static (TamHoaVirtualTable Table, TamHoaRoundRecord Round) TableOf(IReadOnlyList<TamHoaGuest> names, bool on = true)
    {
        var (table, round, crowd) = UnreadTable(on);
        crowd.Know(NamesOf(names));
        return (table, round);
    }

    private static IReadOnlyList<TamHoaCrowdName> NamesOf(IReadOnlyList<TamHoaGuest> names) =>
        [.. names.Select(name => new TamHoaCrowdName(name.PlayerId, name.DisplayName, OpensAt.AddDays(-30)))];

    private static (TamHoaVirtualTable Table, TamHoaRoundRecord Round, TamHoaCrowd Crowd) UnreadTable(bool on = true)
    {
        // Half the names at the table, the whole of their stint.
        var uses = CrowdUses.Of(
            Guests.Count,
            [new CrowdUse(TamHoaGame.GameId, CrowdPlace.None, new CrowdPlace(Guests.Count / 2, CrowdNames.StintMinutes), 0)],
            new Dictionary<long, IReadOnlyList<short>>(),
            []);
        var crowd = new TamHoaCrowd(new TamHoaBotOptions { Enabled = on }, uses, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        var round = new TamHoaRoundRecord(
            901, 77, TamHoaRoundStatus.Open, OpensAt, OpensAt + Betting, OpensAt.AddSeconds(15), OpensAt.AddSeconds(43), null, null, null, "md5", null);
        return (new TamHoaVirtualTable(crowd), round, crowd);
    }
}
