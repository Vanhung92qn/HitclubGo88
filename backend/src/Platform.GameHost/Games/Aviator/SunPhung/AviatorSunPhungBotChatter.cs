using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>A line a guest says now: the client shows it under the name (<c>102 {dn, mgs}</c>).</summary>
internal readonly record struct AviatorSunPhungGuestLine(string DisplayName, string Text);

/// <summary>
/// The guests of Aviator's virtual table talk (docs/THIET-KE-AVIATOR.md §14), Rồng Hổ's way. The table's chat is each host's own, so this runs on every host, driven by its narrator:
/// it is handed what the frames told every player and asked at each look what is to be said now. Silent while no player watches here. The ceiling
/// (<see cref="AviatorSunPhungBotOptions.ChatPerMinute"/>) holds it, however many guests there are. Chat is decoration: nothing here can fail the narrator that drives it.
/// </summary>
internal sealed partial class AviatorSunPhungBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(3);

    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    // Per mille a line: with some fifty bets a round at the peak, these bring about a line in every two seconds, of which the ceiling lets most through.
    private const int CallChance = 80;
    private const int WonChance = 100;
    private const int LostChance = 80;
    private const int BragChance = 150;

    /// <summary>From this rate on a guest's win may be bragged about.</summary>
    private const int BragFrom = 300;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly AviatorSunPhungBotOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.
    private readonly IBotKnobs? _knobs;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private bool _watched;
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    public AviatorSunPhungBotChatter(AviatorSunPhungBotOptions options, TimeProvider time, ILogger<AviatorSunPhungBotChatter> logger, IBotKnobs knobs)
        : this(options, time, logger, Random.Shared, knobs)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal AviatorSunPhungBotChatter(AviatorSunPhungBotOptions options, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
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

    /// <summary>Guests just put these bets down: a few say the rate they mean to leave at, only while the round they bet on is still the one narrated.</summary>
    public void Placed(long gn, IReadOnlyList<AviatorSunPhungGuestBet> bets) => Guarded(() =>
    {
        foreach (var bet in bets)
        {
            if (_random.Next(1_000) < CallChance)
            {
                Wait(CallDelay, bet.PlayerId, AviatorSunPhungChatComposer.Call(bet.TargetRate, _random), gn);
            }
        }
    });

    /// <summary>Guests just left in time: a few say so, and a big enough rate may be bragged about with the very numbers the list shows.</summary>
    public void Cashed(IReadOnlyList<AviatorSunPhungGuestCashOut> cashOuts) => Guarded(() =>
    {
        foreach (var cash in cashOuts)
        {
            if (cash.Rate >= BragFrom && _random.Next(1_000) < BragChance)
            {
                Wait(ReactionDelay, cash.PlayerId, AviatorSunPhungFrames.BragLine(cash.Rate, cash.Won), null);
            }
            else if (_random.Next(1_000) < WonChance)
            {
                Wait(ReactionDelay, cash.PlayerId, AviatorSunPhungChatComposer.Won(Slang(cash.PlayerId), _random), null);
            }
        }
    });

    /// <summary>The bird is dead: a few of those it took down say so.</summary>
    public void Finished(IReadOnlyList<AviatorSunPhungGuestResult> results) => Guarded(() =>
    {
        foreach (var result in results)
        {
            if (result.Net < 0 && _random.Next(1_000) < LostChance)
            {
                Wait(ReactionDelay, result.PlayerId, AviatorSunPhungChatComposer.Lost(Slang(result.PlayerId), _random), null);
            }
        }
    });

    /// <summary>A look at round <paramref name="gn"/>: the lines due now, said only by guests still <paramref name="present"/>, within the minute's budget. None when no player watches here, and what waits is dropped.</summary>
    public IReadOnlyList<AviatorSunPhungGuestLine> Tick(long gn, IReadOnlyList<AviatorSunPhungGuest> present, bool anyViewer)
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
                // Nobody watching here: silent — unless the bot settings say the guests talk all the same, their lines kept for a joiner.
                _watched = anyViewer || knobs?.TalkUnwatched == true;
                if (!_watched)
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

                var told = new List<AviatorSunPhungGuestLine>(due.Count);
                foreach (var line in due)
                {
                    if ((line.Round is not { } round || round == gn) && present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is { DisplayName: { } name } && TakeToken(now, knobs))
                    {
                        told.Add(new AviatorSunPhungGuestLine(name, line.Text));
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
                if (_watched)
                {
                    act();
                }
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
    private Line? IdleLine(IReadOnlyList<AviatorSunPhungGuest> present, long now)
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
        return new Line(now, speaker, AviatorSunPhungChatComposer.Idle(Slang(speaker), _random), null);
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

    private BotGameSettings? Knobs() => _knobs?.Now(AviatorSunPhungGame.GameId);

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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
