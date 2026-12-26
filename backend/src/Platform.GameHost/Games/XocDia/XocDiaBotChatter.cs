using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>A guest's chat line: its id and its words.</summary>
internal readonly record struct XocDiaGuestLine(long GuestId, string Text);

/// <summary>
/// What a version's guests say: its client's emotions, and lines a person would type (<see cref="XocDiaBotChatter"/> asks for a call
/// only of a gate the guest clicked, a won line only of a guest that won). A line that came out as nothing is null: the guest says none.
/// </summary>
internal interface IXocDiaChatVoice
{
    IReadOnlyList<int> WinEmotions { get; }

    IReadOnlyList<int> LossEmotions { get; }

    IReadOnlyList<int> ThinkingEmotions { get; }

    IReadOnlyList<int> IdleEmotions { get; }

    /// <summary>A guest's call of the gate it just clicked, <paramref name="road"/> what the room's soi cầu shows.</summary>
    string? Call(long guestId, Gate gate, XocDiaRoad road, Random random);

    /// <summary>Words of a guest that won the round, <paramref name="on"/> the gate it won with its largest stake there.</summary>
    string? Won(long guestId, Gate on, Random random);

    /// <summary>Words of a guest that lost the round, <paramref name="on"/> the gate it lost its largest stake on.</summary>
    string? Lost(long guestId, Gate on, Random random);

    /// <summary>A guest's idle line in <paramref name="room"/>: of nobody's bet, of the soi cầu only what <paramref name="road"/> shows.</summary>
    string? Idle(int room, long guestId, XocDiaRoad road, Random random);

    /// <summary>One of <paramref name="mood"/>'s emotions, as the client sends one.</summary>
    string Emotion(IReadOnlyList<int> mood, Random random);

    /// <summary>What two lines that read the same share: a room says neither again while it remembers the other.</summary>
    string KeyOf(string line);
}

/// <summary>
/// A version's virtual table's guests talk (Tứ Linh's first: owner, 2026-10-15, "có bot chat, công tắc riêng"), as Sicbo's
/// (<see cref="Sicbo.SicboBotChatter"/>, where the reasons for each part of it are written) in each room of the version, in its
/// client's words (<see cref="IXocDiaChatVoice"/>). A room's chat is each host's own — a line reaches the zones of the host
/// that tells it — so every host's narrator drives it for its own zones. Off unless the version's virtual table and its chat
/// are both on; silent in a room no player watches on this host. Only the guests in the room's seats speak (owner,
/// 2026-10-15) — each under its own id: its line shows in its seat's bubble.
/// <list type="bullet">
/// <item><b>A call</b>: a guest's new clicks, as a 901 tells them, sometimes have it call the gate it put the most on, or show
///   a thinking face.</item>
/// <item><b>A reaction</b>: once the round is paid, a guest that clicked sometimes says, or shows, how it did — won or lost by
///   its own net in the round; even, it says nothing.</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so, a listed guest may say something of its own.</item>
/// </list>
/// A room says no line again within its last <see cref="Remembered"/> (emotions apart). A guest says at most one line of each a round; a
/// room, at most <see cref="PerMinute"/> lines a minute with a burst of five — Tài Xỉu's bucket — however many guests it has. A call and a
/// reaction come a moment after what they answer, as a person's would. The lines are told, never written: no chat table holds them. Nothing it does can fail the narrator: chat is
/// decoration. The narrator's loop is its one caller.
/// </summary>
internal partial class XocDiaBotChatter
{
    /// <summary>Between two idle lines of a room: this, and up to as much again (Sicbo's).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(3);

    /// <summary>How often a guest that clicked calls its gate, a round (Sicbo's).</summary>
    public const int CallChance = 30;

    /// <summary>How often a guest that won or lost says so, a round (Sicbo's).</summary>
    public const int ReactionChance = 40;

    /// <summary>The lines a room remembers, none of them said again meanwhile.</summary>
    public const int Remembered = 50;

    // The draws a line gets to be one the room does not remember before the guest says nothing.
    private const int FreshDraws = 6;

    /// <summary>The most lines a room's bucket holds after a quiet while (Tài Xỉu's).</summary>
    public const int MaxBurst = 5;

    // The share of calls, reactions and idle lines that are an emotion rather than words (per cent): Sicbo's.
    // Owner 2026-11-17: an icon line is rare (about 1 in 30) - real people seldom chat an icon.
    private const int CallEmotionShare = 2;
    private const int ReactionEmotionShare = 4;
    private const int IdleEmotionShare = 2;

    // How long after what they answer a call and a reaction come: at least, at most (Sicbo's).
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly Random _random;
    private readonly IXocDiaChatVoice _voice;
    private readonly Room[] _rooms;
    private readonly Func<bool> _tableOn;
    private readonly bool _chatOn;
    private readonly IBotKnobs? _knobs;
    private readonly short _gameId;

    /// <param name="tableOn">
    /// Whether the version's virtual table is on — the guests' master switch —, asked at each use: whether the table has names is the bot
    /// settings', read live (a host that started before its first read of them does not stay silent).
    /// </param>
    /// <param name="chatOn">Whether its chat is on, as configured: what the bot settings' switch stands in for.</param>
    /// <param name="perMinute">The lines a room's guests may say a minute, all together, as configured.</param>
    /// <param name="rooms">The version's rooms, by index 0 to <paramref name="rooms"/> − 1.</param>
    /// <param name="voice">The version's client's words.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.</param>
    /// <param name="gameId">The version's gid, whose settings it reads.</param>
    protected XocDiaBotChatter(
        Func<bool> tableOn, bool chatOn, int perMinute, int rooms, IXocDiaChatVoice voice, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs, short gameId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(perMinute);
        ArgumentOutOfRangeException.ThrowIfLessThan(rooms, 1);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(tableOn);
        _tableOn = tableOn;
        _chatOn = chatOn;
        _knobs = knobs;
        _gameId = gameId;
        PerMinute = perMinute;
        _voice = voice;
        _rooms = [.. Enumerable.Range(0, rooms).Select(_ => new Room())];
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// Whether the guests talk: the virtual table on, its chat on — the bot settings' switch, or the option's —, a rate above 0, and the game
    /// showing its bots.
    /// </summary>
    public bool Enabled => Knobs() is { } knobs
        ? _tableOn() && (knobs.ChatOn ?? _chatOn) && knobs.Visible && (knobs.ChatPerHour ?? PerMinute) > 0
        : _tableOn() && _chatOn && PerMinute > 0;

    /// <summary>The lines a room's guests may say a minute, as configured: the bot settings' lines an hour stand in for it.</summary>
    public int PerMinute { get; }

    /// <summary>
    /// The guests' clicks of round <paramref name="roundId"/> a 901 just told: a guest among them may call the gate it put the
    /// most on, or show a thinking face — once a round, a moment later.
    /// </summary>
    public void Betting(int room, long roundId, IReadOnlyList<PlacedBet> clicks)
    {
        ArgumentNullException.ThrowIfNull(clicks);
        if (!Enabled || clicks.Count == 0)
        {
            return;
        }

        try
        {
            var state = Enter(room, roundId);
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            foreach (var guest in clicks.GroupBy(click => click.PlayerId))
            {
                if (!state.Called.Add(guest.Key) || _random.Next(100) >= CallChance)
                {
                    continue;
                }

                var gate = Gates.Of(Largest(guest));
                var text = Emotion(knobs, CallEmotionShare, 1)
                    ? _voice.Emotion(_voice.ThinkingEmotions, _random)
                    : Fresh(state, () => _voice.Call(guest.Key, gate, state.Road, _random));
                if (text is not null)
                {
                    state.Waiting.Add(new Line(now + Ticks(Delay(CallDelay)), guest.Key, text));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// Round <paramref name="roundId"/> paid its guests (<paramref name="outcomes"/>, on <paramref name="coins"/>): a guest that
    /// clicked may say, or show, how it did — won or lost by its net; even, nothing — once a round, a moment later. Its stakes
    /// (<paramref name="stakes"/>, by guest and gate) say which gate it won or lost the most on.
    /// </summary>
    public void Finished(
        int room, long roundId, Coins coins, IReadOnlyList<PlayerOutcome> outcomes, IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>> stakes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);
        ArgumentNullException.ThrowIfNull(stakes);
        if (!Enabled || outcomes.Count == 0)
        {
            return;
        }

        try
        {
            var state = Enter(room, roundId);
            var now = _time.GetTimestamp();
            var knobs = Knobs();
            foreach (var outcome in outcomes)
            {
                if (outcome.Net == 0 || !state.Reacted.Add(outcome.PlayerId) || _random.Next(100) >= ReactionChance)
                {
                    continue;
                }

                var won = outcome.Net > 0;
                if (LargestOf(stakes.GetValueOrDefault(outcome.PlayerId), gate => Gates.Wins(gate, coins.WhiteCount) == won) is not { } on)
                {
                    continue;
                }

                var text = Emotion(knobs, ReactionEmotionShare, 2)
                    ? _voice.Emotion(won ? _voice.WinEmotions : _voice.LossEmotions, _random)
                    : Fresh(state, () => won ? _voice.Won(outcome.PlayerId, on, _random) : _voice.Lost(outcome.PlayerId, on, _random));
                if (text is not null)
                {
                    state.Waiting.Add(new Line(now + Ticks(Delay(ReactionDelay)), outcome.PlayerId, text));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// A tick of the narrator in a room, round <paramref name="roundId"/> its newest, whatever its phase: the calls and
    /// reactions whose moment came, of guests still <paramref name="listed"/>, and every <see cref="IdleEvery"/> or so an idle
    /// line of a listed guest with none yet this round — within the room's rate. A room nobody hears drops what waits: it would be
    /// told to nobody, or late — a room where no round <paramref name="plays"/>, or that no player of this host watches
    /// (<paramref name="watched"/> false) unless the bot settings say the guests talk all the same: their lines are then kept for a
    /// joiner (docs/THIET-KE-QUAN-LY-BOT.md §7.2). <paramref name="results"/> is the room's soi cầu as its players were told it — the white
    /// coins of its last rounds, oldest first —: what its guests may speak of until the next tick.
    /// </summary>
    public IReadOnlyList<XocDiaGuestLine> Tick(
        int room, long roundId, IReadOnlyList<long> listed, bool watched, bool plays = true, IReadOnlyList<int>? results = null)
    {
        ArgumentNullException.ThrowIfNull(listed);
        if (!Enabled)
        {
            return [];
        }

        try
        {
            var state = Enter(room, roundId);
            state.Road = XocDiaRoad.Of(results ?? []);
            var knobs = Knobs();
            if (!plays || !(watched || knobs?.TalkUnwatched == true))
            {
                state.Waiting.Clear();
                state.NextIdleAt = null;
                return [];
            }

            var now = _time.GetTimestamp();
            var due = state.Waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
            state.Waiting.RemoveAll(line => line.DueAt <= now);
            if (IdleLine(room, state, listed, now, knobs) is { } idle)
            {
                due.Add(idle);
            }

            var told = new List<XocDiaGuestLine>();
            foreach (var line in due)
            {
                // Still listed, and the room's rate allows it.
                if (listed.Contains(line.GuestId) && TakeToken(state, now, knobs))
                {
                    told.Add(new XocDiaGuestLine(line.GuestId, line.Text));
                }
            }

            return told;
        }
        catch (Exception ex)
        {
            Failed(ex);
            return [];
        }
    }

    // An idle line when its time came, by a listed guest that has not said one this round.
    private Line? IdleLine(int room, Room state, IReadOnlyList<long> listed, long now, BotGameSettings? knobs)
    {
        if (state.NextIdleAt is not { } idleAt)
        {
            // The first since a player came to the room: a moment later.
            state.NextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
            return null;
        }

        if (now < idleAt)
        {
            return null;
        }

        state.NextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
        var quiet = listed.Where(guest => !state.Idled.Contains(guest)).ToList();
        if (quiet.Count == 0)
        {
            return null;
        }

        var speaker = quiet[_random.Next(quiet.Count)];
        state.Idled.Add(speaker);
        var text = Emotion(knobs, IdleEmotionShare, 1)
            ? _voice.Emotion(_voice.IdleEmotions, _random)
            : Fresh(state, () => _voice.Idle(room, speaker, state.Road, _random));
        return text is null ? null : new Line(now, speaker, text);
    }

    // A line the room does not remember, remembered now; null when no draw gave one.
    private string? Fresh(Room state, Func<string?> draw)
    {
        for (var attempt = 0; attempt < FreshDraws; attempt++)
        {
            if (draw() is { } line && _voice.KeyOf(line) is var key && !state.Said.Contains(key))
            {
                state.Said.Enqueue(key);
                if (state.Said.Count > Remembered)
                {
                    state.Said.Dequeue();
                }

                return line;
            }
        }

        return null;
    }

    // The room's state, in round `roundId`: a new round, and every guest may speak again.
    private Room Enter(int room, long roundId)
    {
        var state = _rooms[room];
        if (roundId != state.RoundId)
        {
            state.RoundId = roundId;
            state.Called.Clear();
            state.Reacted.Clear();
            state.Idled.Clear();
        }

        return state;
    }

    // PerMinute lines a minute — the bot settings' lines an hour, or the option's — a burst of at most MaxBurst after a quiet while,
    // refilled on the clock.
    private bool TakeToken(Room state, long now, BotGameSettings? knobs)
    {
        double perMinute = knobs?.ChatPerHour is { } perHour ? perHour / 60.0 : PerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp(perMinute, 1, MaxBurst);
        state.Tokens = state.FilledAt is { } filledAt
            ? Math.Min(burst, state.Tokens + (_time.GetElapsedTime(filledAt, now).TotalSeconds * perMinute / 60.0))
            : burst;
        state.FilledAt = now;
        if (state.Tokens < 1)
        {
            return false;
        }

        state.Tokens -= 1;
        return true;
    }

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    // Whether a line is an emotion — the bot settings' per mille (a reaction twice it: factor), or the code's per cent share.
    private bool Emotion(BotGameSettings? knobs, int share, int factor) =>
        knobs?.IconPermille is { } permille ? _random.Next(1_000) < permille * factor : _random.Next(100) < share;

    private BotGameSettings? Knobs() => _knobs?.Now(_gameId);

    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * _time.TimestampFrequency);

    private void Failed(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            Log.ChatFailed(_logger, exception, heldBack);
        }
    }

    /// <summary>The gate a guest put the most on in what was just told (ties: the lower gate).</summary>
    private static int Largest(IEnumerable<PlacedBet> clicks) =>
        clicks.GroupBy(click => click.GateId).OrderByDescending(gate => gate.Sum(click => click.Amount)).ThenBy(gate => gate.Key).First().Key;

    /// <summary>The gate among those <paramref name="counts"/> a guest staked the most on (ties: the lower gate); null when it staked on none.</summary>
    private static Gate? LargestOf(IReadOnlyDictionary<int, long>? stakes, Func<Gate, bool> counts) =>
        stakes?.Where(stake => stake.Value > 0 && counts(Gates.Of(stake.Key)))
            .OrderByDescending(stake => stake.Value)
            .ThenBy(stake => stake.Key)
            .Select(stake => (Gate?)Gates.Of(stake.Key))
            .FirstOrDefault();

    /// <summary>A line to tell at <see cref="DueAt"/> (a timestamp of the host's clock).</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text);

    /// <summary>A room's chat: its lines waiting, who said what this round, its soi cầu, the lines it remembers, its next idle line, and its rate.</summary>
    private sealed class Room
    {
        public List<Line> Waiting { get; } = [];

        public HashSet<long> Called { get; } = [];

        public HashSet<long> Reacted { get; } = [];

        public HashSet<long> Idled { get; } = [];

        /// <summary>The keys of its last lines (<see cref="IXocDiaChatVoice.KeyOf"/>), oldest first.</summary>
        public Queue<string> Said { get; } = [];

        public XocDiaRoad Road { get; set; }

        public long RoundId { get; set; }

        public long? NextIdleAt { get; set; }

        public long? FilledAt { get; set; }

        public double Tokens { get; set; }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xóc Đĩa's guests' chat failed; the rooms go on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
