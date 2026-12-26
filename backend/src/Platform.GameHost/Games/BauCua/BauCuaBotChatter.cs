using Games.BauCua;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;

namespace Platform.GameHost.Games.BauCua;

/// <summary>A guest's new chips as one telling of the bets gave them (2012's 1401): what it added to each gate (the family's, 0..5).</summary>
internal readonly record struct BauCuaGuestBets(long PlayerId, IReadOnlyDictionary<int, long> Gates);

/// <summary>
/// What a round paid a guest (2012's 1407) over what it staked: above 0 it won, below 0 it lost. <paramref name="Gate"/>: the gate that
/// paid it, or took from it, the most, and on how many dice it came (<paramref name="Shown"/>) — none when nobody said.
/// <paramref name="BonusPayout"/>: the profit of the cell that paid it on that gate (Bầu Cua Bonus); 0 where no cell did.
/// </summary>
internal readonly record struct BauCuaGuestResult(long PlayerId, long Net, int? Gate = null, int Shown = 0, int BonusPayout = 0);

/// <summary>A line a guest says now, under its own id (its version's narrator's TellChat).</summary>
internal readonly record struct BauCuaChatLine(long PlayerId, string Text);

/// <summary>
/// The guests of a Bầu Cua virtual table talk at the table as its players would (the owner, 2026-12-26: "bot chat như người gõ thật";
/// how much is the bot settings' <c>chat_per_hour</c>) — one chatter a version, in its version's <see cref="BauCuaChatVoice"/>. The
/// table's chat is each host's own — a line reaches the sockets watching on the host that tells it (its version's narrator's TellChat)
/// — so this runs on EVERY host, driven by its narrator: it hands over what the virtual table's bets and payments told every player, and
/// asks at each tick what is to be said now. Off unless the virtual table and its chat are both on (<see cref="Enabled"/>); silent
/// while no player watches the table here, unless the settings keep the guests talking for whoever comes. Only the guests at the table
/// now speak, each under its own id.
/// <list type="bullet">
/// <item><b>A call</b>: a guest's first chips of the round have it call the animal it put the most on, or show a thinking face.</item>
/// <item><b>A reaction</b>: once the round is paid, a guest that won or lost says, or shows, how it did — by its own net in the round;
///   even, it says nothing. When the jackpot pops, a few of them cry out at it (<see cref="Popped"/>).</item>
/// <item><b>Idle</b>: now and then a guest says something about what the soi cầu shows, the hũ, or nothing in particular.</item>
/// </list>
/// The three share the hour's lines (<see cref="CallShare"/>, <see cref="ReactionShare"/>, <see cref="IdleShare"/>) however many guests
/// there are: each chance is what the round owes over how many may speak, so lines come at a person's uneven pace, and the table's
/// ceiling — the hour's lines, a burst of <see cref="MaxBurst"/> — holds above it. A call and a reaction come a moment after what they
/// answer; a call only while its round is still the one narrated. No line is one of the table's last <see cref="Remembered"/>, whatever
/// its marks and case. It reads only what the frames told every player, and nothing it does can fail the narrator that drives it: chat
/// is decoration.
/// </summary>
internal sealed partial class BauCuaBotChatter
{
    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 4;

    /// <summary>How many of the table's last lines a guest never says again.</summary>
    public const int Remembered = 50;

    /// <summary>Of the hour's lines, the calls, the reactions and the idle ones (per cent).</summary>
    public const int CallShare = 30;

    /// <inheritdoc cref="CallShare"/>
    public const int ReactionShare = 40;

    /// <inheritdoc cref="CallShare"/>
    public const int IdleShare = 30;

    // Asked for a little over the hour's lines: some are drawn by a guest that left, or find no words.
    private const double Asked = 1.15;

    // How many guests cry out at a pop: at least, at most.
    private const int PopLeast = 3;
    private const int PopMost = 5;

    // The share of calls, reactions and idle lines that are an emotion rather than words (per cent), without settings.
    // Owner 2026-11-17: an icon line is rare (about 1 in 30) - real people seldom chat an icon.
    private const int CallEmotionShare = 2;
    private const int ReactionEmotionShare = 4;
    private const int IdleEmotionShare = 2;

    // The draws a line gets to be none of the table's last ones.
    private const int Attempts = 6;

    // How long after what they answer the lines come: a call is typed while the chips fly, a reaction once the bowl is open, a cry at the
    // pop once its show has begun.
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(10));
    private static readonly (TimeSpan Least, TimeSpan Most) PopDelay = (TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(14));

    private readonly BauCuaBotOptions _options;
    private readonly IBotKnobs? _knobs;
    private readonly short _gameId;
    private readonly TimeSpan _round;
    private readonly BauCuaGuestLines _lines;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private readonly Queue<string> _said = new();

    // The guests that had their chance of a call in round _callRound, of a reaction to round _reactionRound.
    private readonly HashSet<long> _called = [];
    private readonly HashSet<long> _reacted = [];
    private long _callRound;
    private long _reactionRound;

    // Whether a player watched the table here at the last tick — until one does, nothing is asked of the guests —, and how many were there.
    private bool _watched;
    private int _present;
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    /// <param name="options">The version's virtual table and chat switches.</param>
    /// <param name="voice">What the version's guests may say: its chat box's longest line, its idle words, its client's quick lines.</param>
    /// <param name="round">How long a round of the version lasts.</param>
    /// <param name="knobs">The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.</param>
    /// <param name="gameId">The version's gid, whose settings it reads.</param>
    public BauCuaBotChatter(
        BauCuaBotOptions options, BauCuaChatVoice voice, TimeSpan round, TimeProvider time, ILogger<BauCuaBotChatter> logger, IBotKnobs knobs, short gameId)
        : this(options, voice, round, time, logger, Random.Shared, knobs, gameId)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal BauCuaBotChatter(
        BauCuaBotOptions options, BauCuaChatVoice voice, TimeSpan round, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null, short gameId = 0)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(round, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _knobs = knobs;
        _gameId = gameId;
        _round = round;
        _lines = new BauCuaGuestLines(voice, random);
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Whether the guests chat at all: the virtual table on, its chat on — the settings' switch, or the option's — and the game showing
    /// its bots.
    /// </summary>
    public bool Enabled => Knobs() is { } knobs ? _options.Enabled && (knobs.ChatOn ?? _options.ChatEnabled) && knobs.Visible : _options.ChatEnabled;

    /// <summary>
    /// Guests' new chips as a telling of the bets gave them (round <paramref name="gn"/>): a guest may call the gate it put the
    /// most on, once a round — at its first chips of it — a moment later.
    /// </summary>
    public void Betting(long gn, IReadOnlyList<BauCuaGuestBets> guestBets) => Hear(knobs =>
    {
        ArgumentNullException.ThrowIfNull(guestBets);
        if (gn != _callRound)
        {
            _callRound = gn;
            _called.Clear();
        }

        // The round's bettors come a few a telling: how many they will be in all is the share of the table that bets.
        var bettors = _present * (knobs?.BetPercent / 100.0 ?? BauCuaLiveShape.BetChance);
        var chance = Chance(knobs, CallShare, bettors);
        foreach (var bettor in guestBets)
        {
            if (_called.Add(bettor.PlayerId) && _random.NextDouble() < chance && Largest(bettor.Gates) is { } gate)
            {
                Later(CallDelay, bettor.PlayerId, Emotion(knobs, CallEmotionShare, 1) ? Feels(BauCuaChatComposer.ThinkingEmotions) : road => _lines.Call(bettor.PlayerId, gate, road), gn);
            }
        }
    });

    /// <summary>
    /// What round <paramref name="gn"/> paid the guests: a guest that won or lost may say, or show, so — once a round, a moment
    /// later; one that broke even says nothing.
    /// </summary>
    public void Paid(long gn, IReadOnlyList<BauCuaGuestResult> results) => Hear(knobs =>
    {
        ArgumentNullException.ThrowIfNull(results);
        if (gn != _reactionRound)
        {
            _reactionRound = gn;
            _reacted.Clear();
        }

        var chance = Chance(knobs, ReactionShare, results.Count(result => result.Net != 0));
        foreach (var result in results)
        {
            if (result.Net == 0 || !_reacted.Add(result.PlayerId) || _random.NextDouble() >= chance)
            {
                continue;
            }

            var won = result.Net > 0;
            Later(
                ReactionDelay,
                result.PlayerId,
                Emotion(knobs, ReactionEmotionShare, 2) ? Feels(won ? BauCuaChatComposer.WinEmotions : BauCuaChatComposer.LossEmotions)
                    : won ? _ => _lines.Won(result.PlayerId, result.Gate, result.Shown, result.BonusPayout)
                    : _ => _lines.Lost(result.PlayerId, result.Gate));
        }
    });

    /// <summary>The jackpot popped on <paramref name="gate"/> before the <paramref name="guests"/> at the table: a few cry out at it.</summary>
    public void Popped(IReadOnlyList<long> guests, int gate) => Hear(_ =>
    {
        ArgumentNullException.ThrowIfNull(guests);
        var speakers = guests.ToArray();
        _random.Shuffle(speakers);
        foreach (var guest in speakers.Take(_random.Next(PopLeast, PopMost + 1)))
        {
            Later(PopDelay, guest, _ => _lines.Popped(guest, gate));
        }
    });

    /// <summary>
    /// A narrator tick while round <paramref name="gn"/> is narrated: the lines due now — a call only while its round is still
    /// this one —, said only by guests still <paramref name="present"/>, within the hour's budget, and now and then an idle line by one
    /// of them. None when no player watches here (<paramref name="anyViewer"/>), and what waits is dropped: it would be told to nobody.
    /// </summary>
    /// <param name="road">What the table's soi cầu shows now.</param>
    /// <param name="jackpotShown">The table shows a jackpot: the guests may speak of it.</param>
    /// <param name="lit">The bonus cells the table shows now (Bầu Cua Bonus, between the close and the next round): none otherwise.</param>
    public IReadOnlyList<BauCuaChatLine> Tick(
        long gn, IReadOnlyList<BauCuaBot> present, bool anyViewer, BauCuaRoad road = default, bool jackpotShown = false, IReadOnlyList<BonusCell>? lit = null)
    {
        if (!Enabled)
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
                _present = present.Count;
                if (!_watched)
                {
                    _waiting.Clear();
                    _nextIdleAt = null;
                    return [];
                }

                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now, knobs, jackpotShown, lit) is { } idle)
                {
                    due.Add(idle);
                }

                if (due.Count == 0)
                {
                    return [];
                }

                var told = new List<BauCuaChatLine>(due.Count);
                foreach (var line in due)
                {
                    // Its round still this one, its guest still at the table, and the table's budget allows it.
                    if ((line.Round is not { } round || round == gn) && present.Any(guest => guest.PlayerId == line.GuestId)
                        && HasToken(now, knobs) && Words(line, road) is { } words)
                    {
                        _tokens -= 1;
                        told.Add(new BauCuaChatLine(line.GuestId, words));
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

    // What the narrator hands over, heard while somebody listens to the guests: the lines it brings wait for their tick.
    private void Hear(Action<BotGameSettings?> hear)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            var knobs = Knobs();
            lock (_lock)
            {
                if (_watched)
                {
                    hear(knobs);
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    // Under _lock: a line to say in a while.
    private void Later((TimeSpan Least, TimeSpan Most) delay, long guestId, Func<BauCuaRoad, string?> draw, long? round = null) =>
        _waiting.Add(new Line(_time.GetTimestamp() + Ticks(Delay(delay)), guestId, draw, round));

    // Under _lock: an idle line when its time came, by a guest at the table.
    private Line? IdleLine(IReadOnlyList<BauCuaBot> present, long now, BotGameSettings? knobs, bool jackpotShown, IReadOnlyList<BonusCell>? lit)
    {
        if (PerHour(knobs) <= 0)
        {
            return null;
        }

        var due = _nextIdleAt;
        if (due is { } idleAt && now < idleAt)
        {
            return null;
        }

        // The first since a player came to the table: a while later.
        var every = TimeSpan.FromHours(1) / (PerHour(knobs) * Asked * IdleShare / 100);
        _nextIdleAt = now + Ticks(Delay((every * 0.4, every * 1.6)));
        if (due is null || present.Count == 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        return new Line(
            now,
            speaker,
            Emotion(knobs, IdleEmotionShare, 1) ? Feels(BauCuaChatComposer.IdleEmotions) : road => _lines.Idle(speaker, road, jackpotShown, lit),
            Round: null);
    }

    // Under _lock: the line's words, none of the table's last ones — an emotion may come again —; null when it found none.
    private string? Words(Line line, BauCuaRoad road)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (line.Draw(road) is not { } words)
            {
                return null;
            }

            if (words.StartsWith(BauCuaChatComposer.EmotionPrefix, StringComparison.Ordinal))
            {
                return words;
            }

            var key = ChatHand.KeyOf(words);
            if (!_said.Contains(key))
            {
                _said.Enqueue(key);
                if (_said.Count > Remembered)
                {
                    _said.Dequeue();
                }

                return words;
            }
        }

        return null;
    }

    private Func<BauCuaRoad, string?> Feels(IReadOnlyList<int> mood) => _ => BauCuaChatComposer.Emotion(mood, _random);

    // The chance that each of `speakers` says a line of the round, so that together they say `share` per cent of the round's lines.
    private double Chance(BotGameSettings? knobs, int share, double speakers) =>
        PerHour(knobs) * Asked * share / 100 * (_round / TimeSpan.FromHours(1)) / Math.Max(1, speakers);

    private int PerHour(BotGameSettings? knobs) => knobs?.ChatPerHour ?? _options.ChatPerHour;

    // Under _lock: ChatPerHour lines an hour — the settings', or the option's — a burst of at most MaxBurst after a quiet while, refilled
    // on the clock.
    private bool HasToken(long now, BotGameSettings? knobs)
    {
        var perHour = PerHour(knobs);
        if (perHour <= 0)
        {
            return false;
        }

        var burst = Math.Clamp(perHour, 1, MaxBurst);
        _tokens = _filledAt is { } filledAt
            ? Math.Min(burst, _tokens + (_time.GetElapsedTime(filledAt, now).TotalSeconds * perHour / 3_600.0))
            : burst;
        _filledAt = now;
        return _tokens >= 1;
    }

    // Under _lock: whether a line is an emotion — the settings' per mille (a reaction twice it: factor), or the code's per cent share.
    private bool Emotion(BotGameSettings? knobs, int share, int factor) =>
        knobs?.IconPermille is { } permille ? _random.Next(1_000) < permille * factor : _random.Next(100) < share;

    private BotGameSettings? Knobs() => _knobs?.Now(_gameId);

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

    /// <summary>A line to tell at <see cref="DueAt"/> (a timestamp of the host's clock), its words drawn then; a call, only in its <see cref="Round"/>.</summary>
    private readonly record struct Line(long DueAt, long GuestId, Func<BauCuaRoad, string?> Draw, long? Round);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
