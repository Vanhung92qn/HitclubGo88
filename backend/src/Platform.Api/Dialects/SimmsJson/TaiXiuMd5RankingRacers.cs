using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// What Tài Xỉu MD5's ranking needs for its virtual top (Phiếu B M4; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §8): the crowd's names and the bot
/// settings' versions over the week, held in memory and each business day's racers worked out once a read (<see cref="TaiXiuMd5VirtualTop"/>).
/// <list type="bullet">
/// <item>Asked, and the last read <see cref="RereadEvery"/> old, it reads what changed: the versions saved since, the cancels, and the names —
///   some 25,000 rows — only when their count or the newest id moved, or a new business day began. <see cref="RankingWarmup"/> asks every
///   minute, so a player's ask finds it read. One read at a time; the asks meanwhile wait for it.</item>
/// <item>The versions as a game host takes them (BotSettingsCache): the cancelled and the ones breaking a rule left out, so the Api never shows
///   a top the hosts refused.</item>
/// <item>🔴 A read that fails leaves what was known before it, and nothing known leaves the top without a racer: the ranking answers with its
///   real players alone, never an empty board for a fault here (the lead, 2026-12-18). The next ask <see cref="RetryAfter"/> on reads again.</item>
/// </list>
/// Reads <c>identity.player</c> (kind 3) and <c>game.bot_*</c> settings only: never money, never a round.
/// </summary>
internal sealed partial class TaiXiuMd5RankingRacers(
    NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar, ILogger<TaiXiuMd5RankingRacers> logger) : IDisposable
{
    /// <summary>How old a good read may be: a saved version holds 90 s after it is saved, and the names change only when the crowd is made.</summary>
    public static readonly TimeSpan RereadEvery = TimeSpan.FromSeconds(60);

    /// <summary>How long after a read that failed the next ask reads again (meanwhile: the real players alone).</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How far back the versions are read: all of them (a few dozen of some thirty rows). The week from Monday reaches back seven days, each day
    /// going by the version in force as it began — and that is the newest the hosts did NOT refuse, however old: a read from a nearer floor would
    /// stop at a refused version that held before it and lose the one the hosts still apply (BotSettingsCache keeps it).
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(3650);

    private readonly SemaphoreSlim _gate = new(1, 1);

    // Swapped whole: what is known (null: nothing read yet) and when the last read ran.
    private volatile State? _state;

    /// <summary>
    /// The virtual top over business days <paramref name="first"/> to <paramref name="last"/> now: best first; none while the top does not show,
    /// nothing is known of the crowd, or the last read failed.
    /// </summary>
    public async Task<IReadOnlyList<TaiXiuMd5TopWinner>> OverAsync(DateOnly first, DateOnly last, CancellationToken cancellationToken)
    {
        var known = await KnownAsync(cancellationToken).ConfigureAwait(false);
        return known?.Settings is not { } settings
            ? []
            : TaiXiuMd5VirtualTop.Over(first, last, time.GetUtcNow(), known.RacersOf, settings, calendar);
    }

    private async Task<RacersRead?> KnownAsync(CancellationToken cancellationToken)
    {
        if (_state is { } fresh && Fresh(fresh, time.GetUtcNow()))
        {
            return fresh.Read;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (_state is { } state && Fresh(state, now))
            {
                return state.Read;
            }

            var before = _state?.Read;
            try
            {
                var known = await ReadAsync(before, calendar.BusinessDayOf(now), cancellationToken).ConfigureAwait(false);
                _state = new State(known, now, Failed: false);
                return known;
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                RacersLog.NotRead(logger, fault.GetType().Name, fault.Message);
                _state = new State(before, now, Failed: true);
                return before;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    // What changed since before: before itself when nothing did, so the days' racers worked out from it stand.
    private async Task<RacersRead?> ReadAsync(RacersRead? before, DateOnly today, CancellationToken cancellationToken)
    {
        var crowd = new TaiXiuMd5CrowdStore(dataSource);
        var count = await crowd.ReadCrowdCountAsync(cancellationToken).ConfigureAwait(false);
        var sameNames = before is not null && before.Count == count && before.NamesOf == today;
        var names = sameNames ? before!.Names : await crowd.ReadCrowdNamesAsync(cancellationToken).ConfigureAwait(false);

        var read = await new BotSettingsStore(dataSource).ReadAsync(before?.NewestSeen ?? 0, Window, cancellationToken).ConfigureAwait(false);
        var sameVersions = before is not null && read.Versions.Count == 0 && !before.Versions.Any(version => read.Cancelled.Contains(version.Version));
        if (sameNames && sameVersions)
        {
            return before;
        }

        var versions = (before?.Versions ?? []).Concat(read.Versions)
            .Where(version => !read.Cancelled.Contains(version.Version) && version.Problems().Count == 0)
            .ToList();
        var newest = read.Versions.Select(version => version.Version).Append(before?.NewestSeen ?? 0).Max();
        return new RacersRead(names, count, today, versions, newest, calendar);
    }

    public void Dispose() => _gate.Dispose();

    private static bool Fresh(State state, DateTimeOffset now) => now - state.ReadAt < (state.Failed ? RetryAfter : RereadEvery);

    private sealed record State(RacersRead? Read, DateTimeOffset ReadAt, bool Failed);

    // One read: the names (as counted, on the business day read), the versions that hold (and the newest seen, one refused included), and each
    // day's racers as first asked (a day's racers never change once its settings are read).
    private sealed class RacersRead(
        IReadOnlyList<TaiXiuMd5CrowdName> names, (long Count, long NewestId) count, DateOnly namesOf, IReadOnlyList<BotSettings> versions, long newestSeen,
        BusinessCalendar calendar)
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<DateOnly, IReadOnlyList<TaiXiuMd5Racer>> _days = new();

        public IReadOnlyList<TaiXiuMd5CrowdName> Names => names;

        public (long Count, long NewestId) Count => count;

        public DateOnly NamesOf => namesOf;

        public IReadOnlyList<BotSettings> Versions => versions;

        public long NewestSeen => newestSeen;

        /// <summary>Null while no version holds: nothing to go by.</summary>
        public BotSettingsHistory? Settings { get; } = versions.Count == 0 ? null : new BotSettingsHistory(versions);

        public IReadOnlyList<TaiXiuMd5Racer> RacersOf(DateOnly day) =>
            _days.GetOrAdd(day, at => TaiXiuMd5VirtualTop.RacersOf(at, names, Settings!, calendar));
    }

    private static partial class RacersLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu MD5's ranking: the crowd or the bot settings could not be read: {Kind}: {Detail}. The ranking goes by what was read before, or shows its real players alone.")]
        public static partial void NotRead(ILogger logger, string kind, string detail);
    }
}
