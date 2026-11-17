using System.Text.RegularExpressions;
using Games.TaiXiu.Live;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's virtual table without a database (docs/THIET-KE-TAI-XIU-LIVE.md §12, §14): what it draws, what it shows of a round before and after
/// its result, what its guests say, and the sizes the compose file gives it, measured over the names production has.
/// </summary>
public sealed class TaiXiuLiveCrowdTests(ITestOutputHelper output)
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // Our window on a Sunwin round: its 35 s of betting, our close 3 s before the Dealer's.
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(32);
    private static readonly long BettingMs = (long)Betting.TotalMilliseconds;
    private static readonly IReadOnlyList<TaiXiuLiveGuestName> Fifty = [.. Enumerable.Range(1, 50).Select(id => new TaiXiuLiveGuestName(id, $"guest{id}"))];
    private static readonly long[] ClientChips = [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000];

    private static TaiXiuLiveVirtualTable Table(bool enabled = true) =>
        new(new TaiXiuLiveCrowd(new TaiXiuLiveBotOptions(enabled, false, 0), CrowdUses.None, Calendar));

    /// <summary>
    /// The same round and names draw the same bets on any host; every bet comes in the first part of our betting time, a sum of the client's own chips
    /// clicked one to three times, and no guest holds both gates of a pair (Tài and Xỉu, Chẵn and Lẻ) — the rule a player is held to (Q-TXL3).
    /// </summary>
    [Fact]
    public void A_round_draws_the_same_bets_on_every_host_all_before_the_close_and_one_gate_of_a_pair()
    {
        Assert.Equal(TaiXiuLiveVirtualPlan.ForRound(77, Betting, Fifty), TaiXiuLiveVirtualPlan.ForRound(77, Betting, Fifty));
        Assert.NotEqual(TaiXiuLiveVirtualPlan.ForRound(77, Betting, Fifty), TaiXiuLiveVirtualPlan.ForRound(78, Betting, Fifty));

        var rounds = Enumerable.Range(1, 200).Select(session => TaiXiuLiveVirtualPlan.ForRound(9_000_000_000_000_000 + session, Betting, Fifty)).ToList();
        var bets = rounds.SelectMany(round => round).ToList();
        Assert.True(bets.Count > 5_000, $"{bets.Count} bets");
        Assert.All(bets, bet => Assert.InRange(bet.PlacedMs, 0, (long)(BettingMs * TaiXiuLiveVirtualPlan.BettingShare)));
        Assert.All(bets, bet => Assert.InRange(bet.Gate, (short)TaiXiuLiveGate.Tai, (short)TaiXiuLiveGate.Odd));
        Assert.All(bets, bet => Assert.Contains(ClientChips, chip => bet.Stake % chip == 0 && bet.Stake / chip is >= 1 and <= 3));
        foreach (var round in rounds)
        {
            Assert.Equal(round.OrderBy(bet => bet.PlacedMs).ThenBy(bet => bet.PlayerId).ThenBy(bet => bet.Gate), round);
            foreach (var guest in round.GroupBy(bet => bet.PlayerId))
            {
                var gates = guest.Select(bet => (TaiXiuLiveGate)bet.Gate).ToList();
                Assert.Equal(gates.Distinct().Count(), gates.Count);
                Assert.False(gates.Contains(TaiXiuLiveGate.Tai) && gates.Contains(TaiXiuLiveGate.Xiu), $"guest {guest.Key}: {string.Join(',', gates)}");
                Assert.False(gates.Contains(TaiXiuLiveGate.Even) && gates.Contains(TaiXiuLiveGate.Odd), $"guest {guest.Key}: {string.Join(',', gates)}");
            }
        }

        // Sunwin's table (347 hours of its frames): of the room, about 80 % on Tài or Xỉu and 19 % on Chẵn or Lẻ each round.
        var bettors = rounds.Average(round => round.Select(bet => bet.PlayerId).Distinct().Count());
        Assert.InRange(bettors, 42, 48);
        var guestRounds = rounds.Count * Fifty.Count;
        Assert.InRange(bets.Count(bet => bet.Gate <= (short)TaiXiuLiveGate.Xiu) / (double)guestRounds, 0.76, 0.84);
        Assert.InRange(bets.Count(bet => bet.Gate > (short)TaiXiuLiveGate.Xiu) / (double)guestRounds, 0.16, 0.23);
    }

    /// <summary>
    /// 🔴 The check a result cannot pass: what draws, seats and voices the guests reads no Dealer round, no table, no result — it is told how long our
    /// round has been open, and the dice only once they are told (a parameter of the end, never a read). A mutation that reads one here is red, however
    /// it is used.
    /// </summary>
    [Fact]
    public void The_crowds_code_never_reads_a_result()
    {
        var directory = Path.Combine(RepositoryRoot(), "backend", "src", "Platform.GameHost", "Games", "TaiXiu", "Live");
        var seen = 0;
        foreach (var name in new[] { "TaiXiuLiveVirtualTable.cs", "TaiXiuLiveBots.cs", "TaiXiuLiveBotChatter.cs", "TaiXiuLiveVirtualTop.cs", "TaiXiuLiveChatComposer.cs" })
        {
            var source = File.ReadAllText(Path.Combine(directory, name));
            Assert.Contains("TaiXiuLive", source, StringComparison.Ordinal);
            seen++;
            Assert.DoesNotMatch(
                new Regex(@"\b(ResultRaw|ResultIn|ResultRecordedAt|LiveDealerRound|LiveTableView|LiveTableRead|LiveResult|LiveBetRoundRecord|ILiveBetDesk|LiveBetDesk|LiveTables|TableOf|WaitForChangeAsync|ILiveRoundStore|LiveRoundStore|Dice|TryReadDice|JackpotRaw|JackpotAmount|LiveJackpot\w*|PoppedGates|PoppingGates)\b"),
                source);
        }

        Assert.Equal(5, seen);
    }

    /// <summary>
    /// A guest's bet: down when its time comes; what the dice pay it told only at the end, at the game's odds when they win its gate, nothing on
    /// another; a refunded round tells nothing. The table's totals follow.
    /// </summary>
    [Fact]
    public void A_guests_bet_follows_what_the_table_shows()
    {
        var guest = new TaiXiuLiveGuestName(5, "guest5");
        var (session, bet) = Enumerable.Range(1, 2_000)
            .Select(n => (Session: (long)n, Bets: TaiXiuLiveVirtualPlan.ForRound(n, Betting, [guest])))
            .Where(round => round.Bets is [{ Gate: (short)TaiXiuLiveGate.Tai }])
            .Select(round => (round.Session, round.Bets[0]))
            .First();
        var table = Table();
        table.Begin(9, session, Betting, [guest]);
        Assert.Equal(1, table.InRoom);
        Assert.Equal(guest, Assert.Single(table.Guests));

        Assert.Empty(table.Advance(9, bet.PlacedMs - 1));
        Assert.Empty(table.TotalsOf(9));
        Assert.Equal(bet, Assert.Single(table.Advance(9, bet.PlacedMs)));
        Assert.Empty(table.Advance(9, BettingMs));
        Assert.Equal((bet.Stake, 1), table.TotalsOf(9)[(short)TaiXiuLiveGate.Tai]);
        Assert.Empty(table.TotalsOf(8));

        // Paid only at the end, at the game's odds (0.98 net), once: 4-5-6 is Tài.
        Assert.Equal(new TaiXiuLiveGuestResult(5, bet.Stake, bet.Stake * 19_800 / 10_000), Assert.Single(table.Finish(9, "456")));
        Assert.Empty(table.Finish(9, "456"));

        // The same guest's next round, the dice on Xỉu: nothing back; a result the rules cannot read tells nothing.
        table.Begin(10, session, Betting, [guest]);
        table.Advance(10, BettingMs);
        Assert.Empty(table.Finish(10, "45"));
        Assert.Equal(new TaiXiuLiveGuestResult(5, bet.Stake, 0), Assert.Single(table.Finish(10, "123")));

        // A round refunded tells no result, however often refunded.
        table.Begin(11, session, Betting, [guest]);
        table.Advance(11, BettingMs);
        table.Refund(11);
        table.Refund(11);
        Assert.Empty(table.Finish(11, "456"));

        // A guest gone is no longer at the table.
        table.Begin(12, session, Betting, []);
        Assert.Equal(0, table.InRoom);
        Assert.Empty(table.Advance(12, BettingMs));
    }

    /// <summary>
    /// A guest has no purse: the table shows every bet of its plan, round after round, so a round's plan drawn again for its opening and crowd is
    /// what the table showed (the session statistics, 1965) — each bet at its own time, with its guest's name. A table off draws nothing again.
    /// </summary>
    [Fact]
    public void The_table_shows_every_planned_bet_and_draws_a_round_again_as_it_showed_it()
    {
        var table = Table();
        int planned = 0, placed = 0;
        for (var round = 1; round <= 300; round++)
        {
            table.Begin(round, round, Betting, Fifty);
            planned += TaiXiuLiveVirtualPlan.ForRound(round, Betting, Fifty).Count;
            placed += table.Advance(round, BettingMs).Count;
            table.Finish(round, "123");
        }

        Assert.Equal(planned, placed);

        var opens = new DateTimeOffset(2026, 11, 13, 14, 0, 0, TimeSpan.Zero);
        table.Begin(301, 42, Betting, Fifty);
        var told = table.Advance(301, BettingMs);
        var again = table.ShownIn(42, opens, Betting, Fifty);
        Assert.Equal(
            told.Select(bet => ($"guest{bet.PlayerId}", bet.Gate, bet.Stake, opens.AddMilliseconds(bet.PlacedMs))),
            again.Select(bet => (bet.Guest.DisplayName, bet.Gate, bet.Stake, bet.At)));
        Assert.Empty(Table(enabled: false).ShownIn(42, opens, Betting, Fifty));
        Assert.Empty(table.ShownIn(42, opens, Betting, []));
    }

    /// <summary>A table off shows nobody, draws nothing and says nothing for the close.</summary>
    [Fact]
    public void A_table_off_shows_nothing()
    {
        var off = Table(enabled: false);
        Assert.False(off.Enabled);
        off.Begin(1, 1, Betting, []);
        Assert.Empty(off.Advance(1, BettingMs));
        Assert.Equal(0, off.InRoom);
        Assert.Empty(off.TotalsOf(1));
        Assert.Empty(off.ShownToTheClose(1)!);
    }

    /// <summary>
    /// 🔴 The close's view of a round (what a jackpot of it would be shared over, §11): none until the table was told as far as its plan's last bet,
    /// then every guest on each gate with what it put there; another round: none.
    /// </summary>
    [Fact]
    public void The_table_tells_the_close_what_it_showed_only_once_told_its_last_bet()
    {
        var plan = TaiXiuLiveVirtualPlan.ForRound(42, Betting, Fifty);
        var last = plan[^1].PlacedMs;
        var table = Table();
        table.Begin(3, 42, Betting, Fifty);
        Assert.Null(table.ShownToTheClose(3));
        table.Advance(3, last - 1);
        Assert.Null(table.ShownToTheClose(3));
        table.Advance(3, last);

        var shown = table.ShownToTheClose(3)!;
        var totals = table.TotalsOf(3);
        Assert.Equal(totals.OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Value.Amount, gate.Value.Players)),
            shown.OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Value.Sum(stake => stake.Stake), gate.Value.Count)));
        Assert.All(shown.Values.SelectMany(stakes => stakes), stake => Assert.Equal($"guest{stake.PlayerId}", stake.DisplayName));
        Assert.Null(table.ShownToTheClose(4));
    }

    /// <summary>
    /// 🔴 What the core's close is told of the guests (ILiveShownStakes.AtClose, live-core-4): nothing it can trust before the table was told as
    /// far as its plan's last bet, nor for another Dealer round — null, and a pop of the round then pays nobody; then one line a guest and gate,
    /// exactly what the table shows. A table off has no guests: an empty list, never null — the players share the whole pop.
    /// </summary>
    [Fact]
    public void The_close_is_told_the_guests_the_table_showed_or_that_it_cannot_say()
    {
        var plan = TaiXiuLiveVirtualPlan.ForRound(42, Betting, Fifty);
        var last = plan[^1].PlacedMs;
        var table = Table();
        Assert.Null(table.AtClose(42));
        table.Begin(3, 42, Betting, Fifty);
        Assert.Null(table.AtClose(42));
        table.Advance(3, last - 1);
        Assert.Null(table.AtClose(42));
        table.Advance(3, last);

        var shown = table.AtClose(42)!;
        Assert.Null(table.AtClose(43));
        Assert.Equal(
            table.TotalsOf(3).OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Value.Amount, gate.Value.Players)),
            shown.GroupBy(stake => stake.Gate).OrderBy(gate => gate.Key).Select(gate => (gate.Key, gate.Sum(stake => stake.Amount), gate.Count())));
        Assert.All(shown, stake => Assert.Equal($"guest{stake.GuestId}", stake.Name));
        Assert.Equal(shown.Count, shown.Select(stake => (stake.GuestId, stake.Gate)).Distinct().Count());
        Assert.Equal(new TaiXiuLiveShownStakes(table).AtClose(42), shown);
        Assert.Equal(305, new TaiXiuLiveShownStakes(table).GameId);

        Assert.Empty(Table(enabled: false).AtClose(42)!);
    }

    /// <summary>The totals a table shows: our players' and the guests' added gate by gate, in the client's order; nothing of the guests on a gate they left alone.</summary>
    [Fact]
    public void The_totals_add_the_guests_to_the_players_gate_by_gate()
    {
        IReadOnlyList<TaiXiuLiveGateTotal> players = [new("BIG", 10_000, 1), new("SMALL", 0, 0), new("EVEN", 5_000, 1), new("ODD", 0, 0)];
        var merged = TaiXiuLiveVirtualTable.Merged(players, new Dictionary<short, (long, int)> { [1] = (50_000, 3), [4] = (7_000, 2) });
        TaiXiuLiveGateTotal[] expected = [new("BIG", 60_000, 4), new("SMALL", 0, 0), new("EVEN", 5_000, 1), new("ODD", 7_000, 2)];
        Assert.Equal(expected, merged);
        Assert.Equal(players, TaiXiuLiveVirtualTable.Merged(players, new Dictionary<short, (long, int)>()));
    }

    /// <summary>Every line a guest says is one a player could type: within the client's box, one showable line; a parity call names its own parity only.</summary>
    [Fact]
    public void Every_composed_line_is_one_the_client_would_take()
    {
        var random = new Random(11);
        var seen = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var even = TaiXiuLiveChatComposer.CallParity(even: true, random);
            var odd = TaiXiuLiveChatComposer.CallParity(even: false, random);
            Assert.Matches("(?i)(chẵn|chan)", even);
            Assert.DoesNotMatch("(?i)(lẻ|\\ble\\b)", even);
            Assert.Matches("(?i)(lẻ|\\ble\\b)", odd);
            Assert.DoesNotMatch("(?i)(chẵn|chan)", odd);
            foreach (var line in new[] { even, odd, TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, i % 2 == 0, random), TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, i % 2 == 0, random) })
            {
                seen++;
                var told = TaiXiuLiveNarration.ShownChat(line);
                Assert.True(told.Length <= 150, told);
                Assert.Equal(told, TaiXiuChatCommand.Line(told.Trim()));
                Assert.DoesNotContain('<', told);
                Assert.DoesNotContain('>', told);
            }
        }

        Assert.Equal(80_000, seen);
    }

    /// <summary>
    /// The chat: it talks with nobody watching, so the room's history (1959) is there for the next player who comes in; within the ceiling however
    /// many guests; a call never after its Dealer round, a guest gone never speaks; off, nothing.
    /// </summary>
    [Fact]
    public void The_guests_chat_talks_with_nobody_watching_and_keeps_within_its_ceiling()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 13, 14, 0, 0, TimeSpan.Zero));
        IReadOnlyList<TaiXiuLiveVirtualBet> bets = [.. Fifty.Select(guest => new TaiXiuLiveVirtualBet(guest.PlayerId, (short)(1 + (guest.PlayerId % 4)), 10_000, 0))];
        IReadOnlyList<TaiXiuLiveGuestResult> results = [.. Fifty.Select(guest => new TaiXiuLiveGuestResult(guest.PlayerId, 10_000, guest.PlayerId % 2 == 0 ? 19_800 : 0))];

        var alone = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(3));
        alone.Tick(1, Fifty);
        alone.Placed(1, bets);
        var said = 0;
        for (var tenth = 0; tenth < 100; tenth++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            said += alone.Tick(1, Fifty).Count;
        }

        Assert.True(said > 0, "no line in ten seconds of a room nobody watches");

        // Ten minutes of a table in full cry: every call and reaction asked for, every 100 ms a look.
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(3));
        chatter.Tick(1, Fifty);
        var told = 0;
        var tipped = 0;
        for (var tenth = 0; tenth < 6_000; tenth++)
        {
            if (tenth % 100 == 0)
            {
                chatter.Placed(1, bets);
                chatter.Finished(results, TaiXiuLiveRoad.None);
            }

            clock.Advance(TimeSpan.FromMilliseconds(100));
            var lines = chatter.Tick(1, Fifty);
            told += lines.Count(line => line.TipAmount is null);
            tipped += lines.Count(line => line.TipAmount is not null);
        }

        // Ten minutes at 20 a minute, its first burst aside; the tips apart, under their own ceiling.
        Assert.InRange(told, 180, 206);
        Assert.InRange(tipped, 1, (TaiXiuLiveBotChatter.TipsPerMinute * 10) + TaiXiuLiveBotChatter.TipBurstMost);

        // A call of a round gone says nothing, nor does a guest gone.
        var quiet = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 600), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(3));
        quiet.Tick(1, Fifty);
        for (var i = 0; i < 40; i++)
        {
            quiet.Placed(1, bets);
        }

        clock.Advance(TimeSpan.FromMilliseconds(1_501));
        Assert.DoesNotContain(quiet.Tick(2, Fifty), line => Regex.IsMatch(line.Text, "(?i)(chẵn|chan|tài|tai)"));
        quiet.Finished(results, TaiXiuLiveRoad.None);
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Empty(quiet.Tick(2, []));

        var off = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, false, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(3));
        Assert.False(off.Enabled);
        Assert.Empty(off.Tick(1, Fifty));
        Assert.False(new TaiXiuLiveBotOptions(false, true, 20).ChatEnabled);
    }

    /// <summary>
    /// The sizes the bot settings' seed gives game 305 (SeedBotSettings), over as many names as its reserve and every other game's places (the owner, 2026-11-13: "đông hơn
    /// Sunwin" — Sunwin's own room, on 347 hours of its frames: about 200 at 04:00 and 340 at 14:00; a round about 84 bettors on each of Tài and
    /// Xỉu, a gate's median 46 million, and 20 on each of Chẵn and Lẻ, 3.7 million): how many at the table at night, in the afternoon and at the
    /// evening's peak; how many bet each gate, and a gate's median money. The numbers go to the test's output: docs/THIET-KE-TAI-XIU-LIVE.md §14 quotes them.
    /// </summary>
    [Fact]
    public void The_sizes_hold_over_the_names_production_has()
    {
        var uses = CrowdComposeTests.ProductionUses();
        Assert.NotNull(uses.Of(TaiXiuLiveNarrator.GameId));
        var created = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var identities = Enumerable.Range(1, (int)uses.Reserve).Select(id => new CrowdIdentity(id, created)).ToList();
        var night = Measure(new DateTimeOffset(2026, 11, 13, 4, 0, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        var afternoon = Measure(new DateTimeOffset(2026, 11, 13, 14, 0, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        var peak = Measure(new DateTimeOffset(2026, 11, 13, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset), identities, uses);
        output.WriteLine($"night (04:00): {night}");
        output.WriteLine($"afternoon (14:00): {afternoon}");
        output.WriteLine($"peak (21:30): {peak}");

        // More than Sunwin's room at the hours it was measured (~289 and ~509 here, 2026-11-13), and more again at the evening's peak (~616).
        Assert.InRange(night.AtTable, 230, 330);
        Assert.InRange(afternoon.AtTable, 400, 580);
        Assert.InRange(peak.AtTable, afternoon.AtTable, 750);

        // A side gate about 40 % of the room, a parity gate about 9 %; a gate's money follows its bettors, at Sunwin's money a bettor.
        foreach (var hour in new[] { night, afternoon, peak })
        {
            Assert.InRange(hour.SideBettors / hour.AtTable, 0.36, 0.44);
            Assert.InRange(hour.ParityBettors / hour.AtTable, 0.07, 0.12);
            Assert.InRange(hour.SideMoneyP50 / hour.SideBettors, 350_000, 900_000);
            Assert.InRange(hour.ParityMoneyP50 / hour.ParityBettors, 100_000, 330_000);
        }

        // No name in two places: not a regular and a guest.
        var at = new DateTimeOffset(2026, 11, 13, 21, 30, 0, Calendar.TimeZone.BaseUtcOffset);
        var seated = CrowdNames.InUse(identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Seats, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        var standing = CrowdNames.InUse(identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Guests, at, uses, Calendar).Select(guest => guest.Id).ToHashSet();
        Assert.Empty(seated.Intersect(standing));
    }

    private static Sizes Measure(DateTimeOffset from, List<CrowdIdentity> identities, CrowdUses uses)
    {
        const int Rounds = 60;
        var table = Table();
        double atTable = 0, sideBettors = 0, parityBettors = 0;
        var sideMoney = new List<long>();
        var parityMoney = new List<long>();
        for (var round = 1; round <= Rounds; round++)
        {
            // A minute a round: our window, the Dealer's dice, the next.
            var at = from.AddMinutes(round);
            var names = CrowdNames.InUse(identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Seats, at, uses, Calendar)
                .Concat(CrowdNames.InUse(identities, TaiXiuLiveNarrator.GameId, CrowdUseKind.Guests, at, uses, Calendar))
                .Select(identity => new TaiXiuLiveGuestName(identity.Id, $"guest{identity.Id}"))
                .ToList();
            table.Begin(round, round, Betting, names);
            table.Advance(round, BettingMs);
            var totals = table.TotalsOf(round);
            atTable += names.Count;
            foreach (var gate in new[] { TaiXiuLiveGate.Tai, TaiXiuLiveGate.Xiu })
            {
                var (amount, players) = totals.GetValueOrDefault((short)gate);
                sideBettors += players;
                sideMoney.Add(amount);
            }

            foreach (var gate in new[] { TaiXiuLiveGate.Even, TaiXiuLiveGate.Odd })
            {
                var (amount, players) = totals.GetValueOrDefault((short)gate);
                parityBettors += players;
                parityMoney.Add(amount);
            }

            table.Finish(round, "123");
        }

        sideMoney.Sort();
        parityMoney.Sort();
        return new Sizes(
            atTable / Rounds, sideBettors / (2 * Rounds), parityBettors / (2 * Rounds), sideMoney[sideMoney.Count / 2], parityMoney[parityMoney.Count / 2]);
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

    private readonly record struct Sizes(double AtTable, double SideBettors, double ParityBettors, long SideMoneyP50, long ParityMoneyP50);
}
