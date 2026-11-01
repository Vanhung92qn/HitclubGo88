using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// How many bots sit in a pool of a card game (docs/THIET-KE-BOT-GAME-BAI.md §4.6, §4.7; the owner 2026-10-29: "hiển thị bao
/// nhiêu thì bot ngồi chờ sẵn bấy nhiêu"): a number from the admin's settings and the business day's hour — none unless the
/// game's bots are on and play, at a stake and size they sit at; the same on every host; and drifting, never jumping.
/// </summary>
public sealed class CardBotPresenceTests
{
    private static readonly TimeZoneInfo Zone = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).TimeZone;

    // 21:30 and 04:30 in Hồ Chí Minh City (UTC+7): the evening's peak, and the small hours.
    private static readonly DateTimeOffset Evening = new(2026, 10, 28, 14, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SmallHours = new(2026, 10, 27, 21, 30, 0, TimeSpan.Zero);

    private static readonly TienLenGame TienLen = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void No_bot_is_wanted_unless_the_games_bots_are_on_and_play_at_a_stake_and_size_they_sit_at()
    {
        var on = Settings();
        Assert.True(Presence().Wanted(TienLen, on, 1_000, 4, Evening) > 0);

        // No row for the game — or the settings not read: closed. Another game's row is not this game's.
        Assert.Equal(0, Presence().Wanted(TienLen, null, 1_000, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on with { Enabled = false }, 1_000, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on with { ListPeak = 0 }, 1_000, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on with { StakeMin = 2_000 }, 1_000, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on with { StakeMax = 500 }, 1_000, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on with { GameId = 2 }, 1_000, 4, Evening));

        // A stake off the game's list, a size it does not serve, a game whose bots do not play yet.
        Assert.Equal(0, Presence().Wanted(TienLen, on, 1_500, 4, Evening));
        Assert.Equal(0, Presence().Wanted(TienLen, on, 1_000, 3, Evening));
        Assert.Equal(0, new CardBotPresence([], Zone).Wanted(TienLen, on, 1_000, 4, Evening));
        Assert.Equal(0, new CardBotPresence([], Zone).AtPeak(TienLen, on, 1_000, 4));
    }

    [Fact]
    public void Most_sit_at_the_cheap_stakes_of_the_full_table_in_the_evening_about_the_admins_number()
    {
        var presence = Presence();
        var on = Settings();
        int At(long stake, int seats = 4, DateTimeOffset? now = null) => (int)Math.Round(presence.Wanted(TienLen, on, stake, seats, now ?? Evening));

        // The busiest stake at the evening's peak: about the admin's list_peak (40), within the shimmer — and its peak, with no
        // shimmer, what the director measures its reserve against.
        Assert.InRange(At(1_000), 30, 46);
        Assert.InRange(presence.AtPeak(TienLen, on, 1_000, 4), 38, 40);

        // Fewer toward the dearest stakes — none at the dearest, where no bot's wallet could sit —, fewer at the table of two,
        // fewer in the small hours; and every stake of the cheap end has somebody in the evening.
        Assert.InRange(At(100_000), 1, At(1_000) / 4);
        Assert.Equal(0, At(10_000_000));
        Assert.InRange(At(1_000, seats: 2), 1, At(1_000) * 2 / 3);
        Assert.InRange(At(1_000, now: SmallHours), 1, At(1_000) / 2);
        Assert.All(new long[] { 100, 500, 1_000, 2_000, 5_000, 10_000, 20_000 }, stake => Assert.True(At(stake) > 0, $"Stake {stake} wants nobody."));
    }

    [Fact]
    public void Every_host_wants_the_same_number_and_it_drifts_a_bot_at_a_time()
    {
        var one = Presence();
        var another = Presence();
        var on = Settings();
        var seen = new HashSet<int>();
        int At(CardBotPresence presence, DateTimeOffset now) => (int)Math.Round(presence.Wanted(TienLen, on, 2_000, 4, now));
        var last = At(one, Evening);
        for (var second = 1; second <= 3_600; second++)
        {
            var now = Evening.AddSeconds(second);
            var wanted = At(one, now);
            Assert.Equal(wanted, At(another, now));
            Assert.InRange(wanted - last, -1, 1);
            seen.Add(wanted);
            last = wanted;
        }

        // Alive: it moves within the hour.
        Assert.True(seen.Count > 3, $"Only {seen.Count} numbers in an hour.");
    }

    /// <summary>
    /// What the number comes to at a pool's one table (§4.9): none for a pool the hour asks less than half a bot of; a place always
    /// left for a person and no table crowded with bots; and over an hour every number from one up, moving a bot at a time, on a
    /// beat of each pool's own.
    /// </summary>
    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 3)]
    [InlineData(5, 4)]
    [InlineData(9, 4)]
    public void A_pools_one_table_holds_from_one_bot_to_a_few_drifting_a_bot_at_a_time(int seats, int most)
    {
        Assert.Equal(most, CardBotPresence.MostAt(seats));
        Assert.Equal(0, CardBotPresence.AtOneTable(0.49, TienLen.GameId, 3, seats, Evening));
        Assert.Equal(1, CardBotPresence.AtOneTable(0.5, TienLen.GameId, 3, seats, Evening));
        Assert.Equal(1, CardBotPresence.AtOneTable(1, TienLen.GameId, 3, seats, Evening));

        var seen = new HashSet<int>();
        var last = CardBotPresence.AtOneTable(40, TienLen.GameId, 3, seats, Evening);
        for (var second = 1; second <= 3_600; second++)
        {
            var now = Evening.AddSeconds(second);
            var there = CardBotPresence.AtOneTable(40, TienLen.GameId, 3, seats, now);
            Assert.InRange(there - last, -1, 1);
            seen.Add(there);
            last = there;
        }

        Assert.Equal(Enumerable.Range(1, most), seen.Order());

        // The hour asks for two at most: never a third, whatever the beat.
        if (most > 2)
        {
            Assert.All(
                Enumerable.Range(0, 3_600).Select(second => CardBotPresence.AtOneTable(1.5, TienLen.GameId, 3, seats, Evening.AddSeconds(second))),
                there => Assert.InRange(there, 1, 2));
        }

        // Pools are not in step: at some minute of the hour two of them differ.
        if (most > 1)
        {
            Assert.Contains(
                Enumerable.Range(0, 60).Select(minute => Evening.AddMinutes(minute)),
                now => CardBotPresence.AtOneTable(40, TienLen.GameId, 3, seats, now) != CardBotPresence.AtOneTable(40, TienLen.GameId, 4, seats, now));
        }
    }

    [Fact]
    public async Task The_director_hands_over_the_settings_it_read_and_none_once_they_cannot_be_read()
    {
        var settings = new ScriptedSettings([Settings()]);
        var time = new StagedClock(Evening);
        using var director = new CardBotDirector(
            settings, new NoReserve(), () => [], new ScriptedRooms(), new NoStaging(), [TienLen], [new TienLenBotGame()], Presence(), () => true, _ => true, time, NullLogger.Instance);

        // Before the first read: nothing.
        Assert.Null(director.SettingsOf(TienLenWire.GameId));

        await director.TickAsync(Ct);
        Assert.Equal<short?>(40, director.SettingsOf(TienLenWire.GameId)?.ListPeak);
        Assert.Null(director.SettingsOf(2));

        // The settings cannot be read: closed — no game's bots are on, and no bot sits down.
        settings.Fails = true;
        time.Advance(CardBotDirector.SettingsEvery);
        await director.TickAsync(Ct);
        Assert.Null(director.SettingsOf(TienLenWire.GameId));
        Assert.Empty(director.Settings());
    }

    private static CardBotPresence Presence() => new([new TienLenBotGame()], Zone);

    private static CardBotSettingsRow Settings() => new(
        TienLenWire.GameId, Enabled: true, BotsPerTable: 8, JoinMinMs: 2_000, JoinMaxMs: 8_000, StakeMin: null, StakeMax: null, RoundsMin: 5, RoundsMax: 30,
        ThinkMinMs: 600, ThinkMaxMs: 5_000, ArrangeMinMs: 15_000, ArrangeMaxMs: 45_000, Skill: 3, DecoyTables: 0, BuyInMinStakes: 20, BuyInMaxStakes: 60,
        LossCap: 500_000, RecoveryMode: 1, RecoveryExit: 0, RecoverWithPeopleOnly: true, ListPeak: 40);

    private sealed class ScriptedSettings(IReadOnlyList<CardBotSettingsRow> rows) : ICardBotSettings
    {
        public bool Fails { get; set; }

        public Task<IReadOnlyList<CardBotSettingsRow>> ReadAsync(CancellationToken cancellationToken) =>
            Fails ? Task.FromException<IReadOnlyList<CardBotSettingsRow>>(new TimeoutException("The settings were not read.")) : Task.FromResult(rows);
    }

    private sealed class NoReserve : ICardBotReserve
    {
        public Task<IReadOnlyList<CardBotRow>> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<CardBotRow>>([]);
    }

    private sealed class NoStaging : ITableStaging
    {
        public ValueTask<bool> StageAsync(long tableId, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public ValueTask<bool> HoldAsync(long tableId, int place, long playerId, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public bool IsHeld(long tableId) => false;
    }
}
