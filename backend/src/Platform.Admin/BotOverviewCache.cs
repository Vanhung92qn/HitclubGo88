using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Admin;

/// <summary>
/// The crowd as the page "Bot & bàn ảo" shows it (docs/THIET-KE-QUAN-LY-BOT.md §10): its stock now and its curve over the business
/// day, worked out with the hosts' own split over the versions they hold. The curve is some 50 splits of every name: kept a minute,
/// or until a version is saved or cancelled.
/// </summary>
public sealed class BotOverviewCache(BotAdmin bots, BusinessCalendar calendar, TimeProvider time)
{
    /// <summary>How long a worked-out overview is shown again.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(1);

    private volatile Kept? _kept;

    /// <summary>The crowd now and over the day, for the versions read (newest first).</summary>
    public async Task<CrowdDto> ReadAsync(IReadOnlyList<BotSettingsVersion> versions, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(versions);
        var key = string.Join(',', versions.Select(version => version.Cancelled ? -version.Settings.Version : version.Settings.Version));
        if (_kept is { } kept && kept.Key == key && time.GetUtcNow() - kept.At < KeptFor)
        {
            return kept.Crowd;
        }

        var identities = await bots.CrowdNamesAsync(cancellationToken).ConfigureAwait(false);
        var standing = versions.Where(version => !version.Cancelled && version.Settings.Problems().Count == 0).Select(version => version.Settings).ToList();
        var crowd = standing.Count == 0 ? Empty(identities.Count) : Work(identities, new BotSettingsHistory(standing), now);
        _kept = new Kept(key, time.GetUtcNow(), crowd);
        return crowd;
    }

    private CrowdDto Work(IReadOnlyList<CrowdIdentity> identities, BotSettingsHistory history, DateTimeOffset now)
    {
        var count = CrowdNames.Count(identities, now, history, calendar);
        var games = history.SettingsAt(now).Games.Keys
            .Union(count.Shown.Keys.Select(key => (short)key.GameId))
            .Union(count.RacingByGame.Keys.Select(game => (short)game))
            .Order()
            .Select(game => new GameCrowdDto(
                game,
                count.Shown.GetValueOrDefault((game, CrowdUseKind.Seats)),
                count.Shown.GetValueOrDefault((game, CrowdUseKind.Guests)),
                count.Held.GetValueOrDefault((game, CrowdUseKind.Seats)),
                count.Held.GetValueOrDefault((game, CrowdUseKind.Guests)),
                count.RacingByGame.GetValueOrDefault(game)))
            .ToList();
        var day = BotOverview.Day(identities, history, now, calendar)
            .Select(point => new PointDto(point.At, [.. point.Games.Select(game => new ShownDto(game.GameId, game.Seats, game.Guests))]))
            .ToList();
        return new CrowdDto(count.Names, history.SettingsAt(now).Reserve, count.Big, count.Racers, count.Free, games, day);
    }

    private static CrowdDto Empty(int names) => new(names, 0, 0, 0, 0, [], []);

    private sealed record Kept(string Key, DateTimeOffset At, CrowdDto Crowd);

    /// <param name="Names">The crowd's names (kind 3, no test, no pool).</param>
    /// <param name="Reserve">The names the shares are sized for (should equal <paramref name="Names"/>).</param>
    /// <param name="Free">Names free now: Tài Xỉu's crowd draws from these.</param>
    public sealed record CrowdDto(int Names, long Reserve, int Big, int Racers, int Free, IReadOnlyList<GameCrowdDto> Games, IReadOnlyList<PointDto> Day);

    /// <param name="SeatsHeld">Names its seats hold this stint but do not show now (outside their stay).</param>
    public sealed record GameCrowdDto(short GameId, int SeatsShown, int GuestsShown, int SeatsHeld, int GuestsHeld, int Racing);

    public sealed record PointDto(DateTimeOffset At, IReadOnlyList<ShownDto> Games);

    public sealed record ShownDto(short GameId, int Seats, int Guests);
}
