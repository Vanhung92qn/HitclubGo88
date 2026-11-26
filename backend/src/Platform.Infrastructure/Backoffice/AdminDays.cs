using Platform.Core.Time;
using Platform.Infrastructure.Ledger.Compaction;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// The business days an admin page that reads raw rows answers (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12 step 11): none before the oldest
/// day the nightly compaction leaves whole — <see cref="LedgerCompactor.DetailDays"/> before today, for it takes what ended before the
/// start of that day — so <see cref="MostDays"/> of them at the most, today counted. A span that reached further read days the
/// compaction emptied, and showed zeros. Today is the business calendar's at the clock's now. The pages that read the daily statistics
/// (Sicbo's and Trên Dưới's periods, the mini slots' watch, the Slot section's statistics) keep their own reach.
/// </summary>
public static class AdminDays
{
    /// <summary>The most days such a page answers: the oldest whole day to today, both counted.</summary>
    public const int MostDays = LedgerCompactor.DetailDays + 1;

    /// <summary>Today, as the business calendar has it now.</summary>
    public static DateOnly Today(BusinessCalendar calendar, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(time);
        return calendar.BusinessDayOf(time.GetUtcNow());
    }

    /// <summary>The oldest business day whose rounds the compaction leaves whole: <see cref="LedgerCompactor.DetailDays"/> before today.</summary>
    public static DateOnly OldestWhole(DateOnly today) => today.AddDays(-LedgerCompactor.DetailDays);

    /// <summary>Whether such a page answers [<paramref name="from"/>, <paramref name="to"/>]: in order, from the oldest whole day on, at most <see cref="MostDays"/>.</summary>
    public static bool Answers(DateOnly from, DateOnly to, DateOnly today) =>
        from <= to && from >= OldestWhole(today) && to.DayNumber - from.DayNumber < MostDays;
}
