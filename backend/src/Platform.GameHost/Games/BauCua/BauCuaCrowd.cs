using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua;

/// <summary>
/// Who Bầu Cua's virtual table knows of beyond this host's sockets — names, never money (docs/THIET-KE-BAU-CUA.md §4.11;
/// docs/THIET-KE-BOT-CHUNG.md §3.1): the crowd's names (kind 3) as last read, and which of them are at the table when a round
/// opens — the bot layer's split of the names between the games (<see cref="CrowdNames"/> over Crowd:Uses:&lt;gid&gt;): the names
/// for its seats, as many at any hour, and its standing guests, as many as the hour fills the room. Only while the virtual
/// table is on (<see cref="BauCuaBotOptions.Enabled"/>): off, the table is its sockets alone.
/// </summary>
internal sealed class BauCuaCrowd(BauCuaOptions options, BauCuaBotOptions bots, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private Known _known = Known.None;

    public bool Enabled => bots.Enabled;

    /// <summary>The version's gid: whose names, and whose bot settings.</summary>
    public short GameId => options.GameId;

    /// <summary>
    /// The table is on and the bot layer gives its game no name (no Crowd:Uses line for it): it shows nobody — the startup says so.
    /// </summary>
    public bool Nameless => Enabled && uses.Of(options.GameId) is null;

    /// <summary>The crowd's names as read now (BauCuaHistoryStore.ReadCrowdIdentitiesAsync). Any thread.</summary>
    public void Know(IReadOnlyList<BauCuaCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(ref _known, new Known([.. names.Select(name => name.Identity)], names.ToDictionary(name => name.Id, name => name.DisplayName)));
    }

    /// <summary>
    /// Who is at the table in <paramref name="round"/> besides the players, as it opens: the names CrowdNames gives its game's
    /// seats and its standing guests then, each in one place at a time. None while off. Any thread.
    /// </summary>
    public Task<BauCuaTableGuests> GuestsAtAsync(BauCuaRoundRecord round, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Enabled)
        {
            return Task.FromResult(BauCuaTableGuests.None);
        }

        var known = Volatile.Read(ref _known);
        return Task.FromResult(new BauCuaTableGuests(
            known.Named(CrowdNames.InUse(known.Identities, options.GameId, CrowdUseKind.Seats, round.Times.Opens, uses, calendar)),
            known.Named(CrowdNames.InUse(known.Identities, options.GameId, CrowdUseKind.Guests, round.Times.Opens, uses, calendar))));
    }

    /// <summary>The names as read last, as CrowdNames takes them, and each one's display name.</summary>
    private sealed record Known(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> Names)
    {
        public static Known None { get; } = new([], new Dictionary<long, string>());

        public IReadOnlyList<BauCuaBot> Named(IEnumerable<CrowdIdentity> identities) =>
            [.. identities.Select(identity => new BauCuaBot(identity.Id, Names[identity.Id]))];
    }
}
