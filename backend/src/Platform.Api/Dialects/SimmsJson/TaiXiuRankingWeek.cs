using System.Runtime.ExceptionServices;
using Platform.Core.Time;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.Api.Dialects.SimmsJson;

/// <summary>
/// One Tài Xỉu's net winnings over the business week so far, day by day, held in memory: what its ranking's "Tổng thắng" ranks
/// (docs/cong/go88/HOP-DONG-TAI-XIU.md §6). A week is some 10,000 rounds; asked of the database whole, the popup waited seconds at every tap.
/// <list type="bullet">
/// <item>A read adds the rounds settled since the last one — those above the last session number added: rounds end in the order of their session
///   numbers (MiniGameRanking, whose way this is) —, today's first. A day gone by is read no more once a read has run <see cref="CloseAfter"/>
///   past its end; the week is its days summed.</item>
/// <item>One read at a time, under a deadline of its own, never under whoever asked; what it has added stays when it fails later on. An ask
///   that has a board already waits <see cref="Patience"/> for the read at the most, then shows that board.</item>
/// <item>A read that fails is remembered for <see cref="FailureMemory"/> and shows the last board of the same day; without one the ask fails.</item>
/// <item><see cref="RankingWarmup"/> reads at the start and every minute after, so an ask finds a round or two to add, the first one too.</item>
/// </list>
/// A player's name is the one its last round read was joined with. Reads only, never money.
/// </summary>
internal sealed partial class TaiXiuRankingWeek(ITaiXiuRanking rounds, BusinessCalendar calendar, TimeProvider time, ILogger<TaiXiuRankingWeek> logger)
{
    /// <summary>Rounds one read adds: a week, read when the process starts, is some ten reads.</summary>
    public const int RoundsPerRead = 1_000;

    /// <summary>How long after its end a day is still read: what settled in its last seconds has committed by then.</summary>
    public static readonly TimeSpan CloseAfter = TimeSpan.FromMinutes(5);

    /// <summary>How long an ask waits for the read under way when it has a board to show.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    /// <summary>How long a read that failed is remembered: within it no ask reads again.</summary>
    public static readonly TimeSpan FailureMemory = TimeSpan.FromSeconds(5);

    /// <summary>What one read may take, whoever asked first.</summary>
    public static readonly TimeSpan ReadBudget = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();

    // Under _gate.
    private Board? _last;
    private Failure? _failed;
    private Reading? _reading;

    // The read's own: one runs at a time, and the next starts only once _reading was cleared under _gate.
    private readonly Dictionary<DateOnly, DayNets> _days = [];

    /// <summary>Each player's net of the business day now, or of its week from Monday (<paramref name="week"/>): losers too, by player id.</summary>
    public async Task<IReadOnlyDictionary<long, PlayerNet>> NetsAsync(bool week, CancellationToken cancellationToken)
    {
        while (true)
        {
            Reading reading;
            Board? last;
            lock (_gate)
            {
                var now = time.GetUtcNow();
                var today = calendar.BusinessDayOf(now);
                last = _last is { } board && board.Today == today ? board : null;
                if (_failed is { } failed && failed.Today == today && now - failed.At < FailureMemory)
                {
                    if (last is null)
                    {
                        failed.Error.Throw();
                    }

                    return last.Of(week);
                }

                // On the pool: nothing of the read runs under the lock, and none of it under this ask.
                reading = _reading ??= new Reading(today, Task.Run(() => ReadAsync(today, now), CancellationToken.None));
                if (reading.Today != today)
                {
                    last = null; // Midnight passed while it ran: its board is yesterday's. Wait for it, then ask for today's.
                }
            }

            if (last is not null
                && await Task.WhenAny(reading.Answer, Task.Delay(Patience, cancellationToken)).ConfigureAwait(false) != reading.Answer)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return last.Of(week);
            }

            var answer = await reading.Answer.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (reading.Today != calendar.BusinessDayOf(time.GetUtcNow()))
            {
                continue;
            }

            answer.Error?.Throw();
            return answer.Board!.Of(week);
        }
    }

    // The one read in flight. It never throws: a read every ask gave up on has nobody left to tell.
    private async Task<Answer> ReadAsync(DateOnly today, DateTimeOffset now)
    {
        try
        {
            var monday = BusinessCalendar.WeekStartOf(today);
            foreach (var gone in _days.Keys.Where(day => day < monday).ToList())
            {
                _days.Remove(gone);
            }

            using var deadline = new CancellationTokenSource(ReadBudget, time);
            var added = false;
            try
            {
                for (var day = today; day >= monday; day = day.AddDays(-1))
                {
                    if (!_days.TryGetValue(day, out var nets))
                    {
                        _days[day] = nets = new DayNets();
                    }

                    added |= await nets.CatchUpAsync(rounds, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)), now, deadline.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested)
            {
                throw new TimeoutException($"The ranking was not read within {ReadBudget.TotalSeconds:0} s.");
            }

            lock (_gate)
            {
                // Nothing new: the board stands.
                if (added || _last is not { } last || last.Today != today || !last.Whole)
                {
                    _last = new Board(today, _days[today].Copy(), Sum(_days.Values), Whole: true);
                }

                _failed = null;
                _reading = null;
                return new Answer(_last, null);
            }
        }
        catch (Exception ex)
        {
            var error = ExceptionDispatchInfo.Capture(ex);
            Board? stale;
            lock (_gate)
            {
                _failed = new Failure(today, time.GetUtcNow(), error);
                _reading = null;
                stale = _last is { } last && last.Today == today ? last : null;
                if (stale is not null)
                {
                    // Rounds this read did add are in the days but not in the board: the next read makes it anew.
                    _last = stale with { Whole = false };
                }
            }

            WeekLog.NotRead(logger, ex.GetType().Name, ex.Message, stale is null ? "none" : "the last one read");
            return stale is null ? new Answer(null, error) : new Answer(stale, null);
        }
    }

    private static Dictionary<long, PlayerNet> Sum(IReadOnlyCollection<DayNets> days)
    {
        var week = new Dictionary<long, PlayerNet>();
        foreach (var day in days)
        {
            day.AddTo(week);
        }

        return week;
    }

    /// <summary>What a read answers its asks with: a board, or the failure that left it none to show.</summary>
    private readonly record struct Answer(Board? Board, ExceptionDispatchInfo? Error);

    /// <summary>The nets as a read left them, never written again.</summary>
    /// <param name="Whole">False once a later read failed half way: the days hold more than the board.</param>
    private sealed record Board(DateOnly Today, IReadOnlyDictionary<long, PlayerNet> Day, IReadOnlyDictionary<long, PlayerNet> Week, bool Whole)
    {
        public IReadOnlyDictionary<long, PlayerNet> Of(bool week) => week ? Week : Day;
    }

    /// <summary>The read in flight, and the business day it was begun for.</summary>
    private sealed record Reading(DateOnly Today, Task<Answer> Answer);

    private sealed record Failure(DateOnly Today, DateTimeOffset At, ExceptionDispatchInfo Error);

    /// <summary>One business day's nets by player, as the rounds read so far add up to.</summary>
    private sealed class DayNets
    {
        private readonly Dictionary<long, PlayerNet> _byPlayer = [];
        private long _lastSid;
        private bool _closed;

        /// <summary>Adds the rounds of [<paramref name="from"/>, <paramref name="until"/>) settled since the last read; whether there was any.</summary>
        public async Task<bool> CatchUpAsync(ITaiXiuRanking rounds, DateTimeOffset from, DateTimeOffset until, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (_closed)
            {
                return false;
            }

            var any = false;
            RankingDelta added;
            do
            {
                added = await rounds.ReadNetWinningsAsync(from, until, _lastSid, RoundsPerRead, cancellationToken).ConfigureAwait(false);
                foreach (var player in added.Players)
                {
                    Add(_byPlayer, player);
                }

                _lastSid = added.LastSid;
                any |= added.Rounds > 0;
            }
            while (added.Rounds == RoundsPerRead);

            _closed = now >= until + CloseAfter;
            return any;
        }

        public Dictionary<long, PlayerNet> Copy() => new(_byPlayer);

        public void AddTo(Dictionary<long, PlayerNet> sums)
        {
            foreach (var player in _byPlayer.Values)
            {
                Add(sums, player);
            }
        }

        private static void Add(Dictionary<long, PlayerNet> sums, PlayerNet player) =>
            sums[player.PlayerId] = sums.TryGetValue(player.PlayerId, out var known) ? player with { Net = checked(known.Net + player.Net) } : player;
    }

    private static partial class WeekLog
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Tài Xỉu ranking could not be read: {Kind}: {Detail}. Board shown meanwhile: {Shown}.")]
        public static partial void NotRead(ILogger logger, string kind, string detail, string shown);
    }
}
