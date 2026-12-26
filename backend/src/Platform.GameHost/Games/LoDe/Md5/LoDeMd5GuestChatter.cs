using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Siêu Tốc MD5's guests talk in its chat (docs/cong/go88/HOP-DONG-LO-DE.md §9; the owner, 2026-12-26: "bot chat như người gõ thật"). A line
/// is told by the core's live chat to the pages on this host and kept in its memory (<see cref="ILivestreamChat.Tell"/>), so this runs on every
/// host, as Lô Đề's own chatter does; what its guests see is the board the narrator tells every page (<see cref="LoDeMd5Narrator.Seen"/>): a
/// draw's sheet once it is settled, never before. Off unless the master is on (<see cref="LoDeMd5BotOptions"/>); how many guests and how many
/// lines an hour are the game's bot settings (2303), fewer as the hour empties the room. Chat is decoration: a look that fails is logged now
/// and then, and the loop goes on.
/// </summary>
internal sealed partial class LoDeMd5GuestChatter(
    LoDeMd5Crowd crowd,
    LoDeMd5Narrator narrator,
    ILivestreamChat chat,
    LoDeHistoryStore names,
    DatabaseWork database,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LoDeMd5GuestChatter> logger) : BackgroundService
{
    /// <summary>How often the guests look at the room.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan NamesEvery = TimeSpan.FromMinutes(5);

    /// <summary>The lines a minute without the game's bot settings (a test's configuration).</summary>
    public const int DefaultPerMinute = 5;

    // The least share of the evening's lines the small hours get.
    private const double LeastFullness = 0.25;

    private readonly LoDeMd5GuestTalk _talk = new(Random.Shared);
    private readonly LogThrottle _failures = new(time, TimeSpan.FromSeconds(30));
    private DateTimeOffset? _namesAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StepAsync(time.GetUtcNow(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_failures.TryWrite(out var heldBack))
                {
                    Log.StepFailed(logger, ex, heldBack);
                }
            }

            try
            {
                await Task.Delay(Tick, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var knobs = crowd.Knobs;
        if (!LiveBotKnobs.Chats(knobs, crowd.Enabled, crowd.Enabled) || narrator.IsDraining || narrator.Seen is not { } seen
            || !LiveBotKnobs.Talks(knobs, () => chat.IsHeard(LoDeMd5Options.GameId)))
        {
            return;
        }

        if (_namesAt is not { } namesAt || now - namesAt >= NamesEvery || now < namesAt)
        {
            if (_namesAt is null)
            {
                // What the chat holds was said by somebody: not again at once after a deploy.
                _talk.Remember(await chat.RecentAsync(LoDeMd5Options.GameId, cancellationToken));
            }

            crowd.Know(await database.BackgroundAsync(names.ReadCrowdNamesAsync, cancellationToken));
            _namesAt = now;
        }

        var fullness = Math.Max(LeastFullness, BotAudience.Fullness(LoDeMd5Options.GameId, now, calendar.TimeZone, knobs));
        var perMinute = LiveBotKnobs.LinesPerMinute(knobs, DefaultPerMinute) * fullness;
        var lateNight = TimeZoneInfo.ConvertTime(now, calendar.TimeZone).Hour < 5;
        foreach (var (guest, line) in _talk.Look(seen.Board, seen.Now, crowd.GuestsAt(now), perMinute, lateNight))
        {
            chat.Tell(LoDeMd5Options.GameId, guest.DisplayName, line);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề MD5: its guests' chat skipped a look at the room; {HeldBack} more since the last line")]
        public static partial void StepFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>
/// Who of Siêu Tốc MD5's guests says what, and when: a guest names what it plays in an open draw, says how it did once the draw's sheet is
/// shown, one that kept its play to itself says it won, another reads something off the sheet, and in between they talk of nothing — each a
/// moment after what it speaks of, as a person types. No guest twice within <see cref="GuestRests"/> but of its own play, no line twice within
/// <see cref="Remembered"/> however it is typed, and no more lines a minute than it is given. One caller at a time.
/// </summary>
internal sealed class LoDeMd5GuestTalk(Random random)
{
    /// <summary>How long a guest that spoke says nothing more, but of its own play.</summary>
    public static readonly TimeSpan GuestRests = TimeSpan.FromSeconds(45);

    /// <summary>How long a line is not said again.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(10);

    /// <summary>A play is named this long before its draw closes, at least.</summary>
    public static readonly TimeSpan CallsEnd = TimeSpan.FromSeconds(6);

    // A line that is late by more than this is of something long gone.
    private static readonly TimeSpan TooLate = TimeSpan.FromSeconds(8);

    // The chances below are of a room of this many lines a minute, and move with it.
    private const double UsualPerMinute = 5;

    // Of the lines, the plays named and the idle words; what a sheet brings out is the rest.
    private const double CallShare = 0.34;
    private const double IdleShare = 0.24;

    // Once a sheet is shown: a guest that named its play says how it did; one that did not says it won, or lost; one reads the sheet.
    private const double ReactChance = 0.6;
    private const double SecretWinChance = 0.45;
    private const double SecretLossChance = 0.15;
    private const double SheetChance = 0.45;

    // The guests whose secret plays are looked at for one that won.
    private const int SecretPlays = 10;

    private readonly Dictionary<string, DateTimeOffset> _said = new(StringComparer.Ordinal);
    private readonly Dictionary<long, DateTimeOffset> _spoke = [];
    private readonly List<Thought> _thoughts = [];
    private readonly Dictionary<long, List<(LoDeCrowdName Guest, LoDeCall Call)>> _called = [];

    // By stream, the close of the newest settled draw looked at.
    private readonly Dictionary<string, DateTimeOffset> _shown = new(StringComparer.Ordinal);

    private DateTimeOffset? _nextCall;
    private DateTimeOffset? _nextIdle;
    private DateTimeOffset? _filledAt;
    private double _tokens;

    /// <summary>These lines were said: none is said again for a while.</summary>
    public void Remember(IEnumerable<LivestreamChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines.Where(line => !string.IsNullOrEmpty(line.Text)))
        {
            _said[ChatHand.KeyOf(line.Text!)] = line.At;
        }
    }

    /// <summary>
    /// One look at <paramref name="board"/> at <paramref name="now"/>, the database's clock: the lines to say now, no more than
    /// <paramref name="perMinute"/> allows.
    /// </summary>
    public IReadOnlyList<(LoDeCrowdName Guest, string Line)> Look(
        LoDeMd5Board board, DateTimeOffset now, IReadOnlyList<LoDeCrowdName> guests, double perMinute, bool lateNight)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(guests);
        Forget(now);
        foreach (var view in board.Streams)
        {
            var newest = view.Settled.Count > 0 ? view.Settled.Max(draw => draw.Draw.ClosesAt) : DateTimeOffset.MinValue;
            if (_shown.TryGetValue(view.Stream, out var last))
            {
                foreach (var draw in view.Settled.Where(draw => draw.Draw.ClosesAt > last && draw.Draw.Sheet is not null).OrderBy(draw => draw.Draw.ClosesAt))
                {
                    Shown(draw.Draw, guests, perMinute / UsualPerMinute, now);
                }
            }

            _shown[view.Stream] = newest > last ? newest : last;
        }

        if (Due(ref _nextCall, CallShare * perMinute, now))
        {
            Call(board, guests, now);
        }

        // Nothing on sale — the game closed by its switch —, nobody talks.
        if (Due(ref _nextIdle, IdleShare * perMinute, now) && board.Streams.Any(view => view.Open is not null) && Rested(guests) is { } idler)
        {
            Keep(new Thought(now, now + TooLate, idler, LoDeMd5Topic.Idle, new LoDeMd5Told(), ""));
        }

        return Say(guests, perMinute, lateNight, now);
    }

    // A draw's sheet is shown: those that named a play in it, one that kept its own to itself, one that reads the sheet.
    private void Shown(LoDeDrawRecord draw, IReadOnlyList<LoDeCrowdName> guests, double pace, DateTimeOffset now)
    {
        var sheet = draw.Sheet!;
        var tag = TagOf(draw.Stream);
        if (_called.Remove(draw.Id, out var called))
        {
            foreach (var (guest, call) in called.Where(_ => random.NextDouble() < ReactChance))
            {
                React(guest, call, LoDeChatComposer.OutcomeOf(call, sheet));
            }
        }

        if (random.NextDouble() < SecretWinChance * pace)
        {
            for (var play = 0; play < SecretPlays; play++)
            {
                var call = PlayOf(tag);
                if (LoDeChatComposer.OutcomeOf(call, sheet) is { Won: true } outcome)
                {
                    if (Rested(guests) is { } winner)
                    {
                        React(winner, call, outcome);
                    }

                    break;
                }
            }
        }

        if (random.NextDouble() < SecretLossChance * pace && Rested(guests) is { } loser)
        {
            var call = PlayOf(tag);
            if (LoDeChatComposer.OutcomeOf(call, sheet) is { Won: false } outcome)
            {
                React(loser, call, outcome);
            }
        }

        if (random.NextDouble() < SheetChance * pace && Rested(guests) is { } reader)
        {
            Later(reader, LoDeMd5Topic.Sheet, new LoDeMd5Told(Sheet: sheet));
        }

        void React(LoDeCrowdName guest, LoDeCall call, LoDeCallOutcome outcome) =>
            Later(guest, outcome.Won ? LoDeMd5Topic.Won : LoDeMd5Topic.Lost, new LoDeMd5Told(call, outcome, sheet));

        void Later(LoDeCrowdName guest, LoDeMd5Topic topic, LoDeMd5Told told)
        {
            var due = now + Between(2, 12);
            Keep(new Thought(due, due + TooLate, guest, topic, told, tag));
        }
    }

    // A guest names what it plays in a draw on sale: the minute's the likeliest.
    private void Call(LoDeMd5Board board, IReadOnlyList<LoDeCrowdName> guests, DateTimeOffset now)
    {
        var due = now + Between(1, 3);
        var open = board.Streams.Where(view => view.Open is { } draw && draw.Draw.ClosesAt - due > CallsEnd).Select(view => view.Open!.Draw).ToList();
        if (open.Count == 0 || Rested(guests) is not { } guest)
        {
            return;
        }

        var roll = random.Next(open.Sum(WeightOf));
        var draw = open.First(one => (roll -= WeightOf(one)) < 0);
        var tag = TagOf(draw.Stream);
        Keep(new Thought(due, draw.ClosesAt - CallsEnd, guest, LoDeMd5Topic.Call, new LoDeMd5Told(PlayOf(tag)), tag, draw.Id));
    }

    // The lines whose moment came, each worded now: in words nobody used of late.
    private List<(LoDeCrowdName, string)> Say(IReadOnlyList<LoDeCrowdName> guests, double perMinute, bool lateNight, DateTimeOffset now)
    {
        var burst = Math.Clamp(perMinute, 1, 4);
        _tokens = _filledAt is { } filledAt ? Math.Min(burst, _tokens + (Math.Max(0, (now - filledAt).TotalSeconds) * perMinute / 60)) : burst;
        _filledAt = now;
        var said = new List<(LoDeCrowdName, string)>();
        foreach (var thought in _thoughts.Where(thought => thought.Due <= now).OrderBy(thought => thought.Due).ToList())
        {
            _thoughts.Remove(thought);
            // A guest that left the room since is somewhere else by now.
            if (_tokens < 1 || now > thought.Until || guests.All(guest => guest.PlayerId != thought.Guest.PlayerId)
                || Worded(thought, lateNight, now) is not { } line)
            {
                continue;
            }

            _tokens--;
            said.Add((thought.Guest, line));
            if (thought is { DrawId: { } drawId, Told.Call: { } call })
            {
                if (!_called.TryGetValue(drawId, out var called))
                {
                    _called[drawId] = called = [];
                }

                called.Add((thought.Guest, call));
            }
        }

        return said;
    }

    private string? Worded(Thought thought, bool lateNight, DateTimeOffset now)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (LoDeMd5GuestLines.Say(thought.Topic, thought.Told, thought.Tag, thought.Guest.PlayerId, lateNight, random) is { } line
                && _said.TryAdd(ChatHand.KeyOf(line), now))
            {
                return line;
            }
        }

        return null;
    }

    private void Keep(Thought thought)
    {
        _spoke[thought.Guest.PlayerId] = thought.Due;
        _thoughts.Add(thought);
    }

    private LoDeCrowdName? Rested(IReadOnlyList<LoDeCrowdName> guests)
    {
        for (var attempt = 0; attempt < 6 && guests.Count > 0; attempt++)
        {
            if (guests[random.Next(guests.Count)] is var guest && !_spoke.ContainsKey(guest.PlayerId))
            {
                return guest;
            }
        }

        return null;
    }

    // What a guest plays. A pair takes four digits of a line, all it may have (LoDeMd5GuestLines.MostDigits): none beside a stream's tag.
    private LoDeCall PlayOf(string tag)
    {
        var call = LoDeChatComposer.DrawCall(random);
        while (tag.Length > 0 && call.Kind == BetKind.AllOf2)
        {
            call = LoDeChatComposer.DrawCall(random);
        }

        return call;
    }

    // How a line says which stream its draw is of: the minute's seldom, any other always.
    private string TagOf(string stream) => stream != "1" || random.Next(6) == 0 ? stream + "p" : "";

    private static int WeightOf(LoDeDrawRecord draw) => draw.Stream == "1" ? 6 : 2;

    // Whether something that comes perMinute times a minute, unevenly, comes now; when it comes next.
    private bool Due(ref DateTimeOffset? next, double perMinute, DateTimeOffset now)
    {
        var came = next is { } at && now >= at;
        if (came || next is null)
        {
            next = now + TimeSpan.FromMinutes((0.3 + (1.4 * random.NextDouble())) / Math.Max(perMinute, 0.05));
        }

        return came;
    }

    private void Forget(DateTimeOffset now)
    {
        Drop(_said, Remembered);
        Drop(_spoke, GuestRests);

        // A draw that settled without this host seeing it: the longest stream is five minutes.
        foreach (var id in _called.Keys.Order().SkipLast(12).ToList())
        {
            _called.Remove(id);
        }

        void Drop<TKey>(Dictionary<TKey, DateTimeOffset> kept, TimeSpan most)
            where TKey : notnull
        {
            foreach (var key in kept.Where(entry => now - entry.Value >= most).Select(entry => entry.Key).ToList())
            {
                kept.Remove(key);
            }
        }
    }

    private TimeSpan Between(int least, int most) => TimeSpan.FromSeconds(least + ((most - least) * random.NextDouble()));

    /// <summary>A line to say from <see cref="Due"/> until <see cref="Until"/>; <see cref="DrawId"/>: a play named in that draw.</summary>
    private sealed record Thought(
        DateTimeOffset Due, DateTimeOffset Until, LoDeCrowdName Guest, LoDeMd5Topic Topic, LoDeMd5Told Told, string Tag, long? DrawId = null);
}
