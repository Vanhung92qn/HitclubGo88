namespace Platform.Core.Time;

/// <summary>
/// Maps instants to business days.
/// </summary>
/// <remarks>
/// Instants are always stored in UTC, but a "business day" is a business concept: daily limits and
/// daily reports reset at 00:00 in the business time zone. Treating UTC midnight as the cut-off would
/// silently move every daily reset to 07:00 in Vietnam. All day arithmetic must go through this class.
/// </remarks>
public sealed class BusinessCalendar
{
    /// <summary>IANA id of the business time zone agreed with the owner (00:00 Vietnam time).</summary>
    public const string DefaultTimeZoneId = "Asia/Ho_Chi_Minh";

    private BusinessCalendar(TimeZoneInfo timeZone) => TimeZone = timeZone;

    public TimeZoneInfo TimeZone { get; }

    /// <summary>
    /// Resolves the business time zone by IANA id.
    /// Throws when the host has no data for it: running with a wrong business day is worse than not running.
    /// </summary>
    public static BusinessCalendar FromTimeZoneId(string timeZoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);

        try
        {
            return new BusinessCalendar(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId));
        }
        catch (TimeZoneNotFoundException ex)
        {
            throw new InvalidOperationException(
                $"Time zone '{timeZoneId}' is not available on this host; refusing to run with a wrong business day.",
                ex);
        }
        catch (InvalidTimeZoneException ex)
        {
            throw new InvalidOperationException(
                $"Time zone data for '{timeZoneId}' is corrupt; refusing to run with a wrong business day.",
                ex);
        }
    }

    /// <summary>
    /// <paramref name="instant"/> as the clock of the business calendar's zone reads it (its offset that zone's): what a player is told of a
    /// time — a ban's until — goes through here, never through a zone of its own (CLAUDE.md rule 14).
    /// </summary>
    public DateTimeOffset LocalTimeOf(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, TimeZone);

    /// <summary>The business day that contains <paramref name="instant"/>.</summary>
    public DateOnly BusinessDayOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZone).DateTime);

    /// <summary>The instant <paramref name="day"/> begins — 00:00 in the business time zone — in UTC.</summary>
    public DateTimeOffset StartOf(DateOnly day) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), TimeZone), TimeSpan.Zero);

    /// <summary>
    /// The first business day of the business week that holds <paramref name="day"/>: its Monday. A business week runs from a Monday's
    /// 00:00 to the next Monday's 00:00 in the business time zone (the portal lead, 2026-12-14): its bounds are <see cref="StartOf"/>
    /// this day and of the day seven days later, so a week turns when a business day does, at 00:00 in Vietnam.
    /// </summary>
    public static DateOnly WeekStartOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
}
