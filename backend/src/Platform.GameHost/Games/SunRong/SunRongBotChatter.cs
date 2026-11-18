using Games.SunRong;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.SunRong;

/// <summary>A line a guest says now: the client shows it under the name (<c>1958 {dn, mgs}</c>).</summary>
internal readonly record struct SunRongGuestLine(string DisplayName, string Text);

/// <summary>
/// The guests of Sun Rồng's virtual table talk (docs/THIET-KE-SUN-RONG.md §11), Aviator's and Rồng Hổ's way. The table's chat is each host's own, so this
/// runs on every host, driven by its narrator: it is handed what the frames told every player and asked at each look what is to be said now. It talks
/// whether or not a player watches here: what it says is the room's chat history (1959), so a player who comes in finds the table already talking (the
/// owner, 2026-11-10: an empty chat on entering, filled only once the player came in again). The ceiling (<see cref="SunRongBotOptions.ChatPerMinute"/>)
/// holds it, however many guests there are. Chat is decoration: nothing here can fail the narrator that drives it. 🔴 A reaction is queued only once the
/// result frame (1956) told the colour.
/// </summary>
internal sealed partial class SunRongBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(3);

    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    // Per mille a line: with some forty bets a round at the peak, these bring a few lines a round beside the idle ones, of which the ceiling lets most through.
    private const int CallChance = 70;
    private const int WonChance = 150;
    private const int LostChance = 50;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly SunRongBotOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.
    private readonly IBotKnobs? _knobs;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    public SunRongBotChatter(SunRongBotOptions options, TimeProvider time, ILogger<SunRongBotChatter> logger, IBotKnobs knobs)
        : this(options, time, logger, Random.Shared, knobs)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal SunRongBotChatter(SunRongBotOptions options, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _knobs = knobs;
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Whether the guests chat at all: the virtual table on, its chat on — the bot settings' switch, or the option's — and the game showing
    /// its bots.
    /// </summary>
    public bool Enabled => Knobs() is { } knobs ? _options.Enabled && (knobs.ChatOn ?? _options.ChatEnabled) && knobs.Visible : _options.ChatEnabled;

    /// <summary>Guests just put these bets down: a few call the colour, only while the round they bet on is still the one narrated.</summary>
    public void Placed(long gn, IReadOnlyList<SunRongGuestBet> bets) => Guarded(() =>
    {
        foreach (var bet in bets)
        {
            if (_random.Next(1_000) < CallChance)
            {
                Wait(CallDelay, bet.PlayerId, SunRongChatComposer.Call(bet.Gem, _random), gn);
            }
        }
    });

    /// <summary>The result is told (1956), the wheel on <paramref name="stoppedOn"/>: a few of those it paid, and of those it did not, say so.</summary>
    public void Finished(IReadOnlyList<SunRongGuestResult> results, Gem stoppedOn) => Guarded(() =>
    {
        foreach (var result in results)
        {
            if (result.Returned > 0 && _random.Next(1_000) < WonChance)
            {
                Wait(ReactionDelay, result.PlayerId, SunRongChatComposer.Won(stoppedOn, Slang(result.PlayerId), _random), null);
            }
            else if (result.Returned == 0 && _random.Next(1_000) < LostChance)
            {
                Wait(ReactionDelay, result.PlayerId, SunRongChatComposer.Lost(Slang(result.PlayerId), _random), null);
            }
        }
    });

    /// <summary>
    /// A look at round <paramref name="gn"/>: the lines due now, said only by guests still <paramref name="present"/>, within the minute's
    /// budget — whether or not a player watches here (<paramref name="anyViewer"/>), unless the bot settings say the guests are silent
    /// then: what waits is dropped.
    /// </summary>
    public IReadOnlyList<SunRongGuestLine> Tick(long gn, IReadOnlyList<SunRongGuest> present, bool anyViewer = true)
    {
        if (!Enabled)
        {
            return [];
        }

        try
        {
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            lock (_lock)
            {
                if (!anyViewer && knobs?.TalkUnwatched == false)
                {
                    _waiting.Clear();
                    _nextIdleAt = null;
                    return [];
                }

                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now) is { } idle)
                {
                    due.Add(idle);
                }

                var told = new List<SunRongGuestLine>(due.Count);
                foreach (var line in due)
                {
                    if ((line.Round is not { } round || round == gn) && present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is { DisplayName: { } name } && TakeToken(now, knobs))
                    {
                        told.Add(new SunRongGuestLine(name, line.Text));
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
    private void Wait((TimeSpan Least, TimeSpan Most) delay, long guestId, string text, long? round) =>
        _waiting.Add(new Line(_time.GetTimestamp() + Ticks(Delay(delay)), guestId, text, round));

    // Under _lock: an idle line when its time came, by a guest at the table.
    private Line? IdleLine(IReadOnlyList<SunRongGuest> present, long now)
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
        return new Line(now, speaker, SunRongChatComposer.Idle(Slang(speaker), _random), null);
    }

    // Under _lock: ChatPerMinute lines a minute — the bot settings' lines an hour, or the option's — a burst of at most MaxBurst after a
    // quiet while, refilled on the clock.
    private bool TakeToken(long now, BotGameSettings? knobs)
    {
        double perMinute = knobs?.ChatPerHour is { } perHour ? perHour / 60.0 : _options.ChatPerMinute;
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

    private BotGameSettings? Knobs() => _knobs?.Now(SunRongGame.GameId);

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

    /// <summary>A line to tell at <see cref="DueAt"/>; a call, only in its <see cref="Round"/>.</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Round);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Sun Rong bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
