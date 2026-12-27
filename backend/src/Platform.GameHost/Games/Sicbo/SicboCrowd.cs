using Games.Sicbo;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Sicbo;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>A round's guests at the virtual table: the seat candidates (money in the seat band) and the standing guests.</summary>
internal sealed record SicboGuests(IReadOnlyList<SicboBot> Candidates, IReadOnlyList<SicboBot> Standing)
{
    public static readonly SicboGuests None = new([], []);

    /// <summary>Every guest: the candidates, then the standing.</summary>
    public IReadOnlyList<SicboBot> All => [.. Candidates, .. Standing];
}

/// <summary>
/// Who the Sicbo table knows of beyond this host's sockets, as names and a count — never money (owner, 2026-10-13: every
/// Sicbo bot is display-only, "Ảo toàn bộ"): the names the virtual table seats as its guests (<see cref="SicboVirtualTable"/>);
/// and the audience (<see cref="BotAudience"/>), a count with nothing behind it — no money, no bet, no seat. Both only while
/// the virtual table is on (<see cref="SicboBotOptions.Enabled"/>): off, the table is its sockets alone.
/// <para>
/// With <c>Crowd:Uses:&lt;gid&gt;</c> naming Sicbo's seats or guests (<see cref="TakesNames"/>; docs/THIET-KE-BOT-CHUNG.md §3.1, seat
/// source (b); owner, 2026-10-16: wallet bots for card games only), the guests are crowd names (kind 3) — the seat candidates
/// and the standing guests <see cref="CrowdNames"/> gives Sicbo at the round's opening, a name in ONE place at a time.
/// Without, the bots' roster (kind 2) in sessions (<see cref="SicboVirtualPlan.Guests"/>), as before the names were split.
/// </para>
/// </summary>
internal sealed class SicboCrowd(short gameId, SicboBotOptions bots, BusinessCalendar calendar, CrowdTimeline uses, IBotKnobs? knobs = null)
{
    /// <summary>The version whose names and bot settings these are (<see cref="SicboVariants"/>).</summary>
    public short GameId { get; } = SicboVariants.Find(gameId) is not null
        ? gameId
        : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "No version of Sicbo has this game id.");

    /// <summary>How often the roster — the bots, or the crowd's names — is read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private IReadOnlyList<SicboBot> _roster = [];
    private Names _names = Names.None;

    public bool Enabled => bots.Enabled;

    /// <summary>Whether the guests are the crowd names CrowdNames gives Sicbo (its seats or its guests in Crowd:Uses), not the bots' roster.</summary>
    public bool TakesNames => uses.Of(GameId) is { } use && (use.Seats.Size > 0 || use.Guests.Size > 0);

    /// <summary>The bots as read last: kind 2 players with a live login (SicboRoundStore.ReadBotsAsync), by id. Any thread.</summary>
    public IReadOnlyList<SicboBot> Roster => Enabled ? Volatile.Read(ref _roster) : [];

    /// <summary>The bots as read now. Any thread.</summary>
    public void Know(IReadOnlyList<SicboBot> roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        Volatile.Write(ref _roster, roster);
    }

    /// <summary>The crowd's names as read now (SicboRoundStore.ReadCrowdNamesAsync: no test account, no game's pool). Any thread.</summary>
    public void KnowNames(IReadOnlyList<SicboCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Volatile.Write(
            ref _names,
            new Names([.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))], names.ToDictionary(name => name.PlayerId, name => name.DisplayName)));
    }

    /// <summary>
    /// The guests of round <paramref name="roundId"/>, which opens at <paramref name="opens"/>, the table
    /// <paramref name="fullness"/> full: with names (<see cref="TakesNames"/>), the seat candidates and the standing guests
    /// CrowdNames gives Sicbo then — already as many as the room's fullness calls for; otherwise the roster's bots at the table
    /// that round, all of them standing until the richest sit. None while off. Any thread.
    /// </summary>
    public SicboGuests GuestsAt(long roundId, DateTimeOffset opens, double fullness)
    {
        if (!Enabled)
        {
            return SicboGuests.None;
        }

        if (!TakesNames)
        {
            return new SicboGuests([], SicboVirtualPlan.Guests(roundId, Roster, fullness));
        }

        var names = Volatile.Read(ref _names);
        return new SicboGuests(names.InUse(GameId, CrowdUseKind.Seats, opens, uses, calendar), names.InUse(GameId, CrowdUseKind.Guests, opens, uses, calendar));
    }

    /// <summary>
    /// The audience at <paramref name="now"/> (<see cref="BotAudience"/>, by the business day's hour — the game's own day and peak under its
    /// bot settings, none while it shows no bot); none while off. Any thread.
    /// </summary>
    public int Audience(DateTimeOffset now) =>
        Enabled ? BotAudience.Count(GameId, now, calendar.TimeZone, Knobs) : 0;

    /// <summary>
    /// How full the table is for a round that opens at <paramref name="opens"/>: its audience over its peak — the bot settings' peak, or the
    /// seed's (the live table's 1,000, <see cref="SicboLiveShape.PeakAudience"/>) — never under <paramref name="least"/>;
    /// <paramref name="least"/> for a game without a peak. Any thread.
    /// </summary>
    public double FullnessAt(DateTimeOffset opens, double least)
    {
        var knobs = Knobs;
        var peak = BotAudience.PeakOf(GameId, knobs);
        var audience = Enabled ? BotAudience.Count(GameId, opens, calendar.TimeZone, knobs) : 0;
        return peak > 0 ? Math.Max(least, (double)audience / peak) : least;
    }

    /// <summary>The share of the seated guests that bet a round, in per cent: the bot settings', or the live table's (<see cref="SicboLiveShape.SeatBetChance"/>).</summary>
    public int BetPercent => Knobs?.BetPercent ?? SicboLiveShape.SeatBetChance;

    /// <summary>
    /// Whether the virtual table shows anybody in a round that opens now — its guests, its crowd's chips: on, and the game's bots shown by
    /// its bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3), when given. Any thread.
    /// </summary>
    public bool Shows => Enabled && (Knobs?.Visible ?? true);

    // The game's bot settings now; null without them (the configuration's: every test). Read at each use.
    private BotGameSettings? Knobs => knobs?.Now(GameId);

    // The crowd's names as read: as CrowdNames takes them, and their display names.
    private sealed record Names(IReadOnlyList<CrowdIdentity> Identities, IReadOnlyDictionary<long, string> DisplayNames)
    {
        public static readonly Names None = new([], new Dictionary<long, string>());

        public IReadOnlyList<SicboBot> InUse(short gameId, CrowdUseKind kind, DateTimeOffset at, CrowdTimeline uses, BusinessCalendar calendar) =>
            [.. CrowdNames.InUse(Identities, gameId, kind, at, uses, calendar).Select(identity => new SicboBot(identity.Id, DisplayNames[identity.Id]))];
    }
}
