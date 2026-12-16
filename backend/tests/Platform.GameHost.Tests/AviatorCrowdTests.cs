using System.Text.RegularExpressions;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator's virtual table without a database (docs/THIET-KE-AVIATOR.md §14): what it draws, what it shows of a flight, what its guests say, and the sizes the compose file gives it,
/// measured over the names production has.
/// </summary>
public sealed class AviatorCrowdTests(ITestOutputHelper output)
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(8);
    private static readonly IReadOnlyList<AviatorBot> Fifty = [.. Enumerable.Range(1, 50).Select(id => new AviatorBot(id, $"guest{id}"))];

    private static AviatorSunPhungVirtualTable Table(bool enabled = true) =>
        new(new AviatorSunPhungCrowd(new AviatorSunPhungBotOptions(enabled, false, 0, false), CrowdUses.None, Calendar), AviatorSunPhungGame.Production);

    /// <summary>The same round and names draw the same bets, on any host, in any order of asking.</summary>
    [Fact]
    public void A_round_draws_the_same_bets_on_every_host()
    {
        Assert.Equal(AviatorSunPhungVirtualPlan.ForRound(77, Betting, Fifty), AviatorSunPhungVirtualPlan.ForRound(77, Betting, Fifty));
        Assert.NotEqual(AviatorSunPhungVirtualPlan.ForRound(77, Betting, Fifty), AviatorSunPhungVirtualPlan.ForRound(78, Betting, Fifty));
    }

    /// <summary>
    /// 🔴 Everything told before the crash is a function of the round and the flight's clock. Three crashes of one round: what the earlier crash's table told, frame by frame, is what the
    /// later crash's told by then. Nothing can show where the crash is.
    /// </summary>
    [Fact]
    public void Frames_before_a_crash_are_the_same_byte_for_byte_whichever_crash_is_coming()
    {
        foreach (var gn in new long[] { 1, 2, 3, 1_000, 987_654 })
        {
            var low = Telling(gn, crashRate: 110);
            var middle = Telling(gn, crashRate: 200);
            var high = Telling(gn, crashRate: 2_000);

            Assert.True(low.Count < middle.Count && middle.Count < high.Count, "a later crash flies longer");
            Assert.Equal(low, middle.Take(low.Count));
            Assert.Equal(middle, high.Take(middle.Count));
        }
    }

    /// <summary>Nobody shows out above the crash when the driver commits within the grace: the list, the bubbles.</summary>
    [Fact]
    public void No_guest_leaves_above_the_crash_when_the_crash_commits_within_the_grace()
    {
        var left = 0;
        foreach (var crashRate in new[] { 105, 130, 150, 200, 500, 1_000 })
        {
            for (var gn = 1L; gn <= 200; gn++)
            {
                var table = Table();
                table.Begin(gn, gn, Betting, Fifty);
                table.Advance(gn, (long)Betting.TotalMilliseconds, null);
                var crashMs = SunPhungRules.Curve.MsOf(crashRate);

                // The driver is as late as it may be: a look just inside the grace, the bird still said to fly.
                var news = table.Advance(gn, (long)Betting.TotalMilliseconds + crashMs, crashMs + (long)AviatorSunPhungVirtualTable.TellGrace.TotalMilliseconds - 1);
                Assert.All(news.CashedOut, cash => Assert.True(cash.Rate < crashRate, $"out at {cash.Rate}, crash at {crashRate}"));
                left += news.CashedOut.Count;
            }
        }

        Assert.True(left > 1_000, $"the check saw {left} cash-outs");
    }

    /// <summary>🔴 A narrator that stalled past the crash reads the round settled: the table is told no flight, so nobody leaves above the crash however long the stall.</summary>
    [Fact]
    public void The_table_hears_of_the_flight_only_from_a_read_that_says_the_bird_flies()
    {
        var flew = new DateTimeOffset(2026, 11, 2, 14, 0, 0, TimeSpan.Zero);
        AviatorRoundView Read(AviatorRoundStatus status, DateTimeOffset? flyingAt) => new(
            1, 1, status, flew.AddSeconds(-12), flew.AddSeconds(-4), flew, 1_000, 3_000, 7, flyingAt, null, null, null, null, flew.AddSeconds(30));

        Assert.Equal(30_000, AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Closed, flew)));
        Assert.Null(AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Closed, null)));
        Assert.Null(AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Open, null)));
        Assert.Null(AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Settled, flew)));
        Assert.Null(AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Voiding, flew)));
        Assert.Null(AviatorSunPhungNarrator.FlownForGuests(Read(AviatorRoundStatus.Voided, flew)));
    }

    /// <summary>
    /// 🔴 The check a crash point cannot pass: what draws and shows the crowd names no crash point of any kind. A mutation that reads one here is red, however it is used.
    /// </summary>
    [Fact]
    public void The_crowds_code_never_names_a_crash_point()
    {
        var directory = Path.Combine(RepositoryRoot(), "backend", "src", "Platform.GameHost", "Games", "Aviator", "SunPhung");
        var seen = 0;
        foreach (var name in new[] { "AviatorSunPhungVirtualPlan.cs", "AviatorSunPhungVirtualTable.cs", "AviatorSunPhungCrowd.cs", "AviatorSunPhungBotChatter.cs", "AviatorSunPhungChatComposer.cs", "AviatorSunPhungVirtualTop.cs" })
        {
            var source = File.ReadAllText(Path.Combine(directory, name));
            Assert.Contains("Aviator", source, StringComparison.Ordinal);
            seen++;
            Assert.DoesNotMatch(new Regex(@"\b(CrashRate|CrashMs|CrashAt|CrashPoint|AviatorRoundView|AviatorRoundRecord|crash_rate|crash_ms)\b"), source);
        }

        Assert.Equal(6, seen);
    }

    /// <summary>A guest's bet: down when its time comes, out of its money; out at its target, at the game's own payout; lost when the bird dies first. The table's totals follow.</summary>
    [Fact]
    public void A_guests_money_follows_what_the_table_shows()
    {
        var guest = new AviatorBot(5, "guest5");
        var (gn, bet) = Enumerable.Range(1, 500).Select(n => (Gn: (long)n, Bets: AviatorSunPhungVirtualPlan.ForRound(n, Betting, [guest])))
            .Where(round => round.Bets.Count == 1)
            .Select(round => (round.Gn, round.Bets[0]))
            .First();
        var table = Table();
        table.Begin(9, gn, Betting, [guest]);
        var money = table.Guests[0].Money;
        Assert.Equal(AviatorSunPhungVirtualPlan.InitialMoney(5), money);

        Assert.Same(AviatorSunPhungGuestNews.None, table.Advance(9, bet.PlacedMs - 1, null));
        var placed = table.Advance(9, bet.PlacedMs, null);
        var line = Assert.Single(placed.Lines);
        Assert.Null(line.Rate);
        Assert.Equal(bet.Stake, line.Stake);
        Assert.Equal(money - bet.Stake, table.Guests[0].Money);
        Assert.Equal(new AviatorSunPhungTotals(bet.Stake, 0, 1), table.Totals);

        // Told once, and not before the grace is over.
        var due = SunPhungRules.Curve.MsOf(bet.TargetRate) + (long)AviatorSunPhungVirtualTable.TellGrace.TotalMilliseconds;
        Assert.Same(AviatorSunPhungGuestNews.None, table.Advance(9, 8_000, due - 1));
        var won = Payout.Won(bet.Stake, bet.TargetRate, SunPhungRules.Version);
        Assert.Equal(new AviatorSunPhungGuestCashOut(5, bet.TargetRate, won), Assert.Single(table.Advance(9, 8_000, due).CashedOut));
        Assert.Same(AviatorSunPhungGuestNews.None, table.Advance(9, 8_000, due + 1_000));
        Assert.Equal(money - bet.Stake + won, table.Guests[0].Money);
        Assert.Equal(new AviatorSunPhungTotals(bet.Stake, won, 1), table.Totals);
        Assert.Equal(won - bet.Stake, Assert.Single(table.Finish(9)).Net);
        Assert.Empty(table.Finish(9));

        // The next round of the same guest, the bird dead before its target: its money stays down, and nothing more is told of it.
        table.Begin(10, gn, Betting, [guest]);
        var before = table.Guests[0].Money;
        table.Advance(10, 8_000, null);
        Assert.Equal(-bet.Stake, Assert.Single(table.Finish(10)).Net);
        Assert.Same(AviatorSunPhungGuestNews.None, table.Advance(10, 8_000, due + 10_000));
        Assert.Equal(before - bet.Stake, table.Guests[0].Money);

        // A refund gives back what had not left, once.
        table.Begin(11, gn, Betting, [guest]);
        var kept = table.Guests[0].Money;
        table.Advance(11, 8_000, null);
        table.Refund(11);
        table.Refund(11);
        Assert.Equal(kept, table.Guests[0].Money);
    }

    /// <summary>A bet its guest cannot afford is not shown; and a table off shows nobody at all.</summary>
    [Fact]
    public void A_guest_comes_with_its_own_money_and_a_table_off_shows_nothing()
    {
        Assert.All(Fifty, guest => Assert.InRange(AviatorSunPhungVirtualPlan.InitialMoney(guest.PlayerId), AviatorSunPhungVirtualPlan.LeastMoney, AviatorSunPhungVirtualPlan.MostMoney));

        var off = Table(enabled: false);
        off.Begin(1, 1, Betting, []);
        Assert.Same(AviatorSunPhungGuestNews.None, off.Advance(1, 8_000, 60_000));
        Assert.Equal(0, off.InRoom);
        Assert.Equal(default, off.Totals);
        Assert.Empty(off.Lines(50));
    }

    /// <summary>The real winners keep their amounts among the racers; the ranking counts from 1 and stops where the client stops.</summary>
    [Fact]
    public void The_top_ranks_real_winners_among_the_racers_by_amount()
    {
        var ranks = AviatorSunPhungTopCommand.RanksOf(
            [new AviatorWinner(1, "real", 5_000_000)],
            [.. Enumerable.Range(10, 30).Select(id => new AviatorWinner(id, $"racer{id}", id * 1_000_000L))]);

        Assert.Equal(AviatorSunPhungTopCommand.Count, ranks.Count);
        Assert.Equal(Enumerable.Range(1, AviatorSunPhungTopCommand.Count), ranks.Select(rank => rank.Rank));
        Assert.Equal(39_000_000, ranks[0].Money);

        var withReal = AviatorSunPhungTopCommand.RanksOf([new AviatorWinner(1, "real", 15_500_000)], [new AviatorWinner(2, "a", 20_000_000), new AviatorWinner(3, "b", 10_000_000)]);
        Assert.Equal(["a", "real", "b"], withReal.Select(rank => rank.DisplayName));
        Assert.Equal(15_500_000, withReal[1].Money);
    }

    /// <summary>Every line is one a player could type: no word over the client's limit, and only the server's own lines carry a brag's mark.</summary>
    [Fact]
    public void Every_composed_line_is_one_the_client_would_take()
    {
        var random = new Random(11);
        var seen = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var rate = random.Next(BetAdmission.LeastAutoRate, BetAdmission.MostAutoRate + 1);
            foreach (var line in new[] { AviatorSunPhungChatComposer.Call(rate, random), AviatorSunPhungChatComposer.Won(i % 2 == 0, random), AviatorSunPhungChatComposer.Lost(i % 2 == 0, random), AviatorSunPhungChatComposer.Idle(i % 2 == 0, random) })
            {
                seen++;
                Assert.True(AviatorSunPhungFrames.MayBeTyped(line), line);
                Assert.True(line.Length <= AviatorSunPhungChatCommand.MaxLength, line);
                Assert.All(line.Split(' '), word => Assert.True(word.Length <= AviatorSunPhungChatComposer.MaxWordLength, line));
            }
        }

        Assert.Equal(80_000, seen);
        Assert.Equal("x2", AviatorSunPhungChatComposer.RateWord(200));
        Assert.Equal("x1.5", AviatorSunPhungChatComposer.RateWord(150));
        Assert.Equal("x1.37", AviatorSunPhungChatComposer.RateWord(137));
        Assert.Equal("x1.05", AviatorSunPhungChatComposer.RateWord(105));
    }

    /// <summary>The chat: silent with nobody watching, what waits dropped; within the ceiling however many guests; a call never after its round.</summary>
    [Fact]
    public void The_guests_chat_keeps_within_its_ceiling_and_says_nothing_to_nobody()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 2, 14, 0, 0, TimeSpan.Zero));
        var chatter = new AviatorSunPhungBotChatter(new AviatorSunPhungBotOptions(true, true, 20, false), clock, NullLogger.Instance, new Random(3));
        IReadOnlyList<AviatorSunPhungGuest> present = [.. Fifty.Select(guest => new AviatorSunPhungGuest(guest.PlayerId, guest.DisplayName, 1_000_000))];
        IReadOnlyList<AviatorSunPhungGuestBet> bets = [.. Fifty.Select(guest => new AviatorSunPhungGuestBet(guest.PlayerId, 200))];

        Assert.Empty(chatter.Tick(1, present, anyViewer: false));
        chatter.Placed(1, bets);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Empty(chatter.Tick(1, present, anyViewer: false));

        // A minute of a table in full cry: every call and reaction asked for, every 100 ms a look.
        chatter.Tick(1, present, anyViewer: true);
        var told = 0;
        for (var tenth = 0; tenth < 6_000; tenth++)
        {
            if (tenth % 100 == 0)
            {
                chatter.Placed(1, bets);
                chatter.Cashed([.. Fifty.Select(guest => new AviatorSunPhungGuestCashOut(guest.PlayerId, 500, 500_000))]);
                chatter.Finished([.. Fifty.Select(guest => new AviatorSunPhungGuestResult(guest.PlayerId, -1_000))]);
            }

            clock.Advance(TimeSpan.FromMilliseconds(100));
            told += chatter.Tick(1, present, anyViewer: true).Count;
        }

        // Ten minutes at 20 a minute, its first burst aside.
        Assert.InRange(told, 180, 206);

        // A call of a round gone says nothing, nor does a guest gone.
        var quiet = new AviatorSunPhungBotChatter(new AviatorSunPhungBotOptions(true, true, 600, false), clock, NullLogger.Instance, new Random(3));
        quiet.Tick(1, present, anyViewer: true);
        for (var i = 0; i < 40; i++)
        {
            quiet.Placed(1, bets);
        }

        clock.Advance(TimeSpan.FromMilliseconds(1_501));
        Assert.DoesNotContain(quiet.Tick(2, present, anyViewer: true), line => line.Text.Contains('x'));
        quiet.Finished([.. Fifty.Select(guest => new AviatorSunPhungGuestResult(guest.PlayerId, -1_000))]);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(quiet.Tick(2, [], anyViewer: true));

        var off = new AviatorSunPhungBotChatter(new AviatorSunPhungBotOptions(true, false, 20, false), clock, NullLogger.Instance, new Random(3));
        Assert.False(off.Enabled);
        Assert.Empty(off.Tick(1, present, anyViewer: true));
    }

    /// <summary>
    /// The sizes the bot settings' seed gives game 506 (SeedBotSettings), over as many names as its reserve and every other game's places: how many at the table at the evening's peak and at night, how fast they change,
    /// how much the list carries, the money's spread. The numbers go to the test's output: docs/THIET-KE-AVIATOR.md §14 quotes them.
    /// </summary>
    [Fact]
    public void The_sizes_hold_over_the_names_production_has()
    {
        var uses = CrowdComposeTests.ProductionUses();
        var created = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var identities = Enumerable.Range(1, (int)uses.Reserve).Select(id => new CrowdIdentity(id, created)).ToList();
        var peak = Measure(new DateTimeOffset(2026, 11, 2, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        var night = Measure(new DateTimeOffset(2026, 11, 2, 5, 0, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        output.WriteLine($"peak: {peak}");
        output.WriteLine($"night: {night}");

        Assert.InRange(peak.AtTable, 85, 125);
        Assert.InRange(night.AtTable, 28, 55);
        Assert.InRange(peak.Bettors, 45, 75);
        Assert.True(peak.FrameBytes < 16_000, $"a table's list of {peak.FrameBytes} bytes");
        // The targets at or under 2.00: 35 % round numbers of which 68 %, 65 % on the tail of which 57 %.
        Assert.InRange(peak.CashedShare, 0.52, 0.68);

        // Not bunched: the middle half of the table's money spans more than a factor of 3.
        Assert.True(peak.MoneyP75 > peak.MoneyP25 * 3, $"{peak.MoneyP25}..{peak.MoneyP75}");

        // No name in two places: not a guest and a racer of the day.
        var day = Calendar.BusinessDayOf(new DateTimeOffset(2026, 11, 2, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset));
        var racers = CrowdNames.InUse(identities, AviatorSunPhungGame.GameId, CrowdUseKind.Racers, Calendar.StartOf(day), uses, Calendar).Select(racer => racer.Id).ToHashSet();
        Assert.InRange(racers.Count, 8, 40);
        var at = new DateTimeOffset(2026, 11, 2, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset);
        var seated = CrowdNames.InUse(identities, AviatorSunPhungGame.GameId, CrowdUseKind.Seats, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        var standing = CrowdNames.InUse(identities, AviatorSunPhungGame.GameId, CrowdUseKind.Guests, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        Assert.Empty(seated.Intersect(standing));
        Assert.Empty(racers.Intersect(seated.Union(standing)));
    }

    private static Sizes Measure(DateTimeOffset from, List<CrowdIdentity> identities, CrowdUses uses)
    {
        const int Rounds = 120;
        var table = Table();
        var previous = new HashSet<long>();
        double atTable = 0, bettors = 0, changed = 0, placedLines = 0, cashed = 0, staked = 0, largestFrame = 0;
        var money = new List<long>();
        for (var round = 1; round <= Rounds; round++)
        {
            // About 20 s a round: 8 s of betting, 4 of the rest, the flight between.
            var at = from.AddSeconds(round * 20);
            var names = CrowdNames.InUse(identities, AviatorSunPhungGame.GameId, CrowdUseKind.Seats, at, uses, Calendar)
                .Concat(CrowdNames.InUse(identities, AviatorSunPhungGame.GameId, CrowdUseKind.Guests, at, uses, Calendar))
                .Select(identity => new AviatorBot(identity.Id, $"guest{identity.Id}"))
                .ToList();
            table.Begin(round, round, Betting, names);
            var placed = table.Advance(round, 8_000, null);

            // The flight of a mean round: the guests that left by 2.00.
            var left = table.Advance(round, 8_000, SunPhungRules.Curve.MsOf(200) + (long)AviatorSunPhungVirtualTable.TellGrace.TotalMilliseconds);
            var frame = AviatorSunPhungFrames.TotalsAndBets(table.Totals, table.Lines(200)).ToJsonString();
            largestFrame = Math.Max(largestFrame, System.Text.Encoding.UTF8.GetByteCount(frame));
            atTable += names.Count;
            bettors += table.Totals.Bettors;
            staked += table.Totals.Staked;
            placedLines += placed.Lines.Count;
            cashed += left.CashedOut.Count;
            var ids = names.Select(name => name.PlayerId).ToHashSet();
            changed += ids.Except(previous).Count();
            previous = ids;
            table.Finish(round);
            if (round == Rounds)
            {
                money.AddRange(table.Guests.Select(guest => guest.Money));
            }
        }

        money.Sort();
        return new Sizes(
            atTable / Rounds,
            bettors / Rounds,
            changed / Rounds,
            staked / Rounds,
            placedLines / Rounds,
            cashed / placedLines,
            (long)largestFrame,
            money[money.Count / 4],
            money[money.Count / 2],
            money[money.Count * 3 / 4]);
    }

    // What a host tells of the guests of a round, as the narrator looks: a list frame for each look of the round's clock, until the bird dies.
    private static List<string> Telling(long gn, int crashRate)
    {
        var table = Table();
        table.Begin(gn, gn, Betting, Fifty);
        var told = new List<string>();
        for (long open = 0; open <= 8_000; open += 200)
        {
            Tell(table.Advance(gn, open, null));
        }

        var crashMs = SunPhungRules.Curve.MsOf(crashRate);
        for (long flown = 0; flown < crashMs; flown += 200)
        {
            Tell(table.Advance(gn, 11_000 + flown, flown));
        }

        return told;

        void Tell(AviatorSunPhungGuestNews news) => told.Add(AviatorSunPhungFrames.TotalsAndBets(table.Totals, news.Lines).ToJsonString());
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }

    private readonly record struct Sizes(double AtTable, double Bettors, double NewNamesARound, double StakedARound, double LinesARound, double CashedShare, long FrameBytes, long MoneyP25, long MoneyP50, long MoneyP75);
}
