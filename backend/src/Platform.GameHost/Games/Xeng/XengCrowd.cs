using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Xeng;

namespace Platform.GameHost.Games.Xeng;

/// <summary>A round's guests at the virtual table: the seat candidates (money in the seat band) and the standing guests.</summary>
internal sealed record XengGuests(IReadOnlyList<XengCrowdName> Candidates, IReadOnlyList<XengCrowdName> Standing)
{
    public static readonly XengGuests None = new([], []);

    /// <summary>Every guest: the candidates, then the standing.</summary>
    public IReadOnlyList<XengCrowdName> All => [.. Candidates, .. Standing];
}

/// <summary>
/// Who the Xèng table knows of beyond this host's sockets, as names and a count — never money (docs/THIET-KE-XENG.md §4.12, Roulette's crowd): the crowd's names
/// (kind 3) the virtual table seats as its guests (<see cref="XengVirtualTable"/>) — the seat candidates and the standing guests <see cref="CrowdNames"/> gives the
/// game at the round's opening (Crowd:Uses:&lt;gid&gt;), a name in ONE place at a time (docs/THIET-KE-BOT-CHUNG.md §3.1) —, and the audience
/// (<see cref="BotAudience"/>), a count with nothing behind it. Both only while the virtual table is on (<see cref="XengBotOptions.Enabled"/>): off, the table is
/// its sockets alone.
/// </summary>
internal sealed class XengCrowd(XengOptions options, XengBotOptions bots, BusinessCalendar calendar, CrowdTimeline uses)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => bots.Enabled;

    /// <summary>The table is on and the bot layer gives its game no name (no Crowd:Uses line for it): it shows nobody — the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(options.GameId) is null;

    /// <summary>The crowd's names as read now (<see cref="XengHistoryStore.ReadCrowdNamesAsync"/>). Any thread.</summary>
    public void Know(IReadOnlyList<XengCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))], names.ToDictionary(name => name.PlayerId)));
    }

    /// <summary>
    /// The guests of the round that opens at <paramref name="opens"/>: the seat candidates and the standing guests CrowdNames gives the game then — already as many
    /// as the room's fullness calls for. None while off. Any thread.
    /// </summary>
    public XengGuests GuestsAt(DateTimeOffset opens)
    {
        if (!Enabled)
        {
            return XengGuests.None;
        }

        var known = Volatile.Read(ref _known);
        return new XengGuests(known.InUse(CrowdUseKind.Seats, opens, options.GameId, uses, calendar), known.InUse(CrowdUseKind.Guests, opens, options.GameId, uses, calendar));
    }

    /// <summary>The audience at <paramref name="now"/> (<see cref="BotAudience"/>, by the business day's hour); none while off. Any thread.</summary>
    public int Audience(DateTimeOffset now) => Enabled ? BotAudience.Count(options.GameId, now, calendar.TimeZone) : 0;

    // The crowd's names as read: as CrowdNames takes them, and each one's name.
    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, XengCrowdName> Names)
    {
        public static readonly Known None = new([], new Dictionary<long, XengCrowdName>());

        public IReadOnlyList<XengCrowdName> InUse(CrowdUseKind kind, DateTimeOffset at, short gameId, CrowdTimeline uses, BusinessCalendar calendar) =>
            [.. CrowdNames.InUse(Identities, gameId, kind, at, uses, calendar).Select(identity => Names[identity.Id])];
    }
}
