using Games.XiDach;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// The public tables' guests on the host that drives the game (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q23–Q28): the crowd's names as last
/// read, and the plan of a table's next opening — the names the version's seats hold now (<see cref="CrowdNames"/>, its <c>Crowd:Uses:{gid}:Seats</c>
/// line: one name at one place at a time, across every game), as many as the hour wants (<see cref="BotAudience.OfDay"/>; the game's own day,
/// and its share of betting guests, under its bot settings — docs/THIET-KE-QUAN-LY-BOT.md §3.2–3.3). Off — the option, no Crowd:Uses line for the
/// game, or the settings hiding its bots — it plans nothing, and the tables' guests leave at their next opening.
/// </summary>
/// <param name="gameId">The version's gid: its line of the crowd's split and its bot settings.</param>
internal sealed class XiDachGuests(
    XiDachRoundStore store, short gameId, XiDachBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IRandomSource random, IBotKnobs? knobs = null)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private IReadOnlyList<CrowdIdentity> _names = [];
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;

    /// <summary>Whether guests sit at the tables: the option on, the game given names, and its bots shown (its bot settings, when given).</summary>
    public bool Enabled => options.Enabled && uses.Of(gameId) is not null && (knobs?.Now(gameId)?.Visible ?? true);

    /// <summary>
    /// The option is on but the bot layer gives the game no name: no guest ever comes — the startup says so. Not before the split is known:
    /// with the bot settings in the database, the driver is made before their first read, and the names come then.
    /// </summary>
    public bool Nameless => options.Enabled && uses.IsKnown && uses.Of(gameId) is null;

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
        var settings = knobs?.Now(gameId);
        if (!Enabled)
        {
            return null;
        }

        var held = CrowdNames.InUse(Volatile.Read(ref _names), gameId, CrowdUseKind.Seats, sight.Clock, uses, calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        return XiDachGuestPlanner.Plan(
            sight, held, BotAudience.DayOf(settings, sight.Clock, calendar.TimeZone), random, settings?.BetPercent ?? XiDachGuestPlanner.BetsPercent);
    }
}
