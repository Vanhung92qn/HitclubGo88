using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// The crowd's names talk in Lô Đề Nhanh's chat room (docs/THIET-KE-LO-DE.md §18; owner 2026-10-29: "Xếp hạng, bot chat
/// ảo"; Baccarat's and Sicbo's chatter, BaccaratBotChatter). The room is each host's own (<see cref="LoDeChatRoom"/>: a line
/// reaches the sockets of the host that tells it), so this runs on EVERY host, from its own loop
/// (<see cref="LoDeSieuTocBotChatterLoop"/>), never from the draw driver's lease: each host's names talk to its own players —
/// and on with nobody in the room, so that a player who comes finds the room's last lines, as in a room people were in. The
/// names in the room are those <see cref="CrowdNames"/> gives the game as its guests now (Crowd:Uses:303:Guests): as many as
/// its fullness calls for (<see cref="BotAudience"/>), a name in ONE place at a time (docs/THIET-KE-BOT-CHUNG.md §2.1).
/// <list type="bullet">
/// <item><b>A call</b>: while a stream's draw is open, a name or two may call what it would play — a lô, a đề, a xiên…
///   (<see cref="LoDeChatComposer.DrawCall"/>) — the 3- and 5-minute streams' calls tagged "3p", "5p".</item>
/// <item><b>A reaction</b>: once that draw is shown (the end of its reveal window), a name that called says how its call did
///   on the real sheet — by the game's own rules (<see cref="LoDeChatComposer.OutcomeOf"/>), never what did not happen.</item>
/// <item><b>A result</b>: now and then a name reads a number off the sheet just shown ("đề về 91").</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so at the evening's peak — more seldom as the room thins —, a name says
///   something about nothing in particular.</item>
/// </list>
/// The room gets at most <see cref="LoDeSieuTocBotOptions.ChatPerMinute"/> lines a minute, a burst of five — Tài Xỉu's
/// bucket — however many names there are; a reaction comes a moment after the sheet, as a person's would. Nothing it says is
/// written anywhere but the room's kept lines (no row, no ledger). One caller at a time: its loop.
/// </summary>
internal sealed class LoDeSieuTocBotChatter
{
    /// <summary>Between two idle lines at the evening's peak: this, and up to as much again — longer as the room thins.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(8);

    /// <summary>The names in the room are worked out again this often.</summary>
    public static readonly TimeSpan PresentEvery = TimeSpan.FromSeconds(10);

    /// <summary>A name that said an idle word says another no sooner than this.</summary>
    public static readonly TimeSpan IdleRest = TimeSpan.FromMinutes(5);

    /// <summary>The calls a stream's draw may get.</summary>
    public const int CallsPerDraw = 2;

    /// <summary>How likely each of a draw's calls is at the evening's peak (per cent), scaled by the room's fullness.</summary>
    public const int CallChance = 60;

    /// <summary>How often a name whose call was shown says how it did (per cent).</summary>
    public const int ReactionChance = 60;

    /// <summary>How often a shown sheet gets a line read off it (per cent).</summary>
    public const int ResultChance = 50;

    /// <summary>The most lines the bucket holds after a quiet while (Tài Xỉu's).</summary>
    private const int MaxBurst = 5;

    // The least share of the peak the idle words are spaced by: the small hours' room (BotAudience: 0.28) talks about a
    // quarter as often as the evening's.
    private const double LeastFullness = 0.25;

    // When in a draw's open window its calls come: from this after it opens, to this before it closes.
    private static readonly TimeSpan CallAfterOpen = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CallBeforeClose = TimeSpan.FromSeconds(6);

    // How long after a sheet is shown a reaction and a result line come: at least, at most.
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));
    private static readonly (TimeSpan Least, TimeSpan Most) ResultDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));

    private readonly Action<string, string> _tell;
    private readonly LoDeSieuTocBotOptions _options;
    private readonly LoDeSieuTocOptions _game;
    private readonly BusinessCalendar _calendar;
    private readonly CrowdTimeline _uses;
    private readonly Random _random;
    private readonly IBotKnobs? _knobs;

    // A draw whose calls were told and not yet shown is forgotten this long after it closed: its sheet never came to this host.
    private static readonly TimeSpan ForgetAfter = TimeSpan.FromMinutes(1);

    private readonly List<Line> _waiting = [];
    private readonly Dictionary<string, string> _planned = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Stream, string Draw), CalledDraw> _called = [];
    private readonly Dictionary<long, DateTimeOffset> _idledAt = [];
    private IReadOnlyList<CrowdIdentity> _identities = [];
    private Dictionary<long, LoDeCrowdName> _names = [];
    private (DateTimeOffset At, IReadOnlyList<LoDeCrowdName> Names)? _present;
    private DateTimeOffset? _nextIdleAt;
    private DateTimeOffset? _filledAt;
    private double _tokens;

    /// <param name="knobs">The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.</param>
    public LoDeSieuTocBotChatter(
        LoDeChatRoom room, LoDeSieuTocBotOptions options, LoDeSieuTocOptions game, BusinessCalendar calendar, CrowdTimeline uses, IBotKnobs knobs)
        : this((room ?? throw new ArgumentNullException(nameof(room))).Tell, options, game, calendar, uses, Random.Shared, knobs)
    {
    }

    /// <param name="tell">Where a line goes: the room's <see cref="LoDeChatRoom.Tell"/> (from user, text).</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal LoDeSieuTocBotChatter(
        Action<string, string> tell,
        LoDeSieuTocBotOptions options,
        LoDeSieuTocOptions game,
        BusinessCalendar calendar,
        CrowdTimeline uses,
        Random random,
        IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(tell);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(random);
        _tell = tell;
        _options = options;
        _game = game;
        _calendar = calendar;
        _uses = uses;
        _random = random;
        _knobs = knobs;
    }

    /// <summary>
    /// Whether the room's names talk: the bot settings' switch, or the option's — read at each tick, so the chat goes on and off live — and
    /// the game showing its bots.
    /// </summary>
    public bool On => Knobs() is { } knobs ? (knobs.ChatOn ?? _options.ChatEnabled) && knobs.Visible : _options.ChatEnabled;

    /// <summary>The chat is on and the bot layer gives the game no guest (no Crowd:Uses:303:Guests line): nobody talks — the startup says so.</summary>
    public bool Nameless => On && _uses.Of(LoDeSieuTocOptions.GameId) is not { Guests.Size: > 0 };

    /// <summary>The crowd's names as read now (<see cref="LoDeHistoryStore.ReadCrowdNamesAsync"/>).</summary>
    public void Know(IReadOnlyList<LoDeCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _identities = [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))];
        _names = names.ToDictionary(name => name.PlayerId);
        _present = null;
    }

    /// <summary>
    /// A tick of the loop at <paramref name="now"/>: each stream's open draw gets its calls planned once, the lines whose
    /// moment came are told — a speaker still in the room, the room's budget allowing — and an idle word when its time came.
    /// </summary>
    public void Tick(DateTimeOffset now)
    {
        if (!On)
        {
            return;
        }

        var present = Present(now);
        var knobs = Knobs();
        var fullness = Math.Max(LeastFullness, BotAudience.Fullness(LoDeSieuTocOptions.GameId, now, _calendar.TimeZone, knobs));
        foreach (var stream in _game.Streams)
        {
            PlanCalls(stream, now, present, fullness);
        }

        var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
        _waiting.RemoveAll(line => line.DueAt <= now);
        if (IdleLine(present, now, fullness) is { } idle)
        {
            due.Add(idle);
        }

        // A speaker is checked against the room as it is now: the names worked out up to PresentEvery ago may have gone.
        var inRoom = due.Count == 0
            ? []
            : CrowdNames.InUse(_identities, LoDeSieuTocOptions.GameId, CrowdUseKind.Guests, now, _uses, _calendar).Select(identity => identity.Id).ToHashSet();
        foreach (var line in due)
        {
            // A call told once its draw closed would call nothing: dropped, with its reaction.
            if (line.Call is { } called && now >= called.ClosesAt)
            {
                continue;
            }

            if (!inRoom.Contains(line.Speaker) || !TakeToken(now, knobs))
            {
                continue;
            }

            _tell(_names[line.Speaker].DisplayName, line.Text);
            if (line.Call is { } told)
            {
                var key = (told.Stream, told.Draw);
                if (!_called.TryGetValue(key, out var draw))
                {
                    _called[key] = draw = new CalledDraw(told.ClosesAt, []);
                }

                draw.Calls.Add((line.Speaker, told.Call));
            }
        }

        Forget(now);
    }

    /// <summary>
    /// Draw <paramref name="drawKey"/> of <paramref name="stream"/> was shown (the end of its reveal window) with
    /// <paramref name="sheet"/>: the names that called it and are still in the room may say how their call did on it, and a
    /// name may read a number off it — each a moment later.
    /// </summary>
    public void Revealed(LoDeSieuTocStream stream, string drawKey, PrizeSheet sheet, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(drawKey);
        ArgumentNullException.ThrowIfNull(sheet);
        if (!On)
        {
            return;
        }

        var present = Present(now);
        var inRoom = present.Select(name => name.PlayerId).ToHashSet();
        if (_called.Remove((stream.Key, drawKey), out var draw))
        {
            foreach (var (speaker, call) in draw.Calls)
            {
                if (inRoom.Contains(speaker) && _random.Next(100) < ReactionChance)
                {
                    var text = LoDeChatComposer.Reaction(call, LoDeChatComposer.OutcomeOf(call, sheet), _random);
                    _waiting.Add(new Line(now + Delay(ReactionDelay), speaker, text, null));
                }
            }
        }

        if (present.Count > 0 && _random.Next(100) < ResultChance)
        {
            var reader = present[_random.Next(present.Count)];
            _waiting.Add(new Line(now + Delay(ResultDelay), reader.PlayerId, LoDeChatComposer.Result(sheet, TagOf(stream), _random), null));
        }
    }

    // The names in the room at now, worked out again every PresentEvery.
    private IReadOnlyList<LoDeCrowdName> Present(DateTimeOffset now)
    {
        if (_present is { } present && now - present.At < PresentEvery && now >= present.At)
        {
            return present.Names;
        }

        var names = (IReadOnlyList<LoDeCrowdName>)[.. CrowdNames.InUse(_identities, LoDeSieuTocOptions.GameId, CrowdUseKind.Guests, now, _uses, _calendar)
            .Select(identity => _names[identity.Id])];
        _present = (now, names);
        return names;
    }

    // A stream's open draw gets its calls planned once: up to CallsPerDraw names, each at a moment of the draw's open window.
    private void PlanCalls(LoDeSieuTocStream stream, DateTimeOffset now, IReadOnlyList<LoDeCrowdName> present, double fullness)
    {
        var open = stream.Schedule.OpenAt(_calendar, now);
        if (_planned.GetValueOrDefault(stream.Key) == open.Key)
        {
            return;
        }

        _planned[stream.Key] = open.Key;
        var from = open.ClosesAt - stream.Schedule.Period + CallAfterOpen;
        from = from > now ? from : now;
        var to = open.ClosesAt - CallBeforeClose;
        if (to <= from || present.Count == 0)
        {
            return;
        }

        var callers = new HashSet<long>();
        for (var slot = 0; slot < CallsPerDraw; slot++)
        {
            var speaker = present[_random.Next(present.Count)];
            if (_random.Next(100) >= CallChance * fullness || !callers.Add(speaker.PlayerId))
            {
                continue;
            }

            var call = LoDeChatComposer.DrawCall(_random);
            var text = LoDeChatComposer.Call(call, TagOf(stream), Slang(speaker.PlayerId), _random);
            _waiting.Add(new Line(from + ((to - from) * _random.NextDouble()), speaker.PlayerId, text, new Called(stream.Key, open.Key, open.ClosesAt, call)));
        }
    }

    // An idle word when its time came, by a name in the room that has not said one for a while.
    private Line? IdleLine(IReadOnlyList<LoDeCrowdName> present, DateTimeOffset now, double fullness)
    {
        if (_nextIdleAt is not { } idleAt)
        {
            _nextIdleAt = now + IdleGap(fullness);
            return null;
        }

        if (now < idleAt)
        {
            return null;
        }

        _nextIdleAt = now + IdleGap(fullness);
        var quiet = present.Where(name => !_idledAt.TryGetValue(name.PlayerId, out var at) || now - at >= IdleRest).ToList();
        if (quiet.Count == 0)
        {
            return null;
        }

        var speaker = quiet[_random.Next(quiet.Count)];
        _idledAt[speaker.PlayerId] = now;
        return new Line(now, speaker.PlayerId, LoDeChatComposer.Idle(Slang(speaker.PlayerId), _random), null);
    }

    // The calls of draws whose sheet never came (the loop could not read it), and the idle words long said, are forgotten.
    private void Forget(DateTimeOffset now)
    {
        foreach (var key in _called.Where(draw => now - draw.Value.ClosesAt >= ForgetAfter).Select(draw => draw.Key).ToList())
        {
            _called.Remove(key);
        }

        foreach (var id in _idledAt.Where(idled => now - idled.Value >= IdleRest).Select(idled => idled.Key).ToList())
        {
            _idledAt.Remove(id);
        }
    }

    // The room's budget: ChatPerMinute lines a minute — the bot settings' lines an hour, or the option's — a burst of at most MaxBurst after
    // a quiet while, refilled on the clock.
    private bool TakeToken(DateTimeOffset now, BotGameSettings? knobs)
    {
        double perMinute = knobs?.ChatPerHour is { } perHour ? perHour / 60.0 : _options.ChatPerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp(perMinute, 1, MaxBurst);
        _tokens = _filledAt is { } filledAt
            ? Math.Min(burst, _tokens + (Math.Max(0, (now - filledAt).TotalSeconds) * perMinute / 60.0))
            : burst;
        _filledAt = now;
        if (_tokens < 1)
        {
            return false;
        }

        _tokens -= 1;
        return true;
    }

    // How a stream is tagged in a line: the one-minute stream mostly not at all, the others always — players say "3p", "5p".
    private string TagOf(LoDeSieuTocStream stream) => stream.Id switch
    {
        60 => _random.Next(100) < 25 ? "1p " : "",
        _ => $"{stream.Id / 60}p ",
    };

    // Whether a line of this name reaches for slang — its tier's way (BotPersonas.SlangChance).
    private bool Slang(long playerId) => _random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(playerId));

    private TimeSpan IdleGap(double fullness) => IdleEvery * (1 + _random.NextDouble()) / fullness;

    private BotGameSettings? Knobs() => _knobs?.Now(LoDeSieuTocOptions.GameId);

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    /// <summary>A call told at <see cref="ClosesAt"/> or later would call a closed draw.</summary>
    private sealed record Called(string Stream, string Draw, DateTimeOffset ClosesAt, LoDeCall Call);

    /// <summary>A draw's calls that were told, waiting for its sheet.</summary>
    private sealed record CalledDraw(DateTimeOffset ClosesAt, List<(long Speaker, LoDeCall Call)> Calls);

    /// <summary>A line to tell at <see cref="DueAt"/>; a call carries what it called, for its reaction.</summary>
    private sealed record Line(DateTimeOffset DueAt, long Speaker, string Text, Called? Call);
}
