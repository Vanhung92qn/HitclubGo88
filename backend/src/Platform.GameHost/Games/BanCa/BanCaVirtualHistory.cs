using Games.BanCa;
using Platform.Core.Time;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's virtual pops as the jackpot history shows them (docs/THIET-KE-BAN-CA.md §12.3; owner 2026-11-11, "xếp hạng ảo"): a room's
/// switch, seed and levels read every <see cref="RoomFor"/> (V347), the crowd's names every <see cref="NamesFor"/>, and a room's pops
/// built once a business day (<see cref="VirtualPops"/>) among the names that belong to the room (<see cref="BanCaCrowd.RoomOf"/>) —
/// the guests one meets there. Every host builds the same. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented pops appear in the jackpot history popup (<see cref="BanCaRest"/>) and nowhere else — no row, no
/// money, no notice (1008, 2036), no report. A real pop always keeps its own line.
/// </remarks>
internal sealed class BanCaVirtualHistory(BanCaSessionStore store, BanCaVersion version, TimeProvider time, BusinessCalendar calendar)
{
    /// <summary>How long the crowd's names are kept between two reads.</summary>
    public static readonly TimeSpan NamesFor = TimeSpan.FromMinutes(10);

    /// <summary>How long a room's switch, seed and levels are kept: turned off, its virtual pops go within this.</summary>
    public static readonly TimeSpan RoomFor = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly Dictionary<(RoomKind Room, BanCaPot Pot), (DateTimeOffset At, BanCaVirtualRoom? Board)> _rooms = [];
    private readonly Dictionary<(RoomKind Room, BanCaPot Pot), History> _histories = [];
    private (DateTimeOffset At, Crowd Crowd)? _crowd;

    /// <summary>A room's virtual pops up to now, newest first; none while its switch is off or for a room without a jackpot.</summary>
    public Task<IReadOnlyList<BanCaPopLine>> ShownAsync(RoomKind room, CancellationToken cancellationToken) =>
        ShownAsync(room, BanCaPot.Room, cancellationToken);

    /// <summary>
    /// The virtual pops of the room's jackpot <paramref name="pot"/> up to now, newest first (step P4d): <see cref="BanCaPot.Room"/> the room's
    /// one, a god's (Hải Thần's room 4) by its own board, its lines naming the god's cause so the history types them. None while its switch
    /// is off, or for a jackpot the room has not.
    /// </summary>
    public async Task<IReadOnlyList<BanCaPopLine>> ShownAsync(RoomKind room, BanCaPot pot, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (await RoomAsync(room, pot, now, cancellationToken).ConfigureAwait(false) is not { On: true } read)
        {
            return [];
        }

        var crowd = await CrowdAsync(now, cancellationToken).ConfigureAwait(false);
        var day = calendar.BusinessDayOf(now);
        History? history;
        lock (_gate)
        {
            _histories.TryGetValue((room, pot), out history);
        }

        if (history is null || history.Day != day || !ReferenceEquals(history.Crowd, crowd) || history.Seed != read.Seed || history.FullAt != read.FullAt
            || !history.Bets.SequenceEqual(read.Bets))
        {
            var pops = VirtualPops.Of(room, (int)pot, read.Seed, read.FullAt, read.Bets, crowd.Of(room), day, calendar.StartOf);
            BanCaPopCause? cause = pot switch
            {
                BanCaPot.Golden => BanCaPopCause.GoldenGod,
                BanCaPot.Silver => BanCaPopCause.SilverGod,
                _ => null,
            };
            history = new History(day, crowd, read.Seed, read.FullAt, read.Bets, [.. pops.Select(pop => new BanCaPopLine(pop.At, crowd.NameOf(pop.NameId), pop.Bet, pop.Amount) { Cause = cause })]);
            lock (_gate)
            {
                _histories[(room, pot)] = history;
            }
        }

        return [.. history.Lines.Where(line => line.At <= now).OrderByDescending(line => line.At)];
    }

    private async Task<BanCaVirtualRoom?> RoomAsync(RoomKind room, BanCaPot pot, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_rooms.TryGetValue((room, pot), out var kept) && now - kept.At < RoomFor)
            {
                return kept.Board;
            }
        }

        var read = pot == BanCaPot.Room
            ? await store.ReadVirtualRoomAsync(version.GameId, room, cancellationToken).ConfigureAwait(false)
            : await store.ReadVirtualRoomAsync(version.GameId, room, pot, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _rooms[(room, pot)] = (now, read);
        }

        return read;
    }

    /// <summary>The crowd's names (kind 3, none a crowd pool's, none a test account): the same names as before stay the same crowd.</summary>
    private async Task<Crowd> CrowdAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_crowd is { } kept && now - kept.At < NamesFor)
            {
                return kept.Crowd;
            }
        }

        var read = await store.ReadCrowdNamesAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (_crowd is { } kept && kept.Crowd.Same(read))
            {
                _crowd = (now, kept.Crowd);
                return kept.Crowd;
            }

            var crowd = new Crowd(read);
            _crowd = (now, crowd);
            return crowd;
        }
    }

    /// <summary>The crowd's names as read: who may pop each room's virtual jackpot (the names of its room, from when each was made).</summary>
    private sealed class Crowd(IReadOnlyList<(long Id, string DisplayName, DateTimeOffset CreatedAt)> names)
    {
        private readonly Dictionary<long, string> _names = names.ToDictionary(name => name.Id, name => name.DisplayName);

        public IReadOnlyList<VirtualPopper> Of(RoomKind room) =>
            [.. names.Where(name => BanCaCrowd.RoomOf(name.Id) == room).Select(name => new VirtualPopper(name.Id, name.CreatedAt))];

        public string NameOf(long id) => _names[id];

        public bool Same(IReadOnlyList<(long Id, string DisplayName, DateTimeOffset CreatedAt)> other) => names.SequenceEqual(other);
    }

    /// <summary>A jackpot's virtual pops for a business day, built on these names, this seed, this ceiling and these levels.</summary>
    private sealed record History(DateOnly Day, Crowd Crowd, long Seed, long? FullAt, IReadOnlyList<long> Bets, IReadOnlyList<BanCaPopLine> Lines);
}
