using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Games.RongHo.Ktek;

/// <summary>
/// The 3919 table's guests talk at it (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §8; Sicbo's chatter, owner 2026-10-13: "seated bots
/// chatting/emoting in seat bubbles, and lines in the table's general chat"). The table's chat is each host's own
/// (<see cref="RongHoKtekRoom"/>: a line reaches the sockets of the host that tells it), so this runs on EVERY host, driven by
/// its narrator — which runs on every host and sees every bet and every result, the virtual table's with the players'
/// (<see cref="RongHoKtekNarrator"/>) — never by the lease-holder: each host's guests talk to its own players. Off unless the
/// virtual table and its chat are both on (<see cref="RongHoKtekBotOptions.ChatEnabled"/>, or the bot settings'
/// <see cref="BotGameSettings.ChatOn"/> while the game shows its bots); silent while no player is at this
/// host's table. Only the virtual table's guests at the table now speak (<see cref="RongHoKtekRoom.Guests"/>,
/// <see cref="RongHoKtekVirtualTable"/>), each under its own id, which is its seat's id in <c>ps</c>: a seated guest's line shows
/// in its seat's bubble, any other's over the crowd (BTPlayerControl3919.js:404-430).
/// <list type="bullet">
/// <item><b>A call</b>: a seated guest's new bet, as the table's <c>tbr</c> tells it — its chips fly from its seat
///   — sometimes has it call the gate it put the most on, or show a thinking face.</item>
/// <item><b>A reaction</b>: once the round is paid (phase 3), a seated bot that bet sometimes says, or shows, how it did —
///   won or lost by its own net in the round's wins, which its <c>pfe</c> told everybody; even, it says nothing.</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so, a guest at the table may say something about nothing in particular.</item>
/// </list>
/// A bot says at most one line of each a round; the table, at most <see cref="RongHoKtekBotOptions.ChatPerMinute"/> lines a
/// minute with a burst of five — Tài Xỉu's bucket (TaiXiuBotChatter) — however many bots there are. A call and a reaction
/// come a moment after what they answer, as a person's would. It reads only what the frames told every player, and nothing
/// it does can fail the narrator that drives it: chat is decoration.
/// With the bot settings' <see cref="BotGameSettings.TalkUnwatched"/> they talk with nobody here too (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
/// </summary>
internal sealed partial class RongHoKtekBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again (Tài Xỉu's pace, TaiXiuClassicBotDirector).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(3);

    /// <summary>How often a seated bot that bet calls its gate, a round (Tài Xỉu's).</summary>
    private const int CallChance = 30;

    /// <summary>How often a seated bot that won or lost says so, a round.</summary>
    private const int ReactionChance = 40;

    // The share of calls, reactions and idle lines that are a smiley rather than words (per cent), without the bot settings — with
    // them, their IconPermille for a call and an idle line, twice it for a reaction (docs/THIET-KE-QUAN-LY-BOT.md §7.2).
    // Owner 2026-11-17: an icon line is rare (about 1 in 30) - real people seldom chat an icon.
    private const int CallEmotionShare = 2;
    private const int ReactionEmotionShare = 4;
    private const int IdleEmotionShare = 2;

    /// <summary>The most lines the bucket holds after a quiet while (Tài Xỉu's).</summary>
    private const int MaxBurst = 5;

    // How long after what they answer a call and a reaction come: at least, at most.
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly RongHoKtekRoom _room;
    private readonly RongHoKtekBotOptions _options;
    private readonly IBotKnobs? _knobs;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private readonly HashSet<long> _called = [];
    private readonly HashSet<long> _reacted = [];
    private readonly HashSet<long> _idled = [];
    private long _roundId;
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    public RongHoKtekBotChatter(RongHoKtekRoom room, RongHoKtekBotOptions options, TimeProvider time, ILogger<RongHoKtekBotChatter> logger, IBotKnobs? knobs = null)
        : this(room, options, time, logger, Random.Shared, knobs)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The bot settings, read at each use (docs/THIET-KE-QUAN-LY-BOT.md §3.3; null: the options alone, as before them).</param>
    internal RongHoKtekBotChatter(RongHoKtekRoom room, RongHoKtekBotOptions options, TimeProvider time, ILogger logger, Random random, IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _room = room;
        _options = options;
        _time = time;
        _logger = logger;
        _random = random;
        _knobs = knobs;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    // The game's bot settings now; null without them. Read at each use: a change applies at once.
    private BotGameSettings? Knobs => _knobs?.Now(_room.GameId);

    // The bots talk: the virtual table on, and its chat — the settings' switch while the game shows its bots, or the option.
    private bool On(BotGameSettings? knobs) =>
        _options.Enabled && (knobs is null ? _options.ChatEnabled : knobs.Visible && (knobs.ChatOn ?? _options.ChatEnabled));

    // Nobody at this host's table to hear: the bots keep quiet — unless the settings have them talk unwatched (§7.2: a player who
    // comes finds the room alive, its history full).
    private bool Unheard(BotGameSettings? knobs) => _room.PlayerCount == 0 && knobs?.TalkUnwatched != true;

    /// <summary>
    /// The bets a <c>tbr</c> of round <paramref name="roundId"/> just told (the narrator, on its loop): a seated guest among them
    /// may call the gate it put the most on, or show a thinking face — once a round, a moment later.
    /// </summary>
    public void Betting(long roundId, RongHoKtekNewBets newBets)
    {
        ArgumentNullException.ThrowIfNull(newBets);
        var knobs = Knobs;
        if (!On(knobs) || newBets.Seated.Count == 0 || Unheard(knobs))
        {
            return;
        }

        try
        {
            var present = PresentById();
            var now = _time.GetTimestamp();
            lock (_lock)
            {
                Enter(roundId);
                foreach (var bettor in newBets.Seated)
                {
                    if (!present.ContainsKey(bettor.PlayerId) || !_called.Add(bettor.PlayerId) || _random.Next(100) >= CallChance)
                    {
                        continue;
                    }

                    var text = Emotes(knobs, CallEmotionShare, 1)
                        ? RongHoKtekChatComposer.Emotion(RongHoKtekChatComposer.ThinkingEmotions, _random)
                        : RongHoKtekChatComposer.Call(Largest(bettor.Gates), Slang(bettor.PlayerId), _random);
                    _waiting.Add(new Line(now + Ticks(Delay(CallDelay)), bettor.PlayerId, text));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// What round <paramref name="roundId"/> paid, as its <c>pfe</c> told it (the narrator, on its loop): a seated guest that bet
    /// may say, or show, how it did — won or lost by its net; even, nothing — once a round, a moment later.
    /// </summary>
    public void Finished(long roundId, RongHoKtekRoundWins wins)
    {
        ArgumentNullException.ThrowIfNull(wins);
        var knobs = Knobs;
        if (!On(knobs) || Unheard(knobs))
        {
            return;
        }

        try
        {
            var present = PresentById();
            var now = _time.GetTimestamp();
            lock (_lock)
            {
                Enter(roundId);
                foreach (var seated in wins.Seated)
                {
                    if (!present.ContainsKey(seated) || !wins.Players.TryGetValue(seated, out var played)
                        || Net(played) == 0 || !_reacted.Add(seated) || _random.Next(100) >= ReactionChance)
                    {
                        continue;
                    }

                    var won = Net(played) > 0;
                    var slang = Slang(seated);
                    var text = Emotes(knobs, ReactionEmotionShare, 2)
                        ? RongHoKtekChatComposer.Emotion(won ? RongHoKtekChatComposer.WinEmotions : RongHoKtekChatComposer.LossEmotions, _random)
                        : won ? RongHoKtekChatComposer.Won(slang, _random) : RongHoKtekChatComposer.Lost(slang, _random);
                    _waiting.Add(new Line(now + Ticks(Delay(ReactionDelay)), seated, text));
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    /// <summary>
    /// A tick of the narrator while round <paramref name="roundId"/> plays, whatever its phase: the calls and reactions whose
    /// moment came are told, and every <see cref="IdleEvery"/> or so a guest at the table with no idle line yet this round may
    /// say one. A table with no player here drops what waits: it would be told to nobody.
    /// </summary>
    public void Tick(long roundId)
    {
        var knobs = Knobs;
        if (!On(knobs))
        {
            return;
        }

        try
        {
            // With the settings' TalkUnwatched the bots go on talking: the table's history keeps it for whoever comes.
            if (Unheard(knobs))
            {
                lock (_lock)
                {
                    _waiting.Clear();
                    _nextIdleAt = null;
                }

                return;
            }

            var present = _room.Guests();
            var byId = present.ToDictionary(guest => guest.PlayerId);
            var now = _time.GetTimestamp();
            var told = new List<(Cc30Guest Guest, string Text)>();
            lock (_lock)
            {
                Enter(roundId);
                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now, knobs) is { } idle)
                {
                    due.Add(idle);
                }

                foreach (var line in due)
                {
                    // Still at the table, and the table's budget allows it.
                    if (byId.TryGetValue(line.BotId, out var guest) && TakeToken(now, knobs))
                    {
                        told.Add((guest, line.Text));
                    }
                }
            }

            foreach (var (guest, text) in told)
            {
                _room.Tell(guest.PlayerId, guest.DisplayName, text);
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    // Under _lock: an idle line when its time came, by a guest at the table that has not said one this round.
    private Line? IdleLine(IReadOnlyList<Cc30Guest> present, long now, BotGameSettings? knobs)
    {
        if (_nextIdleAt is not { } idleAt)
        {
            // The first since a player came to the table: a moment later.
            _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
            return null;
        }

        if (now < idleAt)
        {
            return null;
        }

        _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
        var quiet = present.Where(bot => !_idled.Contains(bot.PlayerId)).ToList();
        if (quiet.Count == 0)
        {
            return null;
        }

        var speaker = quiet[_random.Next(quiet.Count)];
        _idled.Add(speaker.PlayerId);
        var text = Emotes(knobs, IdleEmotionShare, 1)
            ? RongHoKtekChatComposer.Emotion(RongHoKtekChatComposer.IdleEmotions, _random)
            : RongHoKtekChatComposer.Idle(Slang(speaker.PlayerId), _random);
        return new Line(now, speaker.PlayerId, text);
    }

    // Under _lock: a new round, and every bot may speak again.
    private void Enter(long roundId)
    {
        if (roundId == _roundId)
        {
            return;
        }

        _roundId = roundId;
        _called.Clear();
        _reacted.Clear();
        _idled.Clear();
    }

    // Under _lock: ChatPerMinute lines a minute (the settings' ChatPerHour / 60), a burst of at most MaxBurst after a quiet while,
    // refilled on the clock.
    private bool TakeToken(long now, BotGameSettings? knobs)
    {
        double perMinute = knobs?.ChatPerHour is { } perHour ? perHour / 60.0 : _options.ChatPerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp((int)Math.Ceiling(perMinute), 1, MaxBurst);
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

    // Under _lock: whether a line is a smiley — the settings' IconPermille (times `times`: a reaction twice), or the line's own per cent.
    private bool Emotes(BotGameSettings? knobs, int percent, int times) =>
        knobs?.IconPermille is { } permille ? _random.Next(1_000) < permille * times : _random.Next(100) < percent;

    // Under _lock: whether a line of this bot reaches for slang — its tier's way (BotPersonas.SlangChance).
    private bool Slang(long botId) => _random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(botId));

    // Under _lock.
    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    private long Ticks(TimeSpan span) => (long)(span.TotalSeconds * _time.TimestampFrequency);

    private Dictionary<long, Cc30Guest> PresentById() => _room.Guests().ToDictionary(guest => guest.PlayerId);

    private void Failed(Exception exception)
    {
        if (_failures.TryWrite(out var heldBack))
        {
            Log.ChatFailed(_logger, exception, heldBack);
        }
    }

    /// <summary>The gate a bettor put the most on in what was just told (ties: the lower gate).</summary>
    private static int Largest(IReadOnlyDictionary<int, long> gates) =>
        gates.OrderByDescending(gate => gate.Value).ThenBy(gate => gate.Key).First().Key;

    /// <summary>What a player took home from the round over what it staked: above 0 it won, below 0 it lost.</summary>
    private static long Net(RongHoKtekPlayerWins played) => played.Gates.Sum(gate => gate.Net);

    /// <summary>A line to tell at <see cref="DueAt"/> (a timestamp of the host's clock).</summary>
    private readonly record struct Line(long DueAt, long BotId, string Text);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Rong Ho 3919 bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
