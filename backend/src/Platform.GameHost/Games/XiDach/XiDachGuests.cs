using Games.XiDach;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// The public tables' guests on the host that drives the game (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q23–Q28): the crowd's names as last
/// read, and the plan of a table's next opening — the names game 422's seats hold now (<see cref="CrowdNames"/>, its <c>Crowd:Uses:422:Seats</c>
/// line: one name at one place at a time, across every game), as many as the hour wants (<see cref="BotAudience.OfDay"/>). Off — the option,
/// or no Crowd:Uses line for the game — it plans nothing, and the tables' guests leave at their next opening.
/// </summary>
internal sealed class XiDachGuests(XiDachRoundStore store, XiDachBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IRandomSource random)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private IReadOnlyList<CrowdIdentity> _names = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    /// <summary>Whether guests sit at the tables: the option on and the game given names.</summary>
    public bool Enabled => options.Enabled && uses.Of(XiDachHosting.GameId) is not null;

    /// <summary>The option is on but the bot layer gives the game no name: no guest ever comes — the startup says so.</summary>
    public bool Nameless => options.Enabled && uses.Of(XiDachHosting.GameId) is null;

    /// <summary>The crowd's names read again when <see cref="RosterEvery"/> has passed since the last read (the driver's tidy step).</summary>
    public async Task RefreshAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!Enabled || now - _readAt < RosterEvery)
        {
            return;
        }

        var names = await store.ReadCrowdNamesAsync(cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _names, [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))]);
        _readAt = now;
    }

    /// <summary>The plan of the opening that sees <paramref name="sight"/> — asked by the store under the table's lock, quick and with no I/O. Null while off.</summary>
    public XiDachGuestPlan? Plan(XiDachGuestSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        if (!Enabled)
        {
            return null;
        }

        var held = CrowdNames.InUse(Volatile.Read(ref _names), XiDachHosting.GameId, CrowdUseKind.Seats, sight.Clock, uses, calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        return XiDachGuestPlanner.Plan(sight, held, BotAudience.OfDay(sight.Clock, calendar.TimeZone), random);
    }
}
