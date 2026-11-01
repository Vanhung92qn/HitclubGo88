using System.Globalization;
using System.Text;
using Games.LoDe;
using Platform.Core.Time;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// What Lô Đề (gid 302) is played under (docs/THIET-KE-LO-DE.md §5.2, the owner's choices of 2026-10-28): the state lottery's
/// draws — the South at 16:15, the Central at 17:15, the North at 18:15, Asia/Ho_Chi_Minh —, tickets until
/// <see cref="Cutoff"/> before (the client's own "chốt sổ" label, HOP-DONG-LO-DE.md §3.3), on sale from today to seven days
/// ahead (<see cref="DaysAhead"/>: the client's calendar sells six days ahead, and its cutoff note offers the station's next
/// draw day — a week on for a station that draws once a week), the results read from two sources: every <see cref="ReadEvery"/>
/// in the <see cref="ReadingWindow"/> from a region's draw, every <see cref="ReadLaterEvery"/> after it while a draw or a station
/// of the day waits for its sheet, and
/// a draw voided and refunded <see cref="VoidAfter"/> after its time with no sheet the two agree on. Not configurable: a
/// change is the owner's decision.
/// </summary>
internal sealed record LoDeClassicOptions(
    IReadOnlyDictionary<Region, TimeOnly> DrawsAt,
    TimeSpan Cutoff,
    int DaysAhead,
    TimeSpan ReadingWindow,
    TimeSpan ReadEvery,
    TimeSpan ReadLaterEvery,
    TimeSpan VoidAfter)
{
    public const short GameId = 302;

    public static LoDeClassicOptions Production { get; } = new(
        new Dictionary<Region, TimeOnly>
        {
            [Region.South] = new(16, 15),
            [Region.Central] = new(17, 15),
            [Region.North] = new(18, 15),
        },
        TimeSpan.FromMinutes(15),
        8,
        TimeSpan.FromMinutes(45),
        // Twice a minute at most, as the User-Agent tells the sources (LoDeSheetSources.UserAgent).
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(10),
        TimeSpan.FromHours(24));

    /// <summary>When <paramref name="region"/> draws on <paramref name="day"/> (its business day's local time).</summary>
    public DateTimeOffset DrawTimeOf(Region region, DateOnly day, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        return calendar.StartOf(day) + DrawsAt[region].ToTimeSpan();
    }

    /// <summary>The region in its <see cref="ReadingWindow"/> at <paramref name="now"/>, if any: the windows do not overlap.</summary>
    public Region? DrawingAt(DateTimeOffset now, DateOnly day, BusinessCalendar calendar)
    {
        foreach (var region in DrawsAt.Keys)
        {
            var drawsAt = DrawTimeOf(region, day, calendar);
            if (now >= drawsAt && now < drawsAt + ReadingWindow)
            {
                return region;
            }
        }

        return null;
    }

    /// <summary>The draw's key: its day, "yyyyMMdd" (V130: a 302 draw's draw_key).</summary>
    public static string KeyOf(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>The draw of <paramref name="station"/>'s <paramref name="day"/>, opened at <paramref name="opensAt"/>: on sale until its cutoff, settled not before its time.</summary>
    public LoDeDrawPlan PlanOf(LoDeStation station, DateOnly day, DateTimeOffset opensAt, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(station);
        var drawsAt = DrawTimeOf(station.Region, day, calendar);
        return new LoDeDrawPlan(station.Code, KeyOf(day), day, station.Region, opensAt, drawsAt - Cutoff, drawsAt);
    }
}

/// <summary>Where a 302 result was read: the main source and the checking one (game.lode_sheet_fetch.source).</summary>
internal enum LoDeResultSource : short
{
    Xskt = 1,
    MinhNgoc = 2,
}

/// <summary>What the two sources say of one station's day.</summary>
internal enum AgreementKind
{
    /// <summary>Not both show it whole yet: a station still being drawn, a source behind, a name not found.</summary>
    Waiting,

    /// <summary>Both show it whole and the same, number for number.</summary>
    Agreed,

    /// <summary>Both show it whole, and some number differs: never settled on (CLAUDE.md rule 16), said.</summary>
    Differ,
}

internal readonly record struct SheetAgreement(AgreementKind Kind, PrizeSheet? Sheet)
{
    /// <summary>
    /// What <paramref name="xskt"/> and <paramref name="minhNgoc"/> say of <paramref name="station"/>'s <paramref name="day"/>:
    /// agreed only when both show it whole and equal, each found under the name that source gives it (normalized: Unicode
    /// form C, spaces collapsed, case ignored).
    /// </summary>
    public static SheetAgreement Of(LoDeStation station, DateOnly day, SourceReading xskt, SourceReading minhNgoc)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(xskt);
        ArgumentNullException.ThrowIfNull(minhNgoc);
        var main = Find(xskt, day, NameOf(station, LoDeResultSource.Xskt));
        var check = Find(minhNgoc, day, NameOf(station, LoDeResultSource.MinhNgoc));
        if (main is null || check is null)
        {
            return new SheetAgreement(AgreementKind.Waiting, null);
        }

        return main.Equals(check) ? new SheetAgreement(AgreementKind.Agreed, main) : new SheetAgreement(AgreementKind.Differ, null);
    }

    /// <summary>The name <paramref name="source"/> gives <paramref name="station"/>: its own for the North, which it names no province of.</summary>
    public static string NameOf(LoDeStation station, LoDeResultSource source)
    {
        ArgumentNullException.ThrowIfNull(station);
        return (source, station.Region) switch
        {
            (LoDeResultSource.Xskt, Region.North) => XsktSheetReader.NorthStation,
            (LoDeResultSource.Xskt, _) => station.XsktName,
            (LoDeResultSource.MinhNgoc, Region.North) => MinhNgocSheetReader.NorthStation,
            (LoDeResultSource.MinhNgoc, _) => station.MinhNgocName,
            _ => throw new ArgumentOutOfRangeException(nameof(source), source, "No such source."),
        };
    }

    /// <summary>A station's name as the sources are compared on it.</summary>
    public static string Normalized(string name) =>
        string.Join(' ', name.Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static PrizeSheet? Find(SourceReading reading, DateOnly day, string name)
    {
        var wanted = Normalized(name);
        var found = reading.Sheets.Where(sheet => sheet.Day == day && Normalized(sheet.Station) == wanted).ToList();
        // Two whole sheets under one name of one day: the page is not what it seems; nothing is taken from it.
        return found.Count == 1 ? found[0].Sheet : null;
    }
}
