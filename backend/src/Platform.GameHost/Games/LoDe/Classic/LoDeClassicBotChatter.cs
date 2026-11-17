using Games.LoDe;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>A station on sale now, as the bots call it: its draw of <see cref="Day"/>, on sale until <see cref="ClosesAt"/>.</summary>
internal sealed record SaleStation(LoDeStation Station, DateOnly Day, DateTimeOffset ClosesAt);

/// <summary>
/// The crowd's names talk in Lô Đề's chat room (gid 302; docs/THIET-KE-LO-DE.md §19; owner 2026-10-29: "Chưa có chat ảo") —
/// Lô Đề Nhanh's chatter (<see cref="SieuToc.LoDeSieuTocBotChatter"/>) on the state lottery's calendar. The room is each host's
/// own (<see cref="LoDeChatRoom"/>), so this runs on EVERY host from its own loop (<see cref="LoDeClassicBotChatterLoop"/>),
/// on with nobody in the room; its names are those <see cref="CrowdNames"/> gives game 302 as its guests now
/// (Crowd:Uses:302:Guests), a name in ONE place at a time.
/// <list type="bullet">
/// <item><b>A call</b>: every <see cref="CallEvery"/> or so at the evening's peak — more often in the hour and a half before a
///   cutoff, more seldom as the room thins —, a name calls what it would play on a station on sale (the North's most), a kind
///   that station's catalog sells (<see cref="LoDeChatComposer.DrawCall"/>; never three digits on a southern one).</item>
/// <item><b>A reaction</b>: once a station's sheet is kept, a name that called it says how its call did on that sheet — by the
///   game's own rules (<see cref="LoDeChatComposer.OutcomeOf"/>), never what did not happen.</item>
/// <item><b>A result</b>: now and then a name reads a number off the sheet just kept, its station named ("Bình Định đề về 02").</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so at the peak, a name says something about nothing — Lô Đề's words.</item>
/// </list>
/// The room gets at most <see cref="LoDeClassicBotOptions.ChatPerMinute"/> lines a minute, a burst of five; nothing it says is
/// written anywhere but the room's kept lines (no row, no ledger). One caller at a time: its loop.
/// </summary>
internal sealed class LoDeClassicBotChatter
{
    /// <summary>Between two calls at the evening's peak: this, and up to as much again — longer as the room thins.</summary>
    public static readonly TimeSpan CallEvery = TimeSpan.FromSeconds(20);

    /// <summary>Between two idle lines at the evening's peak: this, and up to as much again — longer as the room thins.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(12);

    /// <summary>The names in the room are worked out again this often.</summary>
    public static readonly TimeSpan PresentEvery = TimeSpan.FromSeconds(10);

    /// <summary>A name that said an idle word says another no sooner than this.</summary>
    public static readonly TimeSpan IdleRest = TimeSpan.FromMinutes(5);

    /// <summary>A cutoff this near makes the calls come <see cref="Heat"/> times as often: the last of the sale.</summary>
    public static readonly TimeSpan HotBefore = TimeSpan.FromMinutes(90);

    /// <summary>How much more often the calls come near a cutoff.</summary>
    public const double Heat = 2.5;

    /// <summary>How often a name whose call was on a kept station says how it did (per cent).</summary>
    public const int ReactionChance = 60;

    /// <summary>How often a kept sheet gets a line read off it (per cent).</summary>
    public const int ResultChance = 50;

    /// <summary>How much likelier a call is on the North than on any other station: the game's most played.</summary>
    public const int NorthWeight = 3;

    /// <summary>Lô Đề's idle words: its stations and its evening, never a stream of minutes nor a claim about a board.</summary>
    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "nay đánh con gì ae", "xin số ae", "ae nuôi con gì", "hóng kết quả", "chơi nhẹ thôi", "vui là chính",
        "nuôi số mệt ghê", "đánh đều tay thôi", "nay máu phết", "xin vía ae", "ai chỉ số với", "soi cầu mỏi mắt", "ae ơi", "alo",
        "hóng", "kkk", ":D", "=))", "lai rai thôi", "về bờ chưa ae", "nay đỏ không ae", "tính đề tính lô", "nay cầu khó ghê",
        "ghi số đi ae", "chiều nay đánh miền nam không", "hóng miền bắc tối nay", "đài nào đẹp ae", "nay đánh đài nào ae",
        "chờ 6h15 thôi", "miền trung nay sao ae", "mai đánh tiếp", "ae soi cầu mb chưa", "nay theo đề hay lô",
    ];

    /// <summary>The most lines the bucket holds after a quiet while (Tài Xỉu's).</summary>
    private const int MaxBurst = 5;

    // The least share of the peak the calls and idle words are spaced by: the small hours' room talks about a quarter as often.
    private const double LeastFullness = 0.25;

    // How long after a sheet is kept a reaction and a result line come: at least, at most.
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(8));
    private static readonly (TimeSpan Least, TimeSpan Most) ResultDelay = (TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10));

    private readonly Action<string, string> _tell;
    private readonly LoDeClassicBotOptions _options;
    private readonly BusinessCalendar _calendar;
    private readonly CrowdTimeline _uses;
    private readonly Random _random;
    private readonly IBotKnobs? _knobs;

    private readonly List<Line> _waiting = [];
    private readonly Dictionary<(string Station, DateOnly Day), List<(long Speaker, LoDeCall Call)>> _called = [];
    private readonly Dictionary<long, DateTimeOffset> _idledAt = [];
    private IReadOnlyList<CrowdIdentity> _identities = [];
    private Dictionary<long, LoDeCrowdName> _names = [];
    private (DateTimeOffset At, IReadOnlyList<LoDeCrowdName> Names)? _present;
    private DateTimeOffset? _nextCallAt;
    private DateTimeOffset? _nextIdleAt;
    private DateTimeOffset? _filledAt;
    private double _tokens;

    /// <param name="knobs">The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): where they say nothing, the options.</param>
    public LoDeClassicBotChatter(LoDeChatRoom room, LoDeClassicBotOptions options, BusinessCalendar calendar, CrowdTimeline uses, IBotKnobs knobs)
        : this((room ?? throw new ArgumentNullException(nameof(room))).Tell, options, calendar, uses, Random.Shared, knobs)
    {
    }

    /// <param name="tell">Where a line goes: the room's <see cref="LoDeChatRoom.Tell"/> (from user, text).</param>
    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal LoDeClassicBotChatter(
        Action<string, string> tell, LoDeClassicBotOptions options, BusinessCalendar calendar, CrowdTimeline uses, Random random, IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(tell);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(random);
        _tell = tell;
        _options = options;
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

    /// <summary>The chat is on and the bot layer gives the game no guest (no Crowd:Uses:302:Guests line): nobody talks — the startup says so.</summary>
    public bool Nameless => On && _uses.Of(LoDeClassicOptions.GameId) is not { Guests.Size: > 0 };

    /// <summary>The crowd's names as read now (<see cref="LoDeHistoryStore.ReadCrowdNamesAsync"/>).</summary>
    public void Know(IReadOnlyList<LoDeCrowdName> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        _identities = [.. names.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))];
        _names = names.ToDictionary(name => name.PlayerId);
        _present = null;
    }

    /// <summary>
    /// A tick of the loop at <paramref name="now"/>, <paramref name="onSale"/> the stations on sale now: a call when its time
    /// came, the lines whose moment came — a speaker still in the room, the room's budget allowing — and an idle word.
    /// </summary>
    public void Tick(DateTimeOffset now, IReadOnlyList<SaleStation> onSale)
    {
        ArgumentNullException.ThrowIfNull(onSale);
        if (!On)
        {
            return;
        }

        var present = Present(now);
        var knobs = Knobs();
        var fullness = Math.Max(LeastFullness, BotAudience.Fullness(LoDeClassicOptions.GameId, now, _calendar.TimeZone, knobs));
        if (CallLine(present, onSale, now, fullness) is { } call)
        {
            _waiting.Add(call);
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
            : CrowdNames.InUse(_identities, LoDeClassicOptions.GameId, CrowdUseKind.Guests, now, _uses, _calendar).Select(identity => identity.Id).ToHashSet();
        foreach (var line in due)
        {
            // A call told once its station's sale ended would call a closed draw: dropped, with its reaction.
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
                var key = (told.Station, told.Day);
                if (!_called.TryGetValue(key, out var calls))
                {
                    _called[key] = calls = [];
                }

                calls.Add((line.Speaker, told.What));
            }
        }

        Forget(now);
    }

    /// <summary>
    /// <paramref name="station"/>'s sheet of <paramref name="day"/> was kept (<paramref name="sheet"/>): the names that called it
    /// and are still in the room may say how their call did on it, and a name may read a number off it — each a moment later.
    /// </summary>
    public void Kept(LoDeStation station, DateOnly day, PrizeSheet sheet, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(sheet);
        if (!On)
        {
            return;
        }

        var present = Present(now);
        var inRoom = present.Select(name => name.PlayerId).ToHashSet();
        if (_called.Remove((station.Code, day), out var calls))
        {
            foreach (var (speaker, call) in calls)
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
            _waiting.Add(new Line(now + Delay(ResultDelay), reader.PlayerId, LoDeChatComposer.Result(sheet, TagOf(station), _random), null));
        }
    }

    // The names in the room at now, worked out again every PresentEvery.
    private IReadOnlyList<LoDeCrowdName> Present(DateTimeOffset now)
    {
        if (_present is { } present && now - present.At < PresentEvery && now >= present.At)
        {
            return present.Names;
        }

        var names = (IReadOnlyList<LoDeCrowdName>)[.. CrowdNames.InUse(_identities, LoDeClassicOptions.GameId, CrowdUseKind.Guests, now, _uses, _calendar)
            .Select(identity => _names[identity.Id])];
        _present = (now, names);
        return names;
    }

    // A call when its time came: a name in the room, a station on sale (the North the likeliest), a kind it sells.
    private Line? CallLine(IReadOnlyList<LoDeCrowdName> present, IReadOnlyList<SaleStation> onSale, DateTimeOffset now, double fullness)
    {
        var open = onSale.Where(sale => now < sale.ClosesAt).ToList();
        var hot = open.Any(sale => sale.ClosesAt - now <= HotBefore);
        if (_nextCallAt is not { } callAt)
        {
            _nextCallAt = now + CallGap(fullness, hot);
            return null;
        }

        if (now < callAt)
        {
            return null;
        }

        _nextCallAt = now + CallGap(fullness, hot);
        if (present.Count == 0 || open.Count == 0)
        {
            return null;
        }

        var sale = PickStation(open);
        var call = LoDeChatComposer.DrawCall(_random);
        // The South sells no three digits (HOP-DONG-LO-DE.md §3.4, L5): a call it could not take is drawn again.
        while (sale.Station.Region == Region.South && call.Kind == BetKind.Special3)
        {
            call = LoDeChatComposer.DrawCall(_random);
        }

        var speaker = present[_random.Next(present.Count)];
        var text = LoDeChatComposer.Call(call, TagOf(sale.Station), Slang(speaker.PlayerId), _random);
        return new Line(now, speaker.PlayerId, text, new Called(sale.Station.Code, sale.Day, sale.ClosesAt, call));
    }

    private SaleStation PickStation(List<SaleStation> open)
    {
        var weights = open.Select(sale => sale.Station.Region == Region.North ? NorthWeight : 1).ToList();
        var roll = _random.Next(weights.Sum());
        for (var i = 0; i < open.Count; i++)
        {
            if ((roll -= weights[i]) < 0)
            {
                return open[i];
            }
        }

        return open[^1];
    }

    // An idle word when its time came, by a name in the room that has not said one for a while.
    private Line? IdleLine(IReadOnlyList<LoDeCrowdName> present, DateTimeOffset now, double fullness)
    {
        if (_nextIdleAt is not { } idleAt)
        {
            _nextIdleAt = now + Gap(IdleEvery, fullness);
            return null;
        }

        if (now < idleAt)
        {
            return null;
        }

        _nextIdleAt = now + Gap(IdleEvery, fullness);
        var quiet = present.Where(name => !_idledAt.TryGetValue(name.PlayerId, out var at) || now - at >= IdleRest).ToList();
        if (quiet.Count == 0)
        {
            return null;
        }

        var speaker = quiet[_random.Next(quiet.Count)];
        _idledAt[speaker.PlayerId] = now;
        return new Line(now, speaker.PlayerId, LoDeChatComposer.Idle(IdleWords, Slang(speaker.PlayerId), _random), null);
    }

    // The calls of days gone by (their sheet never came to this host), and the idle words long said, are forgotten.
    private void Forget(DateTimeOffset now)
    {
        var today = _calendar.BusinessDayOf(now);
        foreach (var key in _called.Keys.Where(key => key.Day < today.AddDays(-1)).ToList())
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

    // How a station is named in a line: the North as players shorten it, any other by its own name.
    private string TagOf(LoDeStation station) => station.Region == Region.North
        ? _random.Next(3) switch { 0 => "MB ", 1 => "miền bắc ", _ => "" }
        : station.Name + " ";

    // Whether a line of this name reaches for slang — its tier's way (BotPersonas.SlangChance).
    private bool Slang(long playerId) => _random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(playerId));

    private TimeSpan CallGap(double fullness, bool hot) => Gap(CallEvery, fullness) / (hot ? Heat : 1);

    private TimeSpan Gap(TimeSpan every, double fullness) => every * (1 + _random.NextDouble()) / fullness;

    private BotGameSettings? Knobs() => _knobs?.Now(LoDeClassicOptions.GameId);

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * _random.NextDouble());

    /// <summary>A call told at <see cref="ClosesAt"/> or later would call a closed draw.</summary>
    private sealed record Called(string Station, DateOnly Day, DateTimeOffset ClosesAt, LoDeCall What);

    /// <summary>A line to tell at <see cref="DueAt"/>; a call carries what it called, for its reaction.</summary>
    private sealed record Line(DateTimeOffset DueAt, long Speaker, string Text, Called? Call);
}
