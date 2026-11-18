using Platform.Core.Time;

namespace Platform.GameHost.Games.Live.Chat;

/// <summary>Part of the day in Vietnam, for a lane's bot chatter to pick lines that fit the hour (the owner, 2026-11-16).</summary>
public enum DayPart
{
    /// <summary>Khuya: 0:00–5:00.</summary>
    LateNight,

    /// <summary>Sáng: 5:00–11:00.</summary>
    Morning,

    /// <summary>Trưa: 11:00–13:00.</summary>
    Noon,

    /// <summary>Chiều: 13:00–18:00.</summary>
    Afternoon,

    /// <summary>Tối: 18:00–24:00.</summary>
    Evening,
}

/// <summary>The current part of the day in Vietnam — shared by the live games' bot chatters.</summary>
public interface ILiveChatClock
{
    /// <summary>The part of the day it is now in Vietnam.</summary>
    DayPart NowPart();
}

/// <summary>
/// <inheritdoc cref="ILiveChatClock"/> Reads the hour in Asia/Ho_Chi_Minh through the ONE time zone place
/// (<see cref="BusinessCalendar.TimeZone"/>) and the injected <see cref="TimeProvider"/> — never <c>DateTime.Now</c> (CLAUDE.md §3 rule 14).
/// </summary>
internal sealed class LiveChatClock(TimeProvider time, BusinessCalendar calendar) : ILiveChatClock
{
    public DayPart NowPart()
    {
        var hour = TimeZoneInfo.ConvertTime(time.GetUtcNow(), calendar.TimeZone).Hour;
        return hour switch
        {
            >= 0 and < 5 => DayPart.LateNight,
            >= 5 and < 11 => DayPart.Morning,
            >= 11 and < 13 => DayPart.Noon,
            >= 13 and < 18 => DayPart.Afternoon,
            _ => DayPart.Evening,
        };
    }
}
