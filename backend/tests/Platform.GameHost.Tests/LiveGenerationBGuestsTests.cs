using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The virtual tables of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306: their guests' chips are laid on the table every frame is told from, never on
/// the players' own numbers; every line and gift is one the page can show and says nothing false of the table. No database, no money.
/// </summary>
public sealed class LiveGenerationBGuestsTests
{
    private static readonly DateTimeOffset Opened = new(2026, 12, 26, 13, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(41);
    private static readonly IReadOnlyList<LiveGenerationBPlayer> Crowd = [.. Enumerable.Range(1, 200).Select(id => new LiveGenerationBPlayer(id, $"khach{id}"))];

    public static TheoryData<string> Games => new("TaiXiu", "XocDia");

    [Theory]
    [MemberData(nameof(Games))]
    public void A_rounds_chips_are_the_same_on_every_host_down_before_the_close_and_never_on_both_of_two_opposites(string name)
    {
        var habits = GameOf(name).Guests;
        var round = LiveGenerationBGuestPlan.ForRound(habits, 926_417, Window, Crowd);

        Assert.Equal(round.Bets, LiveGenerationBGuestPlan.ForRound(habits, 926_417, Window, Crowd).Bets);
        Assert.NotEqual(round.Bets, LiveGenerationBGuestPlan.ForRound(habits, 926_418, Window, Crowd).Bets);
        Assert.InRange(round.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 160, 199);
        Assert.All(round.Bets, bet => Assert.InRange(bet.At, TimeSpan.Zero, Window * LiveGenerationBGuestPlan.LastShare));
        Assert.All(round.Bets.GroupBy(bet => bet.PlayerId), guest =>
        {
            var gates = guest.Select(bet => bet.Gate).Distinct().ToList();
            Assert.InRange(gates.Count, 1, habits.MostGates);
            Assert.False(gates.Contains(habits.Opposites.One) && gates.Contains(habits.Opposites.Other));
        });
        Assert.Equal(habits.Gates.Select(gate => gate.Gate).Order(), round.Bets.Select(bet => bet.Gate).Distinct().Order());
    }

    [Fact]
    public void The_table_shown_is_the_players_and_the_guests_down_by_now_and_the_one_read_stays_as_it_was()
    {
        var time = new FakeTimeProvider(Opened);
        var guests = Guests(time, enabled: true);
        var table = Table(LiveBetRoundStatus.Open);

        // Nothing before this host has read the names.
        Assert.Same(table, guests.Shown(table));
        guests.Know([.. Enumerable.Range(1, 3_000).Select(id => new LiveCrowdName(new CrowdIdentity(id, Opened.AddDays(-30)), $"khach{id}"))]);

        time.Advance(Window / 2);
        var half = guests.Shown(table);
        time.Advance(Window / 2);
        var full = guests.Shown(table);
        var closed = guests.Shown(Table(LiveBetRoundStatus.Settled));

        Assert.InRange(guests.Now().Count, 120, 260);
        Assert.True(half.Totals[1] > 5_000 && full.Totals[1] > half.Totals[1] && full.Totals[2] > half.Totals[2]);
        Assert.Equal((full.Totals[1], full.PlayersByGate[1]), (closed.Totals[1], closed.PlayersByGate[1]));
        var plan = guests.RoundOf(table.Round!)!;
        Assert.Equal(5_000 + plan.Bets.Where(bet => bet.Gate == 1).Sum(bet => bet.Amount), full.Totals[1]);
        Assert.Equal(1 + plan.Bets.Where(bet => bet.Gate == 1).Select(bet => bet.PlayerId).Distinct().Count(), full.PlayersByGate[1]);
        Assert.Equal((5_000L, 1), (table.Totals[1], table.PlayersByGate[1]));

        // The switch of the compose file off: nobody, whatever is known.
        Assert.Same(table, Guests(time, enabled: false).Shown(table));
    }

    [Theory]
    [MemberData(nameof(Games))]
    public void What_the_guests_say_fits_the_page_and_is_said_only_while_it_is_true(string name)
    {
        var game = GameOf(name);
        var rules = new LiveRulesCatalog().RulesOf(game.GameId)!;
        var pace = new LiveGenerationBGuestPace(game.Guests.Voice, rules, new Random(7));
        var raw = name == "TaiXiu" ? "666" : "3";
        var results = Enumerable.Range(1, 12).Select(i => new LiveResult(1_000 - i, raw, Opened, null)).ToList();
        var said = new List<LiveGenerationBGuestSaying>();
        for (var second = 0; second < 40 * 65; second++)
        {
            // Forty rounds of 65 s: 41 s taking bets, the result 10 s after the close.
            var (at, sid) = (second % 65, 1_000 + (second / 65));
            var opened = Opened.AddSeconds(second - at);
            var status = at < 41 ? LiveBetRoundStatus.Open : at < 51 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
            var table = Table(status, sid, opened, status == LiveBetRoundStatus.Settled ? raw : null, game.GameId);
            var plan = LiveGenerationBGuestPlan.ForRound(game.Guests, sid, Window, Crowd);
            said.AddRange(pace.Turn(new LiveGenerationBGuestSight(
                Opened.AddSeconds(second), DayPart.Evening, new LiveTableView(second, table, results), plan, Crowd, Knobs: null)));
        }

        var lines = said.Where(saying => saying.Text is not null).Select(saying => saying.Text!).ToList();
        Assert.InRange(lines.Count, 200, 43 * 20);
        Assert.True(lines.Distinct().Count() > 100, $"{lines.Distinct().Count()} different lines of {lines.Count}");
        Assert.All(lines, line => Assert.True(LiveGenerationBGuestPace.Fits(line), line));
        Assert.Contains(lines, line => line.Contains("Alice", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("bệt", StringComparison.OrdinalIgnoreCase));
        if (name == "TaiXiu")
        {
            Assert.DoesNotContain(lines, line => line.Contains("chẵn", StringComparison.OrdinalIgnoreCase) || line.Contains("lẻ", StringComparison.OrdinalIgnoreCase));
        }

        var tips = said.Where(saying => saying.Text is null).ToList();
        Assert.InRange(tips.Count, 40, 43 * 24);
        Assert.All(tips, tip => Assert.NotNull(LiveGenerationBGifts.ByPrice(tip.Tip)));
        Assert.All(said, saying => Assert.Contains(Crowd, guest => guest.Name == saying.Name));

        // The Dealer's table silent for an hour: nobody talks to an empty chair.
        var silent = Table(LiveBetRoundStatus.Voided, 1_039, Opened, null, game.GameId);
        Assert.Empty(Enumerable.Range(0, 120).SelectMany(second => pace.Turn(new LiveGenerationBGuestSight(
            Opened.AddHours(2).AddSeconds(second), DayPart.Evening, new LiveTableView(1, silent, results), null, Crowd, Knobs: null))));
    }

    private static ILiveGenerationBGame GameOf(string name) => name == "TaiXiu" ? new TaiXiuLiveBigSmallGame() : new XocDiaLiveSevenGatesGame();

    private static LiveTableRead Table(
        LiveBetRoundStatus status, long sid = 926_417, DateTimeOffset? opened = null, string? result = null, short gameId = 2305)
    {
        var opens = opened ?? Opened;
        return new LiveTableRead(
            gameId,
            new LiveDealerRound(sid, result is not null, opens + Window + TimeSpan.FromSeconds(5), "Alice", result, result is null ? null : opens.AddSeconds(51), opens),
            new LiveBetRoundRecord(sid, gameId, sid, status, opens, opens + Window, opens + Window + TimeSpan.FromSeconds(5), null, null, null, null, result),
            new Dictionary<short, long> { [1] = 5_000 },
            1,
            new Dictionary<short, int> { [1] = 1 });
    }

    internal static LiveGenerationBGuests<TaiXiuLiveBigSmallGame> Guests(TimeProvider time, bool enabled)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["TaiXiu:LiveBigSmall:Bots:Enabled"] = enabled ? "true" : "false",
            ["Crowd:Reserve"] = "3000",
            ["Crowd:Uses:2305:Guests:Size"] = "200",
            ["Crowd:Uses:2305:Guests:StayMinutes"] = "15",
        }).Build();
        return new LiveGenerationBGuests<TaiXiuLiveBigSmallGame>(
            new TaiXiuLiveBigSmallGame(), configuration, CrowdUses.From(configuration), BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId), time, new NoSettings());
    }

    private sealed class NoSettings : IBotKnobs
    {
        public BotGameSettings? Now(short gameId) => null;

        public BotGameSettings? OnDay(short gameId, DateOnly day, BusinessCalendar calendar) => null;
    }
}
