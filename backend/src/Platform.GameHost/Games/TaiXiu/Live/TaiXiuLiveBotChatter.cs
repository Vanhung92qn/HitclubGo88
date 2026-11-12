using Games.TaiXiu.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>A line a guest says now: the client shows it under the name (<c>1958 {t, dn, mgs}</c>).</summary>
internal readonly record struct TaiXiuLiveGuestLine(string DisplayName, string Text);

/// <summary>
/// What a guest of Tài Xỉu Live says beyond the family's words (docs/THIET-KE-TAI-XIU-LIVE.md §12): the family's composer calls Tài and Xỉu
/// (<see cref="TaiXiuChatComposer"/>); a call of Chẵn or Lẻ, which the family's game has not, is composed here the same way — an opener, the
/// word, a tail — short most often, as people write.
/// </summary>
internal static class TaiXiuLiveChatComposer
{
    private const int ShortChance = 60;

    private static readonly string[] EvenWords = ["chẵn", "chan", "chẵn", "Chẵn"];
    private static readonly string[] OddWords = ["lẻ", "le", "lẻ", "Lẻ"];

    private static readonly string[] Openers = ["", "", "", "vào ", "theo ", "ôm ", "đánh ", "bắt ", "thêm cửa ", "kèm "];
    private static readonly string[] Tails = ["", "", "", " nhé", " nào", " ae", " đi", " thôi", " cho chắc", " phát này", " chắc kèo"];

    private static readonly string[] EvenShort = ["chẵn", "chẵn đi", "vào chẵn", "ôm chẵn", "chẵn chẵn", "theo chẵn"];
    private static readonly string[] OddShort = ["lẻ", "lẻ đi", "vào lẻ", "ôm lẻ", "lẻ lẻ", "theo lẻ"];

    /// <summary>A guest calls the parity it just bet: <paramref name="even"/> for Chẵn, else Lẻ.</summary>
    public static string CallParity(bool even, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (random.Next(100) < ShortChance)
        {
            return Pick(even ? EvenShort : OddShort, random);
        }

        return Pick(Openers, random) + Pick(even ? EvenWords : OddWords, random) + Pick(Tails, random);
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

/// <summary>
/// The guests of Tài Xỉu Live's virtual table talk (docs/THIET-KE-TAI-XIU-LIVE.md §12; the owner, 2026-11-13: our chat and bot chat), Sun Rồng's way
/// (<c>SunRongBotChatter</c>). The table's chat is each host's own, so this runs on every host, driven by its narrator: it is handed what the guests put
/// down and what the result did to them, and asked at each look what is to be said now. It talks whether or not a player watches here: what it says is
/// the room's chat history (1959), so a player who comes in finds the table already talking. The ceiling
/// (<see cref="TaiXiuLiveBotOptions.ChatPerMinute"/>) holds it, however many guests there are. Chat is decoration: nothing here can fail the narrator
/// that drives it. 🔴 A reaction is queued only once the result (1956) told the dice.
/// </summary>
internal sealed partial class TaiXiuLiveBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(4);

    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    // Per mille a line: with some thirty bets a round at the peak, these bring a few lines a round beside the idle ones, of which the ceiling lets most through.
    private const int CallChance = 80;
    private const int WonChance = 150;
    private const int LostChance = 60;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly TaiXiuLiveBotOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    public TaiXiuLiveBotChatter(TaiXiuLiveBotOptions options, TimeProvider time, ILogger<TaiXiuLiveBotChatter> logger)
        : this(options, time, logger, Random.Shared)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal TaiXiuLiveBotChatter(TaiXiuLiveBotOptions options, TimeProvider time, ILogger logger, Random random)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public bool Enabled => _options.ChatEnabled;

    /// <summary>Guests just put these bets down on Dealer round <paramref name="sessionId"/>: a few call their gate, only while that round is still the one narrated.</summary>
    public void Placed(long sessionId, IReadOnlyList<TaiXiuLiveVirtualBet> bets) => Guarded(() =>
    {
        foreach (var bet in bets)
        {
            if (_random.Next(1_000) < CallChance)
            {
                Wait(CallDelay, bet.PlayerId, CallOf(bet), sessionId);
            }
        }
    });

    /// <summary>The result is told (1956): a few of those it paid more than they put down, and of those it paid nothing, say so.</summary>
    public void Finished(IReadOnlyList<TaiXiuLiveGuestResult> results) => Guarded(() =>
    {
        foreach (var result in results)
        {
            if (result.Returned > result.Staked && _random.Next(1_000) < WonChance)
            {
                Wait(ReactionDelay, result.PlayerId, TaiXiuChatComposer.Compose(TaiXiuChatEvent.Won, Slang(result.PlayerId), _random), null);
            }
            else if (result.Returned == 0 && _random.Next(1_000) < LostChance)
            {
                Wait(ReactionDelay, result.PlayerId, TaiXiuChatComposer.Compose(TaiXiuChatEvent.Lost, Slang(result.PlayerId), _random), null);
            }
        }
    });

    /// <summary>A look at Dealer round <paramref name="sessionId"/>: the lines due now, said only by guests still <paramref name="present"/>, within the minute's budget.</summary>
    public IReadOnlyList<TaiXiuLiveGuestLine> Tick(long sessionId, IReadOnlyList<TaiXiuLiveGuestName> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        if (!Enabled)
        {
            return [];
        }

        try
        {
            var now = _time.GetTimestamp();
            lock (_lock)
            {
                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now) is { } idle)
                {
                    due.Add(idle);
                }

                var told = new List<TaiXiuLiveGuestLine>(due.Count);
                foreach (var line in due)
                {
                    if ((line.Session is not { } session || session == sessionId)
                        && present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is { DisplayName: { } name }
                        && TakeToken(now))
                    {
                        told.Add(new TaiXiuLiveGuestLine(name, line.Text));
                    }
                }

                return told;
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
            return [];
        }
    }

    // Under _lock: Tài and Xỉu as the family's bots say them, Chẵn and Lẻ as the composer above.
    private string CallOf(TaiXiuLiveVirtualBet bet) => (TaiXiuLiveGate)bet.Gate switch
    {
        TaiXiuLiveGate.Tai => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, Slang(bet.PlayerId), _random),
        TaiXiuLiveGate.Xiu => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallXiu, Slang(bet.PlayerId), _random),
        var gate => TaiXiuLiveChatComposer.CallParity(gate == TaiXiuLiveGate.Even, _random),
    };

    private void Guarded(Action act)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            lock (_lock)
            {
                act();
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    // Under _lock.
    private void Wait((TimeSpan Least, TimeSpan Most) delay, long guestId, string text, long? session) =>
        _waiting.Add(new Line(_time.GetTimestamp() + Ticks(Delay(delay)), guestId, text, session));

    // Under _lock: an idle line when its time came, by a guest at the table.
    private Line? IdleLine(IReadOnlyList<TaiXiuLiveGuestName> present, long now)
    {
        var due = _nextIdleAt is { } idleAt && now >= idleAt;
        if (_nextIdleAt is null || due)
        {
            _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
        }

        if (!due || present.Count == 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        return new Line(now, speaker, TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, Slang(speaker), _random), null);
    }

    // Under _lock: ChatPerMinute lines a minute, a burst of at most MaxBurst after a quiet while, refilled on the clock.
    private bool TakeToken(long now)
    {
        var perMinute = _options.ChatPerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp(perMinute, 1, MaxBurst);
        _tokens = _filledAt is { } filledAt
            ? Math.Min(burst, _tokens + (_time.GetElapsedTime(filledAt, now).TotalSeconds * perMinute / 60.0))
            : burst;
        _filledAt = now;
        if (_tokens < 1)
        {
            return false;
        }

        _tokens -= 1;
        return true;
    }

    // Under _lock.
    private bool Slang(long guestId) => _random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    // Under _lock.
    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * _time.TimestampFrequency);

    private void Failed(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            Log.ChatFailed(_logger, exception, heldBack);
        }
    }

    /// <summary>A line to tell at <see cref="DueAt"/>; a call, only while its Dealer round <see cref="Session"/> is the one narrated.</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Session);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
