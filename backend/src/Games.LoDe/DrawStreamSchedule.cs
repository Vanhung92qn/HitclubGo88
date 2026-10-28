using System.Globalization;
using Platform.Core.Time;

namespace Games.LoDe;

/// <summary>One draw of a stream: its business day, its number within that day (from 1), and when it closes.</summary>
public readonly record struct StreamDraw(DateOnly Day, int Sequence, DateTimeOffset ClosesAt)
{
    /// <summary>"yyyyMMdd-NNNN": the client's draw id (<c>current</c>, <c>next</c>; <c>times</c> is the same without the dash).</summary>
    public string Key => DrawStreamSchedule.KeyOf(Day, Sequence);
}

/// <summary>
/// A stream of Lô Đề Nhanh draws (gid 303), one every <see cref="PeriodSeconds"/>: the stream's id in the client's game list
/// is that number — the client counts its id down as seconds (LDSTTimer.ts:77) — and the owner chose 60, 180 and 300 on
/// 2026-10-28. Draw k of business day D (Asia/Ho_Chi_Minh, through <see cref="BusinessCalendar"/>: CLAUDE.md rule 14)
/// closes at D's start + k × period, so a stream of one minute has 1,440 draws a day, the last closing at the next
/// midnight. A ticket bought while draw k is open is for draw k. Times are arguments: the rules read no clock.
/// </summary>
public sealed class DrawStreamSchedule
{
    public DrawStreamSchedule(int periodSeconds)
    {
        if (periodSeconds <= 0 || 86_400 % periodSeconds != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(periodSeconds), periodSeconds, "A stream's period divides a day.");
        }

        PeriodSeconds = periodSeconds;
    }

    public int PeriodSeconds { get; }

    public TimeSpan Period => TimeSpan.FromSeconds(PeriodSeconds);

    /// <summary>
    /// The draw open at <paramref name="instant"/>: the first of its business day that closes after it — at the very
    /// instant a draw closes, the next one is open.
    /// </summary>
    public StreamDraw OpenAt(BusinessCalendar calendar, DateTimeOffset instant)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var day = calendar.BusinessDayOf(instant);
        var elapsed = instant - calendar.StartOf(day);
        return Draw(calendar, day, (int)(elapsed.Ticks / Period.Ticks) + 1);
    }

    /// <summary>Draw <paramref name="sequence"/> of <paramref name="day"/>.</summary>
    public StreamDraw Draw(BusinessCalendar calendar, DateOnly day, int sequence)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var start = calendar.StartOf(day);
        var length = calendar.StartOf(day.AddDays(1)) - start;
        if (length.Ticks % Period.Ticks != 0)
        {
            // A day that is not whole periods: a time zone with summer time. Asia/Ho_Chi_Minh has none; refuse to guess.
            throw new InvalidOperationException($"{day} lasts {length}, not a whole number of {PeriodSeconds}-second draws.");
        }

        var draws = (int)(length.Ticks / Period.Ticks);
        if (sequence < 1 || sequence > draws)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, $"{day} has draws 1 to {draws}.");
        }

        return new StreamDraw(day, sequence, start + (Period * sequence));
    }

    /// <summary>The draw after <paramref name="draw"/>: the next day's first after a day's last.</summary>
    public StreamDraw Next(BusinessCalendar calendar, StreamDraw draw) => OpenAt(calendar, draw.ClosesAt);

    /// <summary>The draw before <paramref name="draw"/>: the previous day's last before a day's first.</summary>
    public StreamDraw Previous(BusinessCalendar calendar, StreamDraw draw) => OpenAt(calendar, draw.ClosesAt - Period - Period);

    public static string KeyOf(DateOnly day, int sequence) =>
        day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-" + sequence.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>Reads a draw id as the client sends it (<c>times</c> of an order): "yyyyMMdd-NNNN", nothing else.</summary>
    public static bool TryParseKey(string? key, out DateOnly day, out int sequence)
    {
        day = default;
        sequence = 0;
        return key is { Length: 13 }
            && key[8] == '-'
            && DateOnly.TryParseExact(key.AsSpan(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)
            && int.TryParse(key.AsSpan(9), NumberStyles.None, CultureInfo.InvariantCulture, out sequence)
            && sequence >= 1;
    }
}
