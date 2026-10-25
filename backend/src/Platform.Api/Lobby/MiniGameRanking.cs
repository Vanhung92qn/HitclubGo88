using System.Runtime.ExceptionServices;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Api.Lobby;

/// <summary>
/// The minigames' daily rankings (fetch-mini-game-ranking, docs/THIET-KE-P5.md §4.11), as each api process serves them:
/// read at most once every <see cref="Freshness"/> of a business day, by one read at a time whose answer every request
/// arriving meanwhile waits for. A read that fails serves the last ranking of the same business day; none — the day just
/// began, or the api did — and the request fails.
/// </summary>
/// <remarks>
/// <para>
/// Review P5.6, N-4. A read that failed is remembered for <see cref="FailureMemory"/>: the requests that waited behind it,
/// and those of the next seconds, are answered as it was — each used to start a read of its own, one after the other,
/// while its client sat under an overlay that has no deadline (GameHTTPNetwork.ts:159-207). The read runs under a
/// deadline of its own (<see cref="ReadBudget"/>), not under the request of whoever asked first.
/// </para>
/// <para>
/// And the read does not grow with the day. Each player's net winnings of the business day are kept here, and a read adds
/// the rounds settled since the last one: those of a session number above the last one added. Rounds end in the order of
/// their session numbers — a game has one live round at a time (uq_round_live, V006), and an ended round stays ended
/// (game.round's transition trigger). At most <see cref="RoundsPerRead"/> rounds a query: a day this process is behind on
/// — it just started — is caught up in bounded steps, and a step read is kept when a later one fails.
/// </para>
/// <para>
/// A player's display name is the one its last round read was joined with (T13: never copied to a table). Nothing renames
/// a player today; once something does (P8), a ranked player who then plays no further round keeps its old name here
/// until the business day ends.
/// </para>
/// </remarks>
public sealed partial class MiniGameRanking(ITaiXiuRanking taiXiu, BusinessCalendar calendar, TimeProvider time, ILogger<MiniGameRanking> logger)
{
    /// <summary>What the client sends for Tài Xỉu, URL-decoded (TaiXiuBetRankView.ts:39).</summary>
    public const string TaiXiuName = "Tài Xỉu";

    /// <summary>Players the client's popup shows (TaiXiuBetRankView.ts, docs/HOP-DONG-TAI-XIU.md §5).</summary>
    public const int Count = 10;

    /// <summary>
    /// Rounds one query adds to the day's winnings: under two hours of them, where a read a minute adds one or two. The
    /// whole day in one query is what a process that just started would otherwise run under <see cref="ReadBudget"/>.
    /// </summary>
    public const int RoundsPerRead = 100;

    /// <summary>
    /// How long a ranking is served before it is read again: the day's top is a race (owner, 2026-10-13), a popup opened again
    /// shows it within seconds. A read adds only the rounds settled since the last one.
    /// </summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a read that failed is remembered: within it no request reads again. Long enough for the requests that
    /// waited behind the read and for those a player sends by tapping again; short enough that a database back from a blip
    /// is asked again within seconds.
    /// </summary>
    public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The time one read may take, whoever asked first: what the game hosts give a query (DatabaseWork.DatabaseBudget).
    /// Past it the read fails as a database that did not answer does — the role's statement timeout alone is 30 s.
    /// </summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();

    // Under _gate.
    private Ranking? _last;
    private Failure? _failed;
    private Reading? _reading;

    // The read's own: there is one at a time, and the next starts only once _reading was cleared under _gate.
    private DayWinnings? _winnings;

    /// <summary>The ranking of <paramref name="gameName"/> today; empty for a minigame that has none yet.</summary>
    public async Task<IReadOnlyList<RankedPlayer>> TopAsync(string gameName, CancellationToken cancellationToken)
    {
        if (gameName != TaiXiuName)
        {
            return [];
        }

        while (true)
        {
            Reading reading;
            DateOnly day;
            lock (_gate)
            {
                var now = time.GetUtcNow();
                day = calendar.BusinessDayOf(now);
                var last = _last is { } read && read.Day == day ? read : null;
                if (last is not null && now - last.ReadAt < Freshness)
                {
                    return last.Top;
                }

                if (_failed is { } failed && failed.Day == day && now - failed.At < FailureMemory)
                {
                    // The read that failed a moment ago answers this request too: the day's last ranking, or its failure.
                    if (last is null)
                    {
                        failed.Error.Throw();
                    }

                    return last.Top;
                }

                // On the pool: nothing of the read runs under the lock, and none of it under this caller's request.
                reading = _reading ??= new Reading(day, Task.Run(() => ReadAsync(day, now), CancellationToken.None));
            }

            // This caller may give up — its client went away; the read goes on for the others.
            var answer = await reading.Answer.WaitAsync(cancellationToken);
            if (reading.Day != day)
            {
                // The read in flight was begun for the day before — midnight passed meanwhile: its answer is yesterday's
                // ranking, not this caller's (review P5.6 round 2, NR-6). It has ended, as reads do one at a time: the
                // caller asks again, for its own day.
                continue;
            }

            answer.Error?.Throw();
            return answer.Top;
        }
    }

    /// <summary>
    /// The one read in flight: the rounds settled since the last read are added to the day's winnings, whose top is the
    /// ranking. A failure is remembered, and answered with the day's last ranking when there is one. It never throws: a
    /// read every request gave up on has nobody left to tell.
    /// </summary>
    private async Task<Answer> ReadAsync(DateOnly day, DateTimeOffset now)
    {
        try
        {
            if (_winnings is not { } winnings || winnings.Day != day)
            {
                _winnings = winnings = new DayWinnings(day);
            }

            using var deadline = new CancellationTokenSource(ReadBudget, time);
            try
            {
                RankingDelta added;
                do
                {
                    added = await taiXiu.ReadNetWinningsAsync(
                        calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), winnings.LastSid, RoundsPerRead, deadline.Token);
                    winnings.Add(added);
                }
                while (added.Rounds == RoundsPerRead);
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"The ranking was not read within {ReadBudget.TotalSeconds:0} s.");
            }

            var top = winnings.Top(Count);
            lock (_gate)
            {
                _last = new Ranking(day, now, top);
                _reading = null;
            }

            return new Answer(top, null);
        }
        catch (Exception ex)
        {
            var error = ExceptionDispatchInfo.Capture(ex);
            Ranking? stale;
            lock (_gate)
            {
                _failed = new Failure(day, time.GetUtcNow(), error);
                _reading = null;
                stale = _last is { } last && last.Day == day ? last : null;
            }

            if (stale is null)
            {
                return new Answer([], error);
            }

            Log.ServedStale(logger, ex, now - stale.ReadAt);
            return new Answer(stale.Top, null);
        }
    }

    /// <summary>What a read answers its requests with: a ranking, or the failure that left it none to serve.</summary>
    private readonly record struct Answer(IReadOnlyList<RankedPlayer> Top, ExceptionDispatchInfo? Error);

    private sealed record Ranking(DateOnly Day, DateTimeOffset ReadAt, IReadOnlyList<RankedPlayer> Top);

    /// <summary>The read in flight, and the business day it was begun for.</summary>
    private sealed record Reading(DateOnly Day, Task<Answer> Answer);

    private sealed record Failure(DateOnly Day, DateTimeOffset At, ExceptionDispatchInfo Error);

    /// <summary>One business day's net winnings by player, as the rounds read so far add up to.</summary>
    private sealed class DayWinnings(DateOnly day)
    {
        private readonly Dictionary<long, (string DisplayName, long Net)> _byPlayer = [];

        public DateOnly Day { get; } = day;

        /// <summary>The highest session number added: the next read starts above it.</summary>
        public long LastSid { get; private set; }

        public void Add(RankingDelta added)
        {
            foreach (var player in added.Players)
            {
                var net = _byPlayer.TryGetValue(player.PlayerId, out var known) ? known.Net + player.Net : player.Net;
                _byPlayer[player.PlayerId] = (player.DisplayName, net);
            }

            LastSid = added.LastSid;
        }

        /// <summary>
        /// Those who won, best first; level players by the older one first, so that two processes rank the same rounds the
        /// same. A ranking with a negative number would show "-5.000" for a player who lost (docs/THIET-KE-P5.md §4.11).
        /// </summary>
        public IReadOnlyList<RankedPlayer> Top(int count) =>
            [.. _byPlayer
                .Where(player => player.Value.Net > 0)
                .OrderByDescending(player => player.Value.Net)
                .ThenBy(player => player.Key)
                .Take(count)
                .Select(player => new RankedPlayer(player.Value.DisplayName, player.Value.Net))];
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The minigame ranking could not be read; serving the one read {Age} ago")]
        public static partial void ServedStale(ILogger logger, Exception exception, TimeSpan age);
    }
}
