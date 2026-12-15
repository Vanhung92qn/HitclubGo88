using Games.XiDach;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>A line a guest says at its table: who, under what name, what.</summary>
internal readonly record struct XiDachGuestLine(long GuestId, string Name, string Text);

/// <summary>
/// The guests talk at their tables (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q29: as Baccarat's). A table's chat is each host's own — a
/// line reaches the sockets of the host that tells it (<see cref="XiDachHoangGiaNarrator.Chat"/>) — so this runs on EVERY host, fed by its narrator with
/// the tables its sockets watch: each host's guests talk to its own players. Only a guest seated at the table now speaks, under its own id —
/// its seat's — and only of what the table has seen:
/// <list type="bullet">
/// <item><b>A call</b>: once a guest's bet shows, sometimes a word about it, a moment later.</item>
/// <item><b>A reaction</b>: once the round's results are told (phase 10), a guest whose hand won or lost sometimes says so — its hand's kind by
///   name only as the table saw it.</item>
/// <item><b>Idle</b>: every few seconds a guest of the table with no idle line yet this round may say one.</item>
/// </list>
/// A guest says at most one line of each a round; the host, at most <see cref="XiDachBotOptions.ChatPerMinute"/> lines a minute with a burst of
/// five, however many tables — the bot settings' <see cref="BotGameSettings.ChatPerHour"/> ÷ 60 when they are given. Off unless the guests and
/// their chat are both on (the settings' <see cref="BotGameSettings.ChatOn"/>, while the game shows its bots). Only at a table with a player of this
/// host, whatever the settings' TalkUnwatched (docs/THIET-KE-QUAN-LY-BOT.md §7.2): guests sit only there. Nothing here can fail the narrator: chat
/// is decoration.
/// </summary>
internal sealed partial class XiDachBotChatter
{
    /// <summary>Between two idle lines at a table: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(4);

    private const int CallChance = 30;
    private const int ReactionChance = 40;
    private const int MaxBurst = 5;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly XiDachBotOptions _options;
    private readonly short _gameId;
    private readonly IBotKnobs? _knobs;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly Dictionary<long, Talk> _tables = [];
    private DateTimeOffset? _filledAt;
    private double _tokens;

    public XiDachBotChatter(XiDachBotOptions options, short gameId, TimeProvider time, ILogger<XiDachBotChatter> logger, IBotKnobs? knobs = null)
        : this(options, gameId, time, logger, Random.Shared, knobs)
    {
    }

    /// <param name="gameId">The version's gid: its bot settings.</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The bot settings, read at each use (null: the options alone, as before them).</param>
    internal XiDachBotChatter(XiDachBotOptions options, short gameId, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        _options = options;
        _gameId = gameId;
        _knobs = knobs;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    // The game's bot settings now; null without them. Read at each use: a change applies at once.
    private BotGameSettings? Knobs => _knobs?.Now(_gameId);

    // The guests talk: seated, and their chat on — the settings' switch while the game shows its bots, or the option.
    private bool On(BotGameSettings? knobs) =>
        _options.Enabled && (knobs is null ? _options.ChatEnabled : knobs.Visible && (knobs.ChatOn ?? _options.ChatEnabled));

    /// <summary>
    /// A public table as the narrator just read it, at the database's <paramref name="now"/>: the guests seated now, the bets that show by now
    /// (a call may follow), the results once told (a reaction may follow). Lines wait for <see cref="Due"/>.
    /// </summary>
    public void Saw(XiDachTableRead read, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (!On(Knobs) || read.Table.Solo)
        {
            return;
        }

        try
        {
            lock (_lock)
            {
                if (!_tables.TryGetValue(read.Table.Id, out var talk))
                {
                    _tables[read.Table.Id] = talk = new Talk();
                }

                talk.Present = read.Guests.ToDictionary(guest => guest.PlayerId, guest => read.Names?.GetValueOrDefault(guest.PlayerId) ?? string.Empty);
                if (read.Round is not { } round)
                {
                    return;
                }

                talk.Enter(round.Id);
                foreach (var bet in round.GuestBets.Where(bet => bet.ShownAt <= now && talk.Present.ContainsKey(bet.PlayerId)))
                {
                    if (talk.Called.Add(bet.PlayerId) && _random.Next(100) < CallChance)
                    {
                        talk.Waiting.Add(new Waiting(now + Delay(CallDelay), bet.PlayerId, XiDachChatComposer.Call(_random)));
                    }
                }

                if (round is { Status: XiDachRoundStatus.Settled, FinishAt: { } finishAt } && now >= finishAt)
                {
                    var results = XiDachRoundStore.SettlementOf(round).Results;
                    foreach (var bet in round.GuestBets.Where(bet => talk.Present.ContainsKey(bet.PlayerId)))
                    {
                        var key = new HandKey(bet.PlayerId, 0);
                        if (!results.TryGetValue(key, out var result) || XiDachRoundStore.ShownNet(bet.Amount, result) == 0
                            || !talk.Reacted.Add(bet.PlayerId) || _random.Next(100) >= ReactionChance)
                        {
                            continue;
                        }

                        var hand = round.Hands.Single(row => row.Key == key).Hand;
                        talk.Waiting.Add(new Waiting(
                            now + Delay(ReactionDelay), bet.PlayerId, XiDachChatComposer.Result(result, hand.Kind, hand.IsUnderage(Hand.PlayerAge), _random)));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// The lines of <paramref name="tableId"/> due at <paramref name="now"/> — those waiting whose moment came, and an idle line when its time
    /// came — by guests still at the table, within the host's budget. The narrator tells them.
    /// </summary>
    public IReadOnlyList<XiDachGuestLine> Due(long tableId, DateTimeOffset now)
    {
        var knobs = Knobs;
        if (!On(knobs))
        {
            return [];
        }

        lock (_lock)
        {
            if (!_tables.TryGetValue(tableId, out var talk) || talk.Present.Count == 0)
            {
                return [];
            }

            var due = talk.Waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
            talk.Waiting.RemoveAll(line => line.DueAt <= now);
            if (talk.NextIdleAt is not { } idleAt)
            {
                talk.NextIdleAt = now + Delay((IdleEvery, IdleEvery * 2));
            }
            else if (now >= idleAt)
            {
                talk.NextIdleAt = now + Delay((IdleEvery, IdleEvery * 2));
                var quiet = talk.Present.Keys.Where(guest => !talk.Idled.Contains(guest)).ToList();
                if (quiet.Count > 0)
                {
                    var speaker = quiet[_random.Next(quiet.Count)];
                    talk.Idled.Add(speaker);
                    due.Add(new Waiting(now, speaker, XiDachChatComposer.Idle(_random)));
                }
            }

            var told = new List<XiDachGuestLine>();
            foreach (var line in due)
            {
                if (talk.Present.TryGetValue(line.GuestId, out var name) && name.Length > 0 && TakeToken(now, knobs))
                {
                    told.Add(new XiDachGuestLine(line.GuestId, name, line.Text));
                }
            }

            return told;
        }
    }

    /// <summary>No socket of this host watches the table any more: what waits there is dropped.</summary>
    public void Forget(long tableId)
    {
        lock (_lock)
        {
            _tables.Remove(tableId);
        }
    }

    // Under _lock: ChatPerMinute lines a minute (the settings' ChatPerHour / 60), a burst of at most MaxBurst after a quiet while,
    // refilled on the clock.
    private bool TakeToken(DateTimeOffset now, BotGameSettings? knobs)
    {
        double perMinute = knobs?.ChatPerHour is { } perHour ? perHour / 60.0 : _options.ChatPerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp((int)Math.Ceiling(perMinute), 1, MaxBurst);
        _tokens = _filledAt is { } filledAt ? Math.Min(burst, _tokens + ((now - filledAt).TotalSeconds * perMinute / 60.0)) : burst;
        _filledAt = now;
        if (_tokens < 1)
        {
            return false;
        }

        _tokens -= 1;
        return true;
    }

    // Under _lock.
    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    private void Failed(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            Log.ChatFailed(_logger, exception, heldBack);
        }
    }

    private readonly record struct Waiting(DateTimeOffset DueAt, long GuestId, string Text);

    /// <summary>One table's talk: its guests now, the round's lines said, the lines waiting, the next idle moment.</summary>
    private sealed class Talk
    {
        private long _roundId;

        public Dictionary<long, string> Present { get; set; } = [];

        public HashSet<long> Called { get; } = [];

        public HashSet<long> Reacted { get; } = [];

        public HashSet<long> Idled { get; } = [];

        public List<Waiting> Waiting { get; } = [];

        public DateTimeOffset? NextIdleAt { get; set; }

        public void Enter(long roundId)
        {
            if (roundId == _roundId)
            {
                return;
            }

            _roundId = roundId;
            Called.Clear();
            Reacted.Clear();
            Idled.Clear();
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xi Dach guest chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
