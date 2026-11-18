using System.Globalization;
using Games.BauCua.Live;
using Games.XocDia.Live;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// The live and C5 pages' bots read their knobs in the bot settings where they use them (docs/THIET-KE-QUAN-LY-BOT.md §3.3, §5): with the
/// settings, theirs — the chat switch under the compose master, the lines an hour, the tip pace, the icon share (twice for a reaction), whether to
/// talk to nobody, the guests' bet share, a hidden game's table, the top and its leader range of the business day; without (every other test), the
/// game's own options to the byte. Pure.
/// </summary>
public sealed class LiveBotKnobsTests
{
    private const short Game = BauCuaLiveRules.Id;
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly DateTimeOffset Opens = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly BauCuaBot Ann = new(501, "Ann");
    private static readonly BauCuaBot Ben = new(502, "Ben");

    [Fact]
    public void Without_settings_every_knob_is_the_games_own_and_with_them_the_settings_rule_under_the_master()
    {
        var seed = TestBotKnobs.Seed(Game);

        // No settings: the options, as before.
        Assert.True(LiveBotKnobs.Chats(null, master: true, chatOption: true));
        Assert.False(LiveBotKnobs.Chats(null, master: true, chatOption: false));
        Assert.True(LiveBotKnobs.Talks(null, () => false));
        Assert.Equal(0.9, LiveBotKnobs.BetChance(null, 0.9));
        Assert.Equal(90, LiveBotKnobs.BetPercent(null, 90));
        Assert.True(LiveBotKnobs.TopOn(null, master: true, topOption: true));
        Assert.False(LiveBotKnobs.TopOn(null, master: true, topOption: false));
        Assert.Equal((200_000_000L, 800_000_000L), LiveBotKnobs.Leader(null, 200_000_000, 800_000_000));

        // The settings turn the chat and the top on and off — never past the compose master, and nothing while the game hides its bots.
        Assert.True(LiveBotKnobs.Chats(seed, master: true, chatOption: false));
        Assert.False(LiveBotKnobs.Chats(seed, master: false, chatOption: false));
        Assert.False(LiveBotKnobs.Chats(seed with { ChatOn = false }, master: true, chatOption: true));
        Assert.False(LiveBotKnobs.Chats(seed with { Visible = false }, master: true, chatOption: true));
        Assert.True(LiveBotKnobs.TopOn(seed, master: true, topOption: false));
        Assert.False(LiveBotKnobs.TopOn(seed, master: false, topOption: false));
        Assert.False(LiveBotKnobs.TopOn(seed with { TopOn = false }, master: true, topOption: true));
        Assert.False(LiveBotKnobs.TopOn(seed with { Visible = false }, master: true, topOption: true));
        Assert.Equal((300_000_000L, 400_000_000L), LiveBotKnobs.Leader(seed with { LeaderLeast = 300_000_000, LeaderMost = 400_000_000 }, 1, 2));

        // Talking to nobody: as the seed, yes; told not to, only while someone listens.
        Assert.True(LiveBotKnobs.Talks(seed, () => false));
        Assert.False(LiveBotKnobs.Talks(seed with { TalkUnwatched = false }, () => false));
        Assert.True(LiveBotKnobs.Talks(seed with { TalkUnwatched = false }, () => true));

        // The seed's share is the very constant of the pages: a host on the seed draws every plan as before.
        Assert.Equal(BauCuaLiveVirtualPlan.BetChance, LiveBotKnobs.BetChance(seed, BauCuaLiveVirtualPlan.BetChance));
        Assert.Equal(XocDiaLiveVirtualPlan.BetChance, LiveBotKnobs.BetChance(seed, XocDiaLiveVirtualPlan.BetChance));
        Assert.Equal(TaiXiuLiveVirtualPlan.BetChance, LiveBotKnobs.BetPercent(seed, TaiXiuLiveVirtualPlan.BetChance));
    }

    [Fact]
    public void A_pace_reads_its_rates_from_the_settings_at_each_turn_and_its_options_without()
    {
        BotGameSettings? settings = null;
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), linesPerMinute: 4, tipEverySeconds: 12, tipsPerMinute: 24, new Random(5), () => settings);
        pace.Turn(Quiet(0));
        Assert.Equal((4.0, TimeSpan.FromSeconds(12), 24), (pace.LinesPerMinute, pace.TipEvery, pace.TipsPerMinute));

        // Saved: the next turn reads it — lines an hour ÷ 60, the tip pace, the tips a minute.
        settings = TestBotKnobs.Seed(Game) with { ChatPerHour = 120, TipEverySeconds = 30, TipsPerMinute = 6 };
        Assert.Equal(4.0, pace.LinesPerMinute);
        pace.Turn(Quiet(1));
        Assert.Equal((2.0, TimeSpan.FromSeconds(30), 6), (pace.LinesPerMinute, pace.TipEvery, pace.TipsPerMinute));

        // Within the pages' bounds, as the options.
        settings = settings with { ChatPerHour = 30, TipEverySeconds = 0, TipsPerMinute = 500 };
        pace.Turn(Quiet(2));
        Assert.Equal((1.0, TimeSpan.FromSeconds(1), 120), (pace.LinesPerMinute, pace.TipEvery, pace.TipsPerMinute));
        settings = settings with { ChatPerHour = 99_999 };
        pace.Turn(Quiet(3));
        Assert.Equal(60.0, pace.LinesPerMinute);

        // Read no more (a host whose settings are not read yet): the options again.
        settings = null;
        pace.Turn(Quiet(4));
        Assert.Equal((4.0, TimeSpan.FromSeconds(12), 24), (pace.LinesPerMinute, pace.TipEvery, pace.TipsPerMinute));
    }

    [Fact]
    public void The_settings_icon_share_makes_a_call_an_icon_at_its_per_mille_and_a_reaction_at_twice_it()
    {
        // Every draw is 30: a call (30 ≥ 20 ‰) is words, a reaction (30 < 40 ‰) an icon.
        var withSettings = Reactions(new Fixed(30), () => TestBotKnobs.Seed(Game) with { IconPermille = 20 });
        Assert.DoesNotContain("emo::", withSettings.Call, StringComparison.Ordinal);
        Assert.StartsWith("emo::", withSettings.Reaction, StringComparison.Ordinal);

        // The same draws with the options: 30 of 100 is past both their shares (2 %, 4 %) — words both.
        var without = Reactions(new Fixed(30), () => null);
        Assert.DoesNotContain("emo::", without.Call, StringComparison.Ordinal);
        Assert.DoesNotContain("emo::", without.Reaction, StringComparison.Ordinal);

        // None at 0 ‰, even when every draw is its least; the options' 2 % then gives an icon.
        Assert.DoesNotContain("emo::", Reactions(new Fixed(0), () => TestBotKnobs.Seed(Game) with { IconPermille = 0 }).Call, StringComparison.Ordinal);
        Assert.StartsWith("emo::", Reactions(new Fixed(0), () => null).Call, StringComparison.Ordinal);
    }

    [Fact]
    public void The_settings_bet_share_and_a_hidden_game_change_the_plan_and_the_seeds_share_draws_it_as_before()
    {
        IReadOnlyList<BauCuaBot> guests = [.. Enumerable.Range(1, 60).Select(i => new BauCuaBot(7_000 + i, "khách " + i.ToString(CultureInfo.InvariantCulture)))];
        var window = TimeSpan.FromSeconds(47);
        var before = BauCuaLiveVirtualPlan.ForRound(861_818, window, guests);
        var seeded = BauCuaLiveVirtualPlan.ForRound(861_818, window, guests, LiveBotKnobs.BetChance(TestBotKnobs.Seed(Game), BauCuaLiveVirtualPlan.BetChance));
        Assert.Equal(before.Bets, seeded.Bets);
        Assert.Empty(BauCuaLiveVirtualPlan.ForRound(861_818, window, guests, betChance: 0).Bets);
        Assert.Equal(guests.Count, BauCuaLiveVirtualPlan.ForRound(861_818, window, guests, betChance: 1).Bets.Select(bet => bet.PlayerId).Distinct().Count());

        IReadOnlyList<TaiXiuLiveGuestName> named = [.. guests.Select(guest => new TaiXiuLiveGuestName(guest.PlayerId, guest.DisplayName))];
        Assert.Empty(TaiXiuLiveVirtualPlan.ForRound(861_818, window, named, betChance: 0));
        Assert.Equal(named.Count, TaiXiuLiveVirtualPlan.ForRound(861_818, window, named, betChance: 100).Select(bet => bet.PlayerId).Distinct().Count());

        // A C5 table shows nothing while its game hides its bots.
        var knobs = new TestBotKnobs();
        var table = new BauCuaLiveVirtualTable(new BauCuaLiveCrowd(new BauCuaLiveBotOptions { Enabled = true }, CrowdUses.None, Vietnam), knobs);
        Assert.NotNull(table.PlanOf(Round(BauCuaLiveRules.Id)));
        knobs.InForce[Game] = TestBotKnobs.Seed(Game) with { Visible = false };
        Assert.Null(table.PlanOf(Round(BauCuaLiveRules.Id)));
    }

    [Fact]
    public void Xoc_dia_live_draws_a_round_without_guests_while_hidden_and_its_close_knows_it_showed_none()
    {
        var knobs = new TestBotKnobs();
        var table = XocDiaTable(knobs);
        knobs.InForce[XocDiaLiveRules.LiveGameId] = TestBotKnobs.Seed(XocDiaLiveRules.LiveGameId) with { Visible = false };
        var hidden = table.RoundOf(Round(XocDiaLiveRules.LiveGameId, id: 7, sessionId: 2_585_954))!;
        Assert.Empty(hidden.Bets);
        // Known, not unknown: a Sunwin pop on the round is shared by the players alone.
        Assert.Empty(table.AtClose(2_585_954)!);

        // Shown again, the next round's guests bet — every one, at the settings' 100 %.
        knobs.InForce[XocDiaLiveRules.LiveGameId] = TestBotKnobs.Seed(XocDiaLiveRules.LiveGameId) with { BetPercent = 100 };
        var shown = table.RoundOf(Round(XocDiaLiveRules.LiveGameId, id: 8, sessionId: 2_585_955))!;
        Assert.NotEmpty(shown.Bets);
        Assert.NotEmpty(table.AtClose(2_585_955)!);
        var all = XocDiaTable(new TestBotKnobs()).GuestsAt(Opens);
        Assert.Equal(all.Count, shown.Bets.Select(bet => bet.PlayerId).Distinct().Count());
    }

    [Fact]
    public void A_tops_switch_goes_by_now_its_leader_by_the_business_day_and_a_day_hidden_at_its_start_still_weighs()
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "400",
                [$"{CrowdUses.UsesKey}:323:Racers:Size"] = "20",
            })
            .Build());
        var day = new DateOnly(2026, 11, 13);
        var dayEnd = Vietnam.StartOf(day.AddDays(1));
        var options = new BauCuaLiveBotOptions { Enabled = true, VirtualTopEnabled = true };
        var crowd = new BauCuaLiveCrowd(options, uses, Vietnam);
        crowd.Know([.. Enumerable.Range(1, 400).Select(i => new BauCuaCrowdName(5_000 + i, "khách " + i.ToString(CultureInfo.InvariantCulture), DateTimeOffset.UnixEpoch))]);
        var knobs = new TestBotKnobs();
        var top = new BauCuaLiveVirtualTop(options, crowd, Vietnam, knobs);

        // Without settings: the pages' band. With them: the leader range of the day — never the one in force now (a change waits for the next day).
        Assert.InRange(top.StandingsAt(day, dayEnd)[0].Amount, 194_000_000, 824_000_000);
        knobs.AtDayStart[Game] = TestBotKnobs.Seed(Game) with { LeaderLeast = 300_000_000, LeaderMost = 300_000_000 };
        knobs.InForce[Game] = TestBotKnobs.Seed(Game) with { LeaderLeast = 900_000_000, LeaderMost = 900_000_000 };
        Assert.InRange(top.StandingsAt(day, dayEnd)[0].Amount, 291_000_000, 309_000_000);

        // The switch is a behaviour knob (§3.3): its top turned off now, or its bots hidden now — none at once; the day's own switch rules nothing.
        knobs.InForce[Game] = TestBotKnobs.Seed(Game) with { TopOn = false };
        Assert.Empty(top.StandingsAt(day, dayEnd));
        knobs.InForce[Game] = TestBotKnobs.Seed(Game) with { Visible = false };
        Assert.Empty(top.StandingsAt(day, dayEnd));
        knobs.AtDayStart[Game] = TestBotKnobs.Seed(Game) with { TopOn = false };
        knobs.InForce[Game] = TestBotKnobs.Seed(Game);
        Assert.NotEmpty(top.StandingsAt(day, dayEnd));

        // Hidden as the day began and shown again now: by the evening the racers have won as the day's shape says — never a day of zeros
        // (at the day's end the share is 1 whatever the shape: the evening is where the weighing shows).
        var evening = Vietnam.StartOf(day) + TimeSpan.FromHours(20);
        knobs.AtDayStart[Game] = TestBotKnobs.Seed(Game);
        var shown = top.StandingsAt(day, evening);
        knobs.AtDayStart[Game] = TestBotKnobs.Seed(Game) with { Visible = false };
        var hiddenThenShown = top.StandingsAt(day, evening);
        Assert.NotEmpty(shown);
        Assert.Equal(shown.Select(winner => winner.Amount), hiddenThenShown.Select(winner => winner.Amount));
    }

    [Fact]
    public void The_sunwin_pages_guests_chat_by_the_settings_switch_once_their_compose_line_is_gone()
    {
        var time = TimeProvider.System;
        var clock = new LiveChatClock(time, Vietnam);
        var knobs = new TestBotKnobs();

        // The table mounted, its chat switch no longer in compose: off without settings, as before; on with the seed's.
        var taiXiu = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(enabled: true, chatEnabled: false, 20), time, clock, NullLogger.Instance, new Random(3), knobs);
        var xocDia = new XocDiaLiveBotChatter(new XocDiaLiveBotOptions { Enabled = true }, time, clock, NullLogger.Instance, new Random(3), knobs);
        Assert.False(taiXiu.Enabled);
        Assert.False(xocDia.Enabled);
        knobs.InForce[TaiXiuLiveNarrator.GameId] = TestBotKnobs.Seed(TaiXiuLiveNarrator.GameId);
        knobs.InForce[XocDiaLiveRules.LiveGameId] = TestBotKnobs.Seed(XocDiaLiveRules.LiveGameId);
        Assert.True(taiXiu.Enabled);
        Assert.True(xocDia.Enabled);
        Assert.True(taiXiu.Talks(() => false));

        // Hidden, or told not to talk to nobody while nobody watches.
        knobs.InForce[TaiXiuLiveNarrator.GameId] = TestBotKnobs.Seed(TaiXiuLiveNarrator.GameId) with { TalkUnwatched = false };
        Assert.False(taiXiu.Talks(() => false));
        Assert.True(taiXiu.Talks(() => true));
        knobs.InForce[XocDiaLiveRules.LiveGameId] = TestBotKnobs.Seed(XocDiaLiveRules.LiveGameId) with { Visible = false };
        Assert.False(xocDia.Enabled);

        // The table off in compose: nothing the settings say turns it on.
        Assert.False(new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(enabled: false, chatEnabled: false, 20), time, clock, NullLogger.Instance, new Random(3), knobs).Enabled);
    }

    // A call of Ann's chips (second 3) and her reaction to the Dealer's two chickens (second 46), the pace reading `knobs`.
    private static (string Call, string Reaction) Reactions(Random random, Func<BotGameSettings?> knobs)
    {
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), 60, 3600, 120, random, knobs);
        var plan = new BauCuaLiveVirtualRound(861_818, TimeSpan.FromSeconds(47), [new BauCuaLiveGuestBet(Ann.PlayerId, 3, 10_000, TimeSpan.FromSeconds(2))]);
        var open = Round(BauCuaLiveRules.Id);
        Assert.Empty(pace.Turn(Sight(2, open, plan, Dealer(null))).Lines);
        var call = Assert.Single(pace.Turn(Sight(3, open, plan, Dealer(null))).Lines, line => line.Name == Ann.DisplayName);
        pace.Turn(Sight(40, open with { Status = LiveBetRoundStatus.Closed }, plan, Dealer(null)));
        pace.Turn(Sight(45, open with { Status = LiveBetRoundStatus.Closed }, plan, Dealer("chicken-chicken-crab")));
        var reaction = Assert.Single(
            pace.Turn(Sight(46, open with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines,
            line => line.Name == Ann.DisplayName);
        return (call.Text, reaction.Text);
    }

    private static BauCuaLiveChatSight Quiet(int seconds) => new(Opens.AddSeconds(seconds), DayPart.Evening, null, null, [], [], []);

    private static BauCuaLiveChatSight Sight(int seconds, LiveBetRoundRecord round, BauCuaLiveVirtualRound plan, LiveDealerRound dealer) =>
        new(Opens.AddSeconds(seconds), DayPart.Evening, new LiveTableRead(BauCuaLiveRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>()),
            plan, [Ann, Ben], [Ann, Ben], []);

    private static LiveDealerRound Dealer(string? result) => new(861_818, result is not null, Opens.AddSeconds(50), "Dealer", result, null, Opens);

    private static LiveBetRoundRecord Round(short gameId, long id = 7, long sessionId = 861_818) =>
        new(id, gameId, sessionId, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(47), Opens.AddSeconds(50), null, null, null, null, null);

    private static XocDiaLiveVirtualTable XocDiaTable(TestBotKnobs knobs)
    {
        var uses = CrowdUses.From(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [CrowdUses.ReserveKey] = "400",
                [$"{CrowdUses.UsesKey}:306:Guests:Size"] = "60",
                [$"{CrowdUses.UsesKey}:306:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            })
            .Build());
        var crowd = new XocDiaLiveCrowd(new XocDiaLiveBotOptions { Enabled = true }, uses, Vietnam);
        crowd.Know([.. Enumerable.Range(1, 1_000).Select(i => new XocDiaLiveCrowdName(5_000 + i, DateTimeOffset.UnixEpoch, "khách " + i.ToString(CultureInfo.InvariantCulture)))]);
        return new XocDiaLiveVirtualTable(crowd, knobs);
    }

    /// <summary>A random source whose every draw is <paramref name="value"/> (within its range) and every fraction 0.</summary>
    private sealed class Fixed(int value) : Random
    {
        public override int Next(int maxValue) => Math.Min(value, maxValue - 1);

        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);

        public override double NextDouble() => 0;
    }
}
