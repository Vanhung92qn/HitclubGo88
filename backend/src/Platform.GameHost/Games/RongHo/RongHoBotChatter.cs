using Games.RongHo;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Games.RongHo;

/// <summary>A guest's new chips as one telling of the bets gave them (901): what it added to each gate (eid 1..7).</summary>
internal readonly record struct RongHoGuestBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>What a round paid a guest (PAY_MONEY 908), over what it staked: above 0 it won, below 0 it lost.</summary>
internal readonly record struct RongHoGuestResult(long PlayerId, long Net);

/// <summary>A line a guest says now, under its own id: INGAME_USER_CHAT's <c>uid</c> and <c>mgs</c> (its version's narrator's TellChat).</summary>
internal readonly record struct RongHoGuestLine(long PlayerId, string Text);

/// <summary>
/// The guests of Rồng Hổ's virtual table talk at the table, as lively as Xóc Đĩa's and Sicbo's (the owner, 2026-10-29: "sôi như
/// Xóc Đĩa/Baccarat"; Q3's sparse Lộc Thú pace of 2026-10-28 left the table silent) in the game's <see cref="RongHoChatVoice"/>. The table's chat is each host's own — a line reaches the sockets watching on the host
/// that tells it (the narrator's TellChat) — so this runs on EVERY host, driven by its narrator: it hands over what the
/// virtual table's bets and payments told every player (901 and 908), and asks at each
/// tick what is to be said now. Each host's guests talk to its own players. Off unless the virtual table and its chat are both
/// on (<see cref="RongHoBotOptions.ChatEnabled"/>); silent while no player watches the table here. Only the guests at the
/// table now speak, each under its own id: a seated guest's line shows in its seat's bubble, any other's over the crowd's
/// button (RHViewController.ts:842-846, 1014-1017).
/// <list type="bullet">
/// <item><b>A call</b>: a guest's first chips of the round, as a 901 told them, now and then have it call the gate it put
///   the most on, or show a thinking face.</item>
/// <item><b>A reaction</b>: once the round is paid (908), a guest that won or lost now and then says, or shows, how it did —
///   by its own net in the round; even, it says nothing.</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so, a guest at the table may say something about nothing in
///   particular.</item>
/// </list>
/// A guest has one chance of a call and one of a reaction a round, at Sicbo's odds; with idle lines every few seconds the
/// table's ceiling, <see cref="RongHoBotOptions.ChatPerMinute"/> lines a minute with a burst of <see cref="MaxBurst"/> (Tài Xỉu's
/// bucket), is what holds it, however many guests there are. A call and a reaction come a moment after what they
/// answer, as a person's would; a call only while its round is still the one narrated. It reads only what the frames told
/// every player, and nothing it does can fail the narrator that drives it: chat is decoration.
/// </summary>
internal sealed partial class RongHoBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again (Sicbo's).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(3);

    /// <summary>The most lines the table says at once after a quiet while (Tài Xỉu's).</summary>
    public const int MaxBurst = 5;

    /// <summary>How often a guest calls its gate at its first chips of a round (per mille; Sicbo's 30 %).</summary>
    private const int CallChance = 300;

    /// <summary>How often a guest that won or lost says so, a round (per mille; Sicbo's 40 %).</summary>
    private const int ReactionChance = 400;

    // The share of calls, reactions and idle lines that are an emotion rather than words (per cent): Sicbo's.
    // Owner 2026-11-17: an icon line is rare (about 1 in 30) - real people seldom chat an icon.
    private const int CallEmotionShare = 2;
    private const int ReactionEmotionShare = 4;
    private const int IdleEmotionShare = 2;

    // How long after what they answer a call and a reaction come: at least, at most (Sicbo's).
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly RongHoBotOptions _options;
    private readonly IBotKnobs? _knobs;
    private readonly short _gameId;
    private readonly RongHoChatVoice _voice;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];

    // The guests that had their chance of a call in round _callRound, of a reaction to round _reactionRound.
    private readonly HashSet<long> _called = [];
    private readonly HashSet<long> _reacted = [];
    private long _callRound;
    private long _reactionRound;

    // Whether a player watched the table here at the last tick: until one does, nothing is asked of the guests.
    private bool _watched;
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    /// <param name="options">The version's virtual table and chat switches.</param>
    /// <param name="voice">What the version's guests may say: its chat box's longest line, its idle words.</param>
    /// <param name="knobs">The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.</param>
    /// <param name="gameId">The version's gid, whose settings it reads.</param>
    public RongHoBotChatter(
        RongHoBotOptions options, RongHoChatVoice voice, TimeProvider time, ILogger<RongHoBotChatter> logger, IBotKnobs knobs, short gameId)
        : this(options, voice, time, logger, Random.Shared, knobs, gameId)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal RongHoBotChatter(
        RongHoBotOptions options, RongHoChatVoice voice, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null, short gameId = 0)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _knobs = knobs;
        _gameId = gameId;
        _voice = voice;
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Whether the guests chat at all: the virtual table on, its chat on — the settings' switch, or the option's — and the game showing
    /// its bots.
    /// </summary>
    public bool Enabled => On;

    private bool On => Knobs() is { } knobs ? _options.Enabled && (knobs.ChatOn ?? _options.ChatEnabled) && knobs.Visible : _options.ChatEnabled;

    /// <summary>
    /// Guests' new chips as a telling of the bets gave them (round <paramref name="gn"/>): a guest may call the gate it put the
    /// most on, once a round — at its first chips of it — a moment later.
    /// </summary>
    public void Betting(long gn, IReadOnlyList<RongHoGuestBets> guestBets)
    {
        if (!On)
        {
            return;
        }

        try
        {
            ArgumentNullException.ThrowIfNull(guestBets);
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            lock (_lock)
            {
                if (!_watched)
                {
                    return;
                }

                if (gn != _callRound)
                {
                    _callRound = gn;
                    _called.Clear();
                }

                foreach (var bettor in guestBets)
                {
                    if (!_called.Add(bettor.PlayerId) || _random.Next(1_000) >= CallChance || Largest(bettor.Gates) is not { } gate)
                    {
                        continue;
                    }

                    var text = Emotion(knobs, CallEmotionShare, 1)
                        ? RongHoChatComposer.Emotion(RongHoChatComposer.ThinkingEmotions, _random)
                        : RongHoChatComposer.Call(gate, Slang(bettor.PlayerId), _random);
                    _waiting.Add(new Line(now + Ticks(Delay(CallDelay)), bettor.PlayerId, text, gn));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// What round <paramref name="gn"/> paid the guests: a guest that won or lost may say, or show, so — once a round, a moment
    /// later; one that broke even says nothing.
    /// </summary>
    public void Paid(long gn, IReadOnlyList<RongHoGuestResult> results)
    {
        if (!On)
        {
            return;
        }

        try
        {
            ArgumentNullException.ThrowIfNull(results);
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            lock (_lock)
            {
                if (!_watched)
                {
                    return;
                }

                if (gn != _reactionRound)
                {
                    _reactionRound = gn;
                    _reacted.Clear();
                }

                foreach (var result in results)
                {
                    if (result.Net == 0 || !_reacted.Add(result.PlayerId) || _random.Next(1_000) >= ReactionChance)
                    {
                        continue;
                    }

                    var won = result.Net > 0;
                    var slang = Slang(result.PlayerId);
                    var text = Emotion(knobs, ReactionEmotionShare, 2)
                        ? RongHoChatComposer.Emotion(won ? RongHoChatComposer.WinEmotions : RongHoChatComposer.LossEmotions, _random)
                        : won ? RongHoChatComposer.Won(slang, _random) : RongHoChatComposer.Lost(slang, _random);
                    _waiting.Add(new Line(now + Ticks(Delay(ReactionDelay)), result.PlayerId, text, Round: null));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// A narrator tick while round <paramref name="gn"/> is narrated: the lines due now — a call only while its round is still
    /// this one —, said only by guests still <paramref name="present"/>, within the minute's budget, and every
    /// <see cref="IdleEvery"/> or so an idle line by one of them. None when no player watches here
    /// (<paramref name="anyViewer"/>), and what waits is dropped: it would be told to nobody.
    /// </summary>
    public IReadOnlyList<RongHoGuestLine> Tick(long gn, IReadOnlyList<RongHoBot> present, bool anyViewer)
    {
        if (!On)
        {
            return [];
        }

        try
        {
            ArgumentNullException.ThrowIfNull(present);
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            lock (_lock)
            {
                // Nobody watching here: silent — unless the settings say the guests talk all the same, their lines kept for a joiner.
                _watched = anyViewer || knobs?.TalkUnwatched == true;
                if (!_watched)
                {
                    _waiting.Clear();
                    _nextIdleAt = null;
                    return [];
                }

                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now, knobs) is { } idle)
                {
                    due.Add(idle);
                }

                if (due.Count == 0)
                {
                    return [];
                }

                var told = new List<RongHoGuestLine>(due.Count);
                foreach (var line in due)
                {
                    // Its round still this one, its guest still at the table, a line the version's chat box takes, and the table's
                    // budget allows it.
                    if ((line.Round is not { } round || round == gn) && present.Any(guest => guest.PlayerId == line.GuestId)
                        && line.Text.Length <= _voice.MaxLength && TakeToken(now, knobs))
                    {
                        told.Add(new RongHoGuestLine(line.GuestId, line.Text));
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

    // Under _lock: an idle line when its time came, by a guest at the table.
    private Line? IdleLine(IReadOnlyList<RongHoBot> present, long now, BotGameSettings? knobs)
    {
        if (_nextIdleAt is not { } idleAt)
        {
            // The first since a player came to the table: a while later.
            _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
            return null;
        }

        if (now < idleAt)
        {
            return null;
        }

        _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
        if (present.Count == 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        var text = Emotion(knobs, IdleEmotionShare, 1)
            ? RongHoChatComposer.Emotion(RongHoChatComposer.IdleEmotions, _random)
            : RongHoChatComposer.Idle(_voice.IdleWords, Slang(speaker), _random);
        return new Line(now, speaker, text, Round: null);
    }

    // Under _lock: ChatPerMinute lines a minute — the settings' lines an hour, or the option's — a burst of at most MaxBurst after a quiet
    // while, refilled on the clock.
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

    // Under _lock: whether a line is an emotion — the settings' per mille (a reaction twice it: factor), or the code's per cent share.
    private bool Emotion(BotGameSettings? knobs, int share, int factor) =>
        knobs?.IconPermille is { } permille ? _random.Next(1_000) < permille * factor : _random.Next(100) < share;

    private BotGameSettings? Knobs() => _knobs?.Now(_gameId);

    // Under _lock: whether a line of this guest reaches for slang — its tier's way (BotPersonas.SlangChance).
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

    /// <summary>The gate a guest put the most on in what was just told (ties: the lower gate); none when it put nothing on one.</summary>
    private static int? Largest(IReadOnlyDictionary<int, long>? gates) =>
        gates?.Where(gate => Gates.IsValid(gate.Key) && gate.Value > 0)
            .OrderByDescending(gate => gate.Value)
            .ThenBy(gate => gate.Key)
            .Select(gate => (int?)gate.Key)
            .FirstOrDefault();

    /// <summary>A line to tell at <see cref="DueAt"/> (a timestamp of the host's clock); a call, only in its <see cref="Round"/>.</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Round);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rong Ho bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
