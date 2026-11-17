using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot settings as a test sets them (docs/THIET-KE-QUAN-LY-BOT.md §5): a game's knobs in force now (<see cref="InForce"/>) and those in force
/// when a business day began (<see cref="AtDayStart"/>) — what a host on the database reads through its BotSettingsCache.
/// </summary>
internal sealed class TestBotKnobs : IBotKnobs
{
    /// <summary>The seed's day (V441): per mille of the fullest at each local hour.</summary>
    public static readonly IReadOnlyList<short> SeedDay =
        [620, 520, 420, 330, 290, 280, 300, 370, 450, 530, 600, 650, 680, 680, 700, 730, 770, 820, 880, 940, 980, 1000, 1000, 820];

    public Dictionary<short, BotGameSettings> InForce { get; } = [];

    public Dictionary<short, BotGameSettings> AtDayStart { get; } = [];

    /// <summary>A C5 page's knobs as the seed has them (V441: 320–329), for a test to change with <c>with</c>.</summary>
    public static BotGameSettings Seed(short gameId) => new(
        gameId,
        Visible: true,
        Seats: new CrowdPlace(0, 20),
        Guests: new CrowdPlace(200, 15),
        Day: SeedDay,
        Racers: 20,
        BetPercent: 90,
        AudiencePeak: 100,
        ChatOn: true,
        ChatPerHour: 1200,
        IconPermille: 20,
        TalkUnwatched: true,
        HistoryLines: 50,
        TipEverySeconds: 12,
        TipsPerMinute: 24,
        TopOn: true,
        LeaderLeast: 200_000_000,
        LeaderMost: 800_000_000);

    public BotGameSettings? Now(short gameId) => InForce.GetValueOrDefault(gameId);

    public BotGameSettings? OnDay(short gameId, DateOnly day, BusinessCalendar calendar) => AtDayStart.GetValueOrDefault(gameId);
}
