using Games.TaiXiu.Md5;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TaiXiu.Md5;

/// <summary>One racer of a business day on Tài Xỉu MD5's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
public sealed record TaiXiuMd5Racer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>A row of MD5's virtual top: a racer, and what it has won so far over the days asked.</summary>
public sealed record TaiXiuMd5TopWinner(long PlayerId, string DisplayName, long Won);

/// <summary>
/// Tài Xỉu MD5's virtual top (Phiếu B M4, 2026-12-18 — the owner: "Md5 cũng chưa có xếp hạng ảo"; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §8): the
/// racers its ranking's "Tổng thắng" shows beside the real players, as Tài Xỉu Jackpot's page does (<c>TaiXiuC5JackpotVirtualTop</c>, the same
/// numbers): the names the crowd's split gives game 2100's top for a business day (its <c>racers</c> knob, as the day began; never among any game's
/// seats or guests that day, nor free), at most <see cref="Racers"/>, the day's leader ending it between the day's <c>leader_least</c> and
/// <c>leader_most</c> (<see cref="LeastLeaderTotal"/>–<see cref="MostLeaderTotal"/> without), each racer's total shared out over the day as
/// 2100's guests fill its table (its <c>day_permille</c>). A week is its days from Monday summed; a day gone by stands as it ended.
/// <para>
/// Pure: the names, the bot settings' versions and the calendar are given; the same on every Api and every colour. 🔴 The invented amounts appear
/// ONLY in the ranking's answer — never in chat, history, the lobby's ticker, a report or anything written; a real player keeps its real net.
/// The top shows while the settings in force now show 2100's bots and its top switch is on (<see cref="Shows"/>); a day's racers and
/// their range go by the settings in force as that day began, so a change waits for the next day and the amounts never jump.
/// </para>
/// </summary>
public static class TaiXiuMd5VirtualTop
{
    /// <summary>The most racers of a day.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with, when the day's settings give none.</summary>
    public const long LeastLeaderTotal = 200_000_000;

    /// <summary>The most the day's leader ends the day with, when the day's settings give none.</summary>
    public const long MostLeaderTotal = 800_000_000;

    private const double Decay = 0.7;
    private const double TotalSpread = 0.15;
    private const double EarliestPace = 0.6;
    private const double LatestPace = 1.6;
    private const double Wobble = 0.03;

    /// <summary>Amounts in whole thousands: a thousand reads as a person's total.</summary>
    private const long SmallestStep = 1_000;

    private const ulong RacerSalt = 0x2100_3D5A_0000_70F1UL;
    private const ulong WobbleSalt = 0x2100_3D5A_0000_70F2UL;

    // The day's fullness is summed in steps this long (the day's shape moves slowly: an hour's value interpolated to the next).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    /// <summary>Whether the top shows now: game 2100's row in the settings in force at <paramref name="now"/> shows its bots and its top is on.</summary>
    public static bool Shows(BotSettingsHistory settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.SettingsAt(now).Of(TaiXiuMd5Game.GameId) is { Visible: true, TopOn: true };
    }

    /// <summary>
    /// The racers of business day <paramref name="day"/> among <paramref name="names"/>: the names the crowd's split gives 2100's top that day,
    /// what each ends the day with and how late — none when the day's settings give 2100 no racer.
    /// </summary>
    public static IReadOnlyList<TaiXiuMd5Racer> RacersOf(
        DateOnly day, IReadOnlyList<TaiXiuMd5CrowdName> names, BotSettingsHistory settings, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(calendar);
        var start = calendar.StartOf(day);
        if (settings.SettingsAt(start).Of(TaiXiuMd5Game.GameId) is not { Racers: >= 1 } onDay)
        {
            return [];
        }

        var byId = names.ToDictionary(name => name.PlayerId);
        var drawn = CrowdNames.InUse([.. names.Select(name => name.Identity)], TaiXiuMd5Game.GameId, CrowdUseKind.Racers, start, settings, calendar);
        var race = Race with { LeastLeaderTotal = onDay.LeaderLeast ?? LeastLeaderTotal, MostLeaderTotal = onDay.LeaderMost ?? MostLeaderTotal };
        return [.. race.RacersOf(day, drawn, identity => identity.Id, onDay.Racers)
            .Select(racer => new TaiXiuMd5Racer(racer.Name.Id, byId[racer.Name.Id].DisplayName, racer.Total, racer.Pace))];
    }

    /// <summary>
    /// The top over business days <paramref name="first"/> to <paramref name="last"/> at <paramref name="now"/>: each day's standings
    /// (<see cref="StandingsAt"/>) summed by name, best first, ties by id; none while the top does not show (<see cref="Shows"/>).
    /// <paramref name="racersOf"/> gives a day's racers (<see cref="RacersOf"/>, which a caller may keep for the day).
    /// </summary>
    public static IReadOnlyList<TaiXiuMd5TopWinner> Over(
        DateOnly first, DateOnly last, DateTimeOffset now, Func<DateOnly, IReadOnlyList<TaiXiuMd5Racer>> racersOf, BotSettingsHistory settings,
        BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(racersOf);
        if (!Shows(settings, now))
        {
            return [];
        }

        var sums = new Dictionary<long, TaiXiuMd5TopWinner>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            foreach (var winner in StandingsAt(day, now, racersOf(day), settings, calendar))
            {
                sums[winner.PlayerId] = sums.TryGetValue(winner.PlayerId, out var known) ? known with { Won = known.Won + winner.Won } : winner;
            }
        }

        return [.. sums.Values.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// What each of <paramref name="racers"/> has won on business day <paramref name="day"/> at <paramref name="now"/>: the day's share gone by,
    /// weighted by its settings' shape as it began; a day ended stands as it ended (its last minute's wobble).
    /// </summary>
    public static IReadOnlyList<TaiXiuMd5TopWinner> StandingsAt(
        DateOnly day, DateTimeOffset now, IReadOnlyList<TaiXiuMd5Racer> racers, BotSettingsHistory settings, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(calendar);
        var start = calendar.StartOf(day);
        var end = calendar.StartOf(day.AddDays(1));
        if (now <= start)
        {
            return [];
        }

        var shape = settings.SettingsAt(start).Of(TaiXiuMd5Game.GameId)?.Day ?? CrowdDay.Shared;
        var share = DayShare(start, end, now, calendar.TimeZone, shape);
        var minute = (long)(((now < end ? now : end) - start) / TimeSpan.FromMinutes(1));
        return Standings(day, racers, share, minute);
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<TaiXiuMd5TopWinner> Standings(DateOnly day, IReadOnlyList<TaiXiuMd5Racer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<TaiXiuMd5TopWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / SmallestStep * SmallestStep;
            if (won > 0)
            {
                winners.Add(new TaiXiuMd5TopWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day gone by at <paramref name="now"/>, weighted by how full <paramref name="shape"/> has the table: rising fastest
    /// in the evening.
    /// </summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, IReadOnlyList<short> shape)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(shape);
        if (now <= dayStart)
        {
            return 0;
        }

        if (now >= dayEnd)
        {
            return 1;
        }

        double gone = 0;
        double whole = 0;
        for (var from = dayStart; from < dayEnd; from += Step)
        {
            var to = from + Step < dayEnd ? from + Step : dayEnd;
            var stretch = (CrowdDay.At(shape, from, zone) + CrowdDay.At(shape, to, zone)) * (to - from).TotalSeconds;
            whole += stretch;
            if (now >= to)
            {
                gone += stretch;
            }
            else if (now > from)
            {
                gone += stretch * ((now - from) / (to - from));
            }
        }

        return whole > 0 ? gone / whole : 0;
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (CrowdMix.Mix(CrowdMix.Mix(CrowdMix.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));
}
