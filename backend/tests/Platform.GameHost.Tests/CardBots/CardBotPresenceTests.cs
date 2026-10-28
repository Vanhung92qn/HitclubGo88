using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.CardBots;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Tables;
using Platform.Protocol.TienLen;

namespace Platform.GameHost.Tests.CardBots;

/// <summary>
/// What a card game's table list shows of its bots (docs/THIET-KE-BOT-GAME-BAI.md §4.6; the owner 2026-10-28: "không có
/// người thì bot không chơi nhưng chọn bàn phải thấy bot"): a number from the admin's settings as the director last read
/// them and the business day's hour — 0 unless the game's bots are on and play, at a stake and size they sit at; the same on
/// every host; and drifting, never jumping.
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
    public void Nothing_is_shown_unless_the_games_bots_are_on_and_play_at_a_stake_and_size_they_sit_at()
    {
        var on = Settings();
        Assert.True(Presence(on).Shown(TienLen, 1_000, 4, Evening) > 0);

        // No row for the game — or the settings not read: closed.
        Assert.Equal(0, Presence(null).Shown(TienLen, 1_000, 4, Evening));
        Assert.Equal(0, Presence(on with { Enabled = false }).Shown(TienLen, 1_000, 4, Evening));
        Assert.Equal(0, Presence(on with { ListPeak = 0 }).Shown(TienLen, 1_000, 4, Evening));
        Assert.Equal(0, Presence(on with { StakeMin = 2_000 }).Shown(TienLen, 1_000, 4, Evening));
        Assert.Equal(0, Presence(on with { StakeMax = 500 }).Shown(TienLen, 1_000, 4, Evening));

        // A stake off the game's list, a size it does not serve, a game whose bots do not play yet.
        Assert.Equal(0, Presence(on).Shown(TienLen, 1_500, 4, Evening));
        Assert.Equal(0, Presence(on).Shown(TienLen, 1_000, 3, Evening));
        Assert.Equal(0, new CardBotPresence(_ => on, [], Zone).Shown(TienLen, 1_000, 4, Evening));
    }

    [Fact]
    public void Most_are_shown_at_the_cheap_stakes_of_the_full_table_in_the_evening_about_the_admins_number()
    {
        var presence = Presence(Settings());
        int At(long stake, int seats = 4, DateTimeOffset? now = null) => presence.Shown(TienLen, stake, seats, now ?? Evening);

        // The busiest stake at the evening's peak: about the admin's list_peak (40), within the shimmer.
        Assert.InRange(At(1_000), 30, 46);

        // Fewer toward the dearest stakes — none at the dearest, where no bot's wallet could sit —, fewer at the table of two,
        // fewer in the small hours; and every stake of the cheap end shows somebody in the evening.
        Assert.InRange(At(100_000), 1, At(1_000) / 4);
        Assert.Equal(0, At(10_000_000));
        Assert.InRange(At(1_000, seats: 2), 1, At(1_000) * 2 / 3);
        Assert.InRange(At(1_000, now: SmallHours), 1, At(1_000) / 2);
        Assert.All(new long[] { 100, 500, 1_000, 2_000, 5_000, 10_000, 20_000 }, stake => Assert.True(At(stake) > 0, $"Stake {stake} shows nobody."));
    }

    [Fact]
    public void Every_host_shows_the_same_number_and_it_drifts_a_player_at_a_time()
    {
        var one = Presence(Settings());
        var another = Presence(Settings());
        var seen = new HashSet<int>();
        var last = one.Shown(TienLen, 2_000, 4, Evening);
        for (var second = 1; second <= 3_600; second++)
        {
            var now = Evening.AddSeconds(second);
            var shown = one.Shown(TienLen, 2_000, 4, now);
            Assert.Equal(shown, another.Shown(TienLen, 2_000, 4, now));
            Assert.InRange(shown - last, -1, 1);
            seen.Add(shown);
            last = shown;
        }

        // Alive: it moves within the hour.
        Assert.True(seen.Count > 3, $"Only {seen.Count} numbers in an hour.");
    }

    [Fact]
    public async Task The_director_hands_over_the_settings_it_read_and_none_once_they_cannot_be_read()
    {
        var settings = new ScriptedSettings([Settings()]);
        var time = new StagedClock(Evening);
        using var director = new CardBotDirector(settings, new NoReserve(), () => [], new ScriptedRooms(), [TienLen], [new TienLenBotGame()], time, NullLogger.Instance);
        var presence = new CardBotPresence(director.SettingsOf, [new TienLenBotGame()], Zone);

        // Before the first read: nothing.
        Assert.Equal(0, presence.Shown(TienLen, 1_000, 4, Evening));

        await director.TickAsync(Ct);
        Assert.Equal<short?>(40, director.SettingsOf(TienLenWire.GameId)?.ListPeak);
        Assert.Null(director.SettingsOf(2));
        Assert.True(presence.Shown(TienLen, 1_000, 4, Evening) > 0);

        // The settings cannot be read: closed — no bot sits down, and the list shows none.
        settings.Fails = true;
        time.Advance(CardBotDirector.SettingsEvery);
        await director.TickAsync(Ct);
        Assert.Null(director.SettingsOf(TienLenWire.GameId));
        Assert.Equal(0, presence.Shown(TienLen, 1_000, 4, Evening));
    }

    private static CardBotPresence Presence(CardBotSettingsRow? settings) => new(_ => settings, [new TienLenBotGame()], Zone);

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
}
