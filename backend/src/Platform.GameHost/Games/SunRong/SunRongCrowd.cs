using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.SunRong;

namespace Platform.GameHost.Games.SunRong;

/// <summary>
/// Who Sun Rồng's virtual table knows of beyond this host's sockets, names and never money (docs/THIET-KE-BOT-CHUNG.md §2.1): the crowd's names (kind 3) as
/// last read, and which of them are at the table when a round opens. The table has no seats, as Aviator's: <see cref="CrowdUseKind.Seats"/> gives the
/// regulars, as many at any hour, and <see cref="CrowdUseKind.Guests"/> as many more as the hour fills the room.
/// </summary>
internal sealed class SunRongCrowd(SunRongBotOptions bots, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => bots.Enabled;

    /// <summary>The table is on and the bot layer gives the game no name: it shows nobody, and the startup says so.</summary>
    public bool Nameless => Enabled && uses.Of(SunRongGame.GameId) is null;

    /// <summary>Whether a name was ever known: until then every round asks for them again.</summary>
    public bool KnowsAny => Volatile.Read(ref _known).Identities.Count > 0;

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<SunRongCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>Who is at the table in a round that opens at <paramref name="opens"/>, each in one place at a time. None while off. Any thread.</summary>
    public IReadOnlyList<SunRongBot> GuestsAt(DateTimeOffset opens)
    {
        if (!Enabled)
        {
            return [];
        }

        var known = Volatile.Read(ref _known);
        return
        [
            .. known.Named(CrowdNames.InUse(known.Identities, SunRongGame.GameId, CrowdUseKind.Seats, opens, uses, calendar)),
            .. known.Named(CrowdNames.InUse(known.Identities, SunRongGame.GameId, CrowdUseKind.Guests, opens, uses, calendar)),
        ];
    }

    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());

        public IEnumerable<SunRongBot> Named(IEnumerable<CrowdIdentity> identities) =>
            identities.Select(identity => new SunRongBot(identity.Id, Names[identity.Id]));
    }
}
