using System.Text.RegularExpressions;
using Games.SunRong;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.SunRong;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.SunRong;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sun Rồng's virtual table without a database (docs/THIET-KE-SUN-RONG.md §11): what it draws, what it shows of a round before and after its result, what
/// its guests say, and the sizes the compose file gives it, measured over the names production has.
/// </summary>
public sealed class SunRongCrowdTests(ITestOutputHelper output)
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly TimeSpan Betting = RoundSchedule.Default.Betting;
    private static readonly long BettingMs = (long)Betting.TotalMilliseconds;
    private static readonly IReadOnlyList<SunRongBot> Fifty = [.. Enumerable.Range(1, 50).Select(id => new SunRongBot(id, $"guest{id}"))];

    private static SunRongVirtualTable Table(bool enabled = true) =>
        new(new SunRongCrowd(new SunRongBotOptions(enabled, false, 0, false), CrowdUses.None, Calendar));

    /// <summary>The same round and names draw the same bets, on any host; and every bet comes in the first part of the betting time, never at the close.</summary>
    [Fact]
    public void A_round_draws_the_same_bets_on_every_host_all_before_the_close()
    {
        Assert.Equal(SunRongVirtualPlan.ForRound(77, Betting, Fifty), SunRongVirtualPlan.ForRound(77, Betting, Fifty));
        Assert.NotEqual(SunRongVirtualPlan.ForRound(77, Betting, Fifty), SunRongVirtualPlan.ForRound(78, Betting, Fifty));

        var bets = Enumerable.Range(1, 200).SelectMany(gn => SunRongVirtualPlan.ForRound(gn, Betting, Fifty)).ToList();
        Assert.True(bets.Count > 1_000, $"{bets.Count} bets");
        Assert.All(bets, bet => Assert.InRange(bet.PlacedMs, 0, (long)(BettingMs * SunRongVirtualPlan.BettingShare)));
        Assert.All(bets, bet => Assert.True(Gems.IsValid((int)bet.Gem) && bet.Stake >= BetAdmission.LeastStake, $"{bet}"));
        // The safe colours most, the 1:36 ones least.
        Assert.True(bets.Count(bet => bet.Gem == Gem.White) > 3 * bets.Count(bet => bet.Gem == Gem.Yellow));
    }

    /// <summary>
    /// 🔴 The check a turn cannot pass: what draws, shows and voices the guests names no turn of any kind — it is told how long a round has been open, and the
    /// colour only once the result is out (a parameter of the end, never a read). A mutation that reads one here is red, however it is used.
    /// </summary>
    [Fact]
    public void The_crowds_code_never_reads_a_turn()
    {
        var directory = Path.Combine(RepositoryRoot(), "backend", "src", "Platform.GameHost", "Games", "SunRong");
        var seen = 0;
        foreach (var name in new[] { "SunRongVirtualPlan.cs", "SunRongVirtualTable.cs", "SunRongCrowd.cs", "SunRongBotChatter.cs", "SunRongChatComposer.cs", "SunRongVirtualTop.cs" })
        {
            var source = File.ReadAllText(Path.Combine(directory, name));
            Assert.Contains("SunRong", source, StringComparison.Ordinal);
            seen++;
            Assert.DoesNotMatch(new Regex(@"\b(Turn|SunRongTurn|Spin|Segment|StopStyle|PopsJackpot|SunRongRoundRecord|SunRongRoundSeen|ISunRongRoundStore|SunRongRoundStore|ReadLatestRound\w*|ReadRoundAsync|Wheel)\b"), source);
        }

        Assert.Equal(6, seen);
    }

    /// <summary>
    /// A guest's bet: down when its time comes, out of its money; paid only at the end, on the colour the result told, at its odds; lost on another; given
    /// back by a refund, once. The table's money follows.
    /// </summary>
    [Fact]
    public void A_guests_money_follows_what_the_table_shows()
    {
        var guest = new SunRongBot(5, "guest5");
        var (gn, bet) = Enumerable.Range(1, 500).Select(n => (Gn: (long)n, Bets: SunRongVirtualPlan.ForRound(n, Betting, [guest])))
            .Where(round => round.Bets.Count == 1)
            .Select(round => (round.Gn, round.Bets[0]))
            .First();
        var table = Table();
        table.Begin(9, gn, Betting, [guest]);
        var money = table.Guests[0].Money;
        Assert.Equal(SunRongVirtualPlan.InitialMoney(5), money);

        Assert.Empty(table.Advance(9, bet.PlacedMs - 1));
        Assert.Equal(new SunRongGuestBet(5, bet.Gem, bet.Stake), Assert.Single(table.Advance(9, bet.PlacedMs)));
        Assert.Empty(table.Advance(9, BettingMs));
        Assert.Equal(money - bet.Stake, table.Guests[0].Money);
        var shown = table.MoneyOf(9);
        Assert.Equal((1L, (int)bet.Gem, bet.Stake, 1L), (shown.Bettors, Assert.Single(shown.Gates).GemCode, shown.Gates[0].Stake, shown.Gates[0].Players));
        Assert.Empty(table.MoneyOf(8).Gates);

        // Paid only at the end, on the colour told, at its odds; once.
        var returned = bet.Stake * Paytable.ReturnMultiple(bet.Gem);
        Assert.Equal(new SunRongGuestResult(5, bet.Stake, returned), Assert.Single(table.Finish(9, bet.Gem)));
        Assert.Empty(table.Finish(9, bet.Gem));
        Assert.Equal(money - bet.Stake + returned, table.Guests[0].Money);

        // The same guest's next round, the wheel on another colour: its money stays down.
        table.Begin(10, gn, Betting, [guest]);
        var before = table.Guests[0].Money;
        table.Advance(10, BettingMs);
        var other = Gems.All.First(gem => gem != bet.Gem);
        Assert.Equal(-bet.Stake, Assert.Single(table.Finish(10, other)).Net);
        Assert.Equal(before - bet.Stake, table.Guests[0].Money);

        // A refund gives back what was put down, once.
        table.Begin(11, gn, Betting, [guest]);
        var kept = table.Guests[0].Money;
        table.Advance(11, BettingMs);
        table.Refund(11);
        table.Refund(11);
        Assert.Equal(kept, table.Guests[0].Money);
    }

    /// <summary>A guest comes with money of its own; a table off shows nobody and says nothing for the jackpot.</summary>
    [Fact]
    public void A_guest_comes_with_its_own_money_and_a_table_off_shows_nothing()
    {
        Assert.All(Fifty, guest => Assert.InRange(SunRongVirtualPlan.InitialMoney(guest.PlayerId), SunRongVirtualPlan.LeastMoney, SunRongVirtualPlan.MostMoney));

        var off = Table(enabled: false);
        off.Begin(1, 1, Betting, []);
        Assert.Empty(off.Advance(1, BettingMs));
        Assert.Equal(0, off.InRoom);
        Assert.Empty(off.MoneyOf(1).Gates);
        Assert.Equal(0, off.ShownToTheClose(1)!.VirtualStake);
    }

    /// <summary>
    /// 🔴 The jackpot's view of a round (docs/THIET-KE-SUN-RONG.md §10): none until the table was told as far as its plan's last bet — a close then decides no ask
    /// rather than give the wallets the guests' part —, then every guest on each colour with what it put there, none a wallet, and the guests' stakes for the
    /// pool. Another round: none.
    /// </summary>
    [Fact]
    public void The_table_tells_the_close_what_it_showed_only_once_told_its_last_bet()
    {
        var plan = SunRongVirtualPlan.ForRound(42, Betting, Fifty);
        var last = plan[^1].PlacedMs;
        var table = Table();
        table.Begin(3, 42, Betting, Fifty);
        Assert.Null(table.ShownToTheClose(3));
        table.Advance(3, last - 1);
        Assert.Null(table.ShownToTheClose(3));
        table.Advance(3, last);

        var shown = table.ShownToTheClose(3)!;
        var money = table.MoneyOf(3);
        Assert.Equal(money.Gates.Sum(gate => gate.Stake), shown.VirtualStake);
        Assert.Equal(money.Gates.Select(gate => (gate.GemCode, gate.Stake, gate.Players)), shown.NamesByGate.OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Value.Sum(name => name.Amount), (long)gate.Value.Count)));
        Assert.All(shown.NamesByGate.Values.SelectMany(names => names), name => Assert.False(name.Wallet));
        Assert.Null(table.ShownToTheClose(4));
    }

    /// <summary>The real winners keep their amounts among the racers; the ranking counts from 1 and stops where the client stops.</summary>
    [Fact]
    public void The_top_ranks_real_winners_among_the_racers_by_amount()
    {
        var ranks = SunRongTopCommand.RanksOf(
            [new SunRongWinner(1, "real", 5_000_000)],
            [.. Enumerable.Range(10, 30).Select(id => new SunRongWinner(id, $"racer{id}", id * 1_000_000L))]);

        Assert.Equal(SunRongTopCommand.Count, ranks.Count);
        Assert.Equal(Enumerable.Range(1, SunRongTopCommand.Count), ranks.Select(rank => rank.Rank));
        Assert.Equal(39_000_000, ranks[0].Money);

        var withReal = SunRongTopCommand.RanksOf([new SunRongWinner(1, "real", 15_500_000)], [new SunRongWinner(2, "a", 20_000_000), new SunRongWinner(3, "b", 10_000_000)]);
        Assert.Equal(["a", "real", "b"], withReal.Select(rank => rank.DisplayName));
        Assert.Equal(15_500_000, withReal[1].Money);
    }

    /// <summary>Every line is one a player could type: shorter than the client lets through, one showable line.</summary>
    [Fact]
    public void Every_composed_line_is_one_the_client_would_take()
    {
        var random = new Random(11);
        var seen = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var gem = Gems.All[random.Next(Gems.All.Count)];
            foreach (var line in new[] { SunRongChatComposer.Call(gem, random), SunRongChatComposer.Won(gem, i % 2 == 0, random), SunRongChatComposer.Lost(i % 2 == 0, random), SunRongChatComposer.Idle(i % 2 == 0, random) })
            {
                seen++;
                Assert.True(line.Length <= SunRongChatComposer.MostLength && line.Length <= SunRongChatCommand.MaxLength, line);
                Assert.Equal(line, TaiXiuChatCommand.Line(line.Trim()));
            }
        }

        Assert.Equal(80_000, seen);
    }

    /// <summary>
    /// The chat: it talks with nobody watching, so the room's history (1959) is there for the next player who comes in (the owner, 2026-11-10: an empty
    /// chat on entering); within the ceiling however many guests; a call never after its round, a guest gone never speaks.
    /// </summary>
    [Fact]
    public void The_guests_chat_talks_with_nobody_watching_and_keeps_within_its_ceiling()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 6, 14, 0, 0, TimeSpan.Zero));
        var chatter = new SunRongBotChatter(new SunRongBotOptions(true, true, 20, false), clock, NullLogger.Instance, new Random(3));
        IReadOnlyList<SunRongGuest> present = [.. Fifty.Select(guest => new SunRongGuest(guest.PlayerId, guest.DisplayName, 1_000_000))];
        IReadOnlyList<SunRongGuestBet> bets = [.. Fifty.Select(guest => new SunRongGuestBet(guest.PlayerId, Gem.Red, 10_000))];
        IReadOnlyList<SunRongGuestResult> results = [.. Fifty.Select(guest => new SunRongGuestResult(guest.PlayerId, 10_000, guest.PlayerId % 2 == 0 ? 180_000 : 0))];

        // Nobody in the room: the guests talk all the same — their calls and their idle lines.
        var alone = new SunRongBotChatter(new SunRongBotOptions(true, true, 20, false), clock, NullLogger.Instance, new Random(3));
        alone.Tick(1, present);
        alone.Placed(1, bets);
        var said = 0;
        for (var tenth = 0; tenth < 100; tenth++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            said += alone.Tick(1, present).Count;
        }

        Assert.True(said > 0, "no line in ten seconds of a room nobody watches");

        // Ten minutes of a table in full cry: every call and reaction asked for, every 100 ms a look.
        chatter.Tick(1, present);
        var told = 0;
        for (var tenth = 0; tenth < 6_000; tenth++)
        {
            if (tenth % 100 == 0)
            {
                chatter.Placed(1, bets);
                chatter.Finished(results, Gem.Red);
            }

            clock.Advance(TimeSpan.FromMilliseconds(100));
            told += chatter.Tick(1, present).Count;
        }

        // Ten minutes at 20 a minute, its first burst aside.
        Assert.InRange(told, 180, 206);

        // A call of a round gone says nothing, nor does a guest gone.
        var quiet = new SunRongBotChatter(new SunRongBotOptions(true, true, 600, false), clock, NullLogger.Instance, new Random(3));
        quiet.Tick(1, present);
        for (var i = 0; i < 40; i++)
        {
            quiet.Placed(1, bets);
        }

        clock.Advance(TimeSpan.FromMilliseconds(1_501));
        Assert.DoesNotContain(quiet.Tick(2, present), line => line.Text.Contains("đỏ", StringComparison.OrdinalIgnoreCase));
        quiet.Finished(results, Gem.Red);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(quiet.Tick(2, []));

        var off = new SunRongBotChatter(new SunRongBotOptions(true, false, 20, false), clock, NullLogger.Instance, new Random(3));
        Assert.False(off.Enabled);
        Assert.Empty(off.Tick(1, present));
    }

    /// <summary>
    /// The sizes the bot settings' seed gives game 501 (SeedBotSettings), over as many names as its reserve and every other game's places: how many at the table at the evening's peak and
    /// at night, how many bet a round, the list's page, the money's spread. The numbers go to the test's output: docs/THIET-KE-SUN-RONG.md §11 quotes them.
    /// </summary>
    [Fact]
    public void The_sizes_hold_over_the_names_production_has()
    {
        var uses = CrowdComposeTests.ProductionUses();
        var created = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var identities = Enumerable.Range(1, (int)uses.Reserve).Select(id => new CrowdIdentity(id, created)).ToList();
        var peak = Measure(new DateTimeOffset(2026, 11, 6, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        var night = Measure(new DateTimeOffset(2026, 11, 6, 5, 0, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        output.WriteLine($"peak: {peak}");
        output.WriteLine($"night: {night}");

        Assert.InRange(peak.AtTable, 65, 100);
        Assert.InRange(night.AtTable, 20, 45);
        Assert.InRange(peak.Bettors, 30, 60);
        Assert.True(peak.PageBytes < 4_000, $"a page of 1968 of {peak.PageBytes} bytes");

        // Not bunched: the middle half of the table's money spans more than a factor of 3.
        Assert.True(peak.MoneyP75 > peak.MoneyP25 * 3, $"{peak.MoneyP25}..{peak.MoneyP75}");

        // No name in two places: not a regular and a guest, nor a guest and a racer of the day.
        var at = new DateTimeOffset(2026, 11, 6, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset);
        var day = Calendar.BusinessDayOf(at);
        var racers = CrowdNames.InUse(identities, SunRongGame.GameId, CrowdUseKind.Racers, Calendar.StartOf(day), uses, Calendar).Select(racer => racer.Id).ToHashSet();
        Assert.InRange(racers.Count, 8, 40);
        var seated = CrowdNames.InUse(identities, SunRongGame.GameId, CrowdUseKind.Seats, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        var standing = CrowdNames.InUse(identities, SunRongGame.GameId, CrowdUseKind.Guests, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        Assert.Empty(seated.Intersect(standing));
        Assert.Empty(racers.Intersect(seated.Union(standing)));
    }

    private static Sizes Measure(DateTimeOffset from, List<CrowdIdentity> identities, CrowdUses uses)
    {
        const int Rounds = 60;
        var table = Table();
        var previous = new HashSet<long>();
        double atTable = 0, bettors = 0, changed = 0, staked = 0, largestPage = 0;
        var money = new List<long>();
        for (var round = 1; round <= Rounds; round++)
        {
            // A minute a round: 25 s of betting, the spin, the result.
            var at = from.AddMinutes(round);
            var names = CrowdNames.InUse(identities, SunRongGame.GameId, CrowdUseKind.Seats, at, uses, Calendar)
                .Concat(CrowdNames.InUse(identities, SunRongGame.GameId, CrowdUseKind.Guests, at, uses, Calendar))
                .Select(identity => new SunRongBot(identity.Id, $"guest{identity.Id}"))
                .ToList();
            table.Begin(round, round, Betting, names);
            table.Advance(round, BettingMs);
            var shown = table.MoneyOf(round);
            var page = SunRongFrames.Players([.. table.Guests.Take(12).Select(guest => new SunRongPlayerLine(guest.DisplayName, $"{guest.PlayerId}", guest.Money, Avatars.UrlFor(guest.PlayerId), 0))]).ToJsonString();
            largestPage = Math.Max(largestPage, System.Text.Encoding.UTF8.GetByteCount(page));
            atTable += names.Count;
            bettors += shown.Bettors;
            staked += shown.Gates.Sum(gate => gate.Stake);
            var ids = names.Select(name => name.PlayerId).ToHashSet();
            changed += ids.Except(previous).Count();
            previous = ids;
            table.Finish(round, Gems.All[round % Gems.All.Count]);
            if (round == Rounds)
            {
                money.AddRange(table.Guests.Select(guest => guest.Money));
            }
        }

        money.Sort();
        return new Sizes(atTable / Rounds, bettors / Rounds, changed / Rounds, staked / Rounds, (long)largestPage, money[money.Count / 4], money[money.Count / 2], money[money.Count * 3 / 4]);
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

    private readonly record struct Sizes(double AtTable, double Bettors, double NewNamesARound, double StakedARound, long PageBytes, long MoneyP25, long MoneyP50, long MoneyP75);
}
