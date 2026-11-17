using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings' seed (V441_bot_settings_seed.sql) as the tests read it: what production's game hosts run with until the admin
/// saves a version — the crowd split the compose file's Crowd__ lines set before, and each game's knobs. Written by a script from the
/// migration, never by hand; <see cref="BotSettingsDatabaseTests"/> checks the migrated database holds exactly this.
/// </summary>
internal static class SeedBotSettings
{
    /// <summary>Version 1, effective from the past.</summary>
    public static BotSettings Version1 { get; } = new(1, null, DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture), 25000,
    [
        new(9, true, new CrowdPlace(120, 5), new CrowdPlace(63, 4), CrowdDay.Shared, 0, BetPercent: 92, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 20),
        new(12, true, new CrowdPlace(14, 14), new CrowdPlace(90, 6.4), CrowdDay.Shared, 0, BetPercent: 57, AudiencePeak: 100, ChatOn: true, ChatPerHour: 15, IconPermille: 20, TalkUnwatched: true, HistoryLines: 20),
        new(14, true, new CrowdPlace(74, 5), new CrowdPlace(91, 4), CrowdDay.Shared, 120, BetPercent: 92, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 20, TopOn: true, LeaderLeast: 200000000, LeaderMost: 500000000),
        new(16, true, new CrowdPlace(14, 14), new CrowdPlace(90, 6.4), CrowdDay.Shared, 20, BetPercent: 57, AudiencePeak: 100, ChatOn: true, ChatPerHour: 15, IconPermille: 20, TalkUnwatched: true, HistoryLines: 20, TopOn: true, LeaderLeast: 15000000, LeaderMost: 40000000),
        new(302, true, new CrowdPlace(0, 20), new CrowdPlace(40, 15), CrowdDay.Shared, 20, AudiencePeak: 100, ChatOn: true, ChatPerHour: 600, IconPermille: 20, TalkUnwatched: true, HistoryLines: 30, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(303, true, new CrowdPlace(0, 20), new CrowdPlace(60, 15), CrowdDay.Shared, 20, AudiencePeak: 100, ChatOn: true, ChatPerHour: 600, IconPermille: 20, TalkUnwatched: true, HistoryLines: 30, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(305, true, new CrowdPlace(150, 20), new CrowdPlace(500, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 15, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(306, true, new CrowdPlace(0, 20), new CrowdPlace(700, 20), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 15, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(320, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(321, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(322, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(323, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(324, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(327, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(329, true, new CrowdPlace(0, 20), new CrowdPlace(200, 15), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TipEverySeconds: 12, TipsPerMinute: 24, TopOn: true, LeaderLeast: 200000000, LeaderMost: 800000000),
        new(400, true, new CrowdPlace(24, 14), new CrowdPlace(0, 20), CrowdDay.Shared, 0, PerDeskMost: 3),
        new(404, true, new CrowdPlace(13, 5.5), new CrowdPlace(90, 5), CrowdDay.Shared, 20, BetPercent: 90, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(407, true, new CrowdPlace(13, 5.5), new CrowdPlace(90, 5), CrowdDay.Shared, 20, BetPercent: 92, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(415, true, new CrowdPlace(13, 5.5), new CrowdPlace(90, 5), CrowdDay.Shared, 20, BetPercent: 92, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(420, true, new CrowdPlace(13, 5.5), new CrowdPlace(90, 5), CrowdDay.Shared, 20, BetPercent: 92, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(422, true, new CrowdPlace(12, 10), new CrowdPlace(0, 20), CrowdDay.Shared, 20, BetPercent: 85, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(427, true, new CrowdPlace(13, 5.5), new CrowdPlace(90, 5), CrowdDay.Shared, 20, BetPercent: 92, AudiencePeak: 1000, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 40, TopOn: true, LeaderLeast: 300000000, LeaderMost: 1000000000),
        new(501, true, new CrowdPlace(12, 15), new CrowdPlace(70, 6), CrowdDay.Shared, 20, BetPercent: 55, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TopOn: true, LeaderLeast: 20000000, LeaderMost: 80000000),
        new(506, true, new CrowdPlace(14, 14), new CrowdPlace(90, 6.4), CrowdDay.Shared, 20, BetPercent: 60, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 50, TopOn: true, LeaderLeast: 20000000, LeaderMost: 80000000),
        new(507, true, new CrowdPlace(11, 14), new CrowdPlace(90, 6.4), CrowdDay.Shared, 20, BetPercent: 57, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 25, TopOn: true, LeaderLeast: 15000000, LeaderMost: 40000000),
        new(508, true, new CrowdPlace(12, 15), new CrowdPlace(70, 6), CrowdDay.Shared, 20, BetPercent: 55, AudiencePeak: 100, ChatOn: true, ChatPerHour: 1200, IconPermille: 20, TalkUnwatched: true, HistoryLines: 30, TopOn: true, LeaderLeast: 20000000, LeaderMost: 80000000),
    ]);

    /// <summary>The seed as a host's timeline: version 1 alone.</summary>
    public static BotSettingsHistory History() => new([Version1]);

    /// <summary>The seed's crowd split: what a host splits the crowd's names by.</summary>
    public static CrowdUses Uses => Version1.Crowd;
}
