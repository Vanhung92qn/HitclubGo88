using System.Globalization;
using Games.Volta;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta;

/// <summary>
/// What a guest of a Volta page's virtual table says in its chat (docs/THIET-KE-VOLTA.md §B.3.5; the owner's standard of 2026-11-16 for the live
/// pages): a call of the side it just put its chip on — by the team's name or "nhà"/"khách" —, its reaction to the match's real result, the hour's
/// words, the board as the page shows it, the crude slang the owner approved for the sandbox. Volta has no dealer and no tip: never a word to one,
/// never the word "dealer". The page draws a line as plain text, its surrogate pairs removed (r002/VoltaChatItemView.ts:68-80): no emoji, no
/// emotion code. Pure: the random source is given.
/// </summary>
internal static class VoltaChatComposer
{
    /// <summary>The longest line a guest says: a person types short, well inside the page's box of 50.</summary>
    public const int MostLength = 40;

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude slang is used (per cent).</summary>
    private const int SlangShare = 45;

    // A call: {0} the team's name, the side's own word in the others.
    private static readonly string[] HomeCalls =
        ["{0}", "theo {0}", "vào {0}", "{0} thắng", "{0} ăn chắc", "ôm nhà", "nhà đi", "đội nhà phát này", "vào nhà nhé ae", "nhà ăn"];

    private static readonly string[] AwayCalls =
        ["{0}", "theo {0}", "vào {0}", "{0} thắng", "{0} húp", "ôm khách", "khách đi", "đội khách thôi", "vào khách nhé ae", "khách ăn"];

    private static readonly string[] Won = ["ăn rồi", "về bờ", "ngon", "húp", "đẹp quá", "trúng rồi ae", "ăn trận này", "bàn vàng đẹp", "ngon lành"];
    private static readonly string[] Lost = ["tạch", "thua rồi", "cay thật", "xui quá", "đen vãi", "mất trận này", "gỡ trận sau", "suýt nữa"];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type. Crude but a Vietnamese chat's cửa miệng.
    private static readonly string[] WonSlang = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "bú rồi ae"];
    private static readonly string[] LostSlang = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlang = ["vãi", "dcm", "căng vl", "máu vl", "vl", "gắt vl", "ghê dcm", "trận này gắt vl"];

    private static readonly string[] IdleWords =
    [
        "trận này căng", "bàn thắng vàng hồi hộp ghê", "ae theo đội nào", "soi cầu tí", "trận sau vào mạnh", "nay cầu khó", "ai húp trận trước",
        "đá nhanh thật", "xem trận cho vui", "bóng ảo mà căng", "đánh nhỏ thôi ae", "trận này đoán khó",
    ];

    // The hour's own words (a guest knows the time of day); the night's only at night.
    private static readonly string[] Morning = ["chào buổi sáng ae", "sáng sớm đã vào", "cafe sáng xem bóng", "sáng nay vào nhẹ", "mới ngủ dậy"];
    private static readonly string[] Noon = ["trưa rồi ae", "ăn trưa chưa ae", "nghỉ trưa xem tí", "giờ nghỉ trưa"];
    private static readonly string[] Afternoon = ["chiều rồi ae", "chiều chơi tí", "tan làm vào xem", "chiều buồn vào đây"];
    private static readonly string[] Evening = ["tối rồi vào kiếm tí", "ăn tối xong vào", "tối chơi vài trận", "tối nay đông vui"];
    private static readonly string[] LateNight = ["khuya rồi ae", "ai còn thức ko", "mất ngủ vào xem bóng", "thức khuya vãi", "đêm khuya cầu khó"];

    // The board as the page shows it (VoltaRoad): said only of a run, a break or a back-and-forth that is really there. {0} the side, {1} the other.
    private static readonly string[] FollowStreak = ["theo bệt {0}", "ôm bệt {0} thôi", "{0} tiếp", "bệt {0} còn dài", "{0} về liên tục"];
    private static readonly string[] BreakStreak = ["sắp đảo rồi", "bẻ cầu thôi", "bệt dài quá sắp gãy", "đánh ngược {1} đi"];
    private static readonly string[] JustBroke = ["gãy cầu rồi", "bệt gãy rồi ae", "đảo cầu rồi"];
    private static readonly string[] OneByOne = ["cầu 1-1 đẹp", "đang 1-1 kìa", "theo 1-1 thôi", "nhà khách xen nhau"];

    // The word a guest's line never has (the owner, 2026-11-16).
    private const string DealerWord = "dealer";

    /// <summary>A call of <paramref name="side"/> on the match of <paramref name="team"/> (the side's team), or none that fits.</summary>
    public static string? Call(VoltaGate side, string team, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var pool = side == VoltaGate.Home ? HomeCalls : AwayCalls;
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(pool, random), team));
    }

    public static string? Reaction(bool won, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return slang && random.Next(100) < SlangShare
            ? Fitting(() => Pick(won ? WonSlang : LostSlang, random))
            : Fitting(() => Pick(won ? Won : Lost, random));
    }

    /// <summary>An idle word: the hour's own now and then, the game's otherwise; the night's words (who is still awake…) only at night.</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < SlangShare)
        {
            return Fitting(() => Pick(IdleSlang, random));
        }

        return random.Next(100) < 40 ? Fitting(() => Pick(HourWords(part), random)) : Fitting(() => Pick(IdleWords, random));
    }

    /// <summary>The hour's own words.</summary>
    public static IReadOnlyList<string> HourWords(DayPart part) => part switch
    {
        DayPart.Morning => Morning,
        DayPart.Noon => Noon,
        DayPart.Afternoon => Afternoon,
        DayPart.Evening => Evening,
        _ => LateNight,
    };

    /// <summary>A read of the board, or none when it has nothing to read.</summary>
    public static string? Road(VoltaRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        if (road.Streak is { } side)
        {
            var pool = road.Length >= VoltaRoad.LongStreak && random.Next(2) == 0 ? BreakStreak : FollowStreak;
            return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(pool, random), Word(side), Word(Other(side))));
        }

        if (road.JustBroke)
        {
            return Fitting(() => Pick(JustBroke, random));
        }

        return road.OneByOne ? Fitting(() => Pick(OneByOne, random)) : null;
    }

    /// <summary>Whether the page shows <paramref name="line"/> as written: short, on one line, no character it removes, never "dealer".</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength && !line.Any(character => char.IsSurrogate(character) || char.IsControl(character))
            && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase);
    }

    private static string Word(VoltaGate side) => side == VoltaGate.Home ? "nhà" : "khách";

    private static VoltaGate Other(VoltaGate side) => side == VoltaGate.Home ? VoltaGate.Away : VoltaGate.Home;

    private static string? Fitting(Func<string> draw)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (draw() is var line && Fits(line))
            {
                return line;
            }
        }

        return null;
    }

    private static string Pick(IReadOnlyList<string> pool, Random random) => pool[random.Next(pool.Count)];
}

/// <summary>
/// The board of a Volta page as it shows it (the mirror's results, newest first): the run of a side at its head, whether a run just broke,
/// whether it goes back and forth. Pure and truthful — a player reading the same history sees the same (CLAUDE.md rule 17).
/// </summary>
internal sealed record VoltaRoad(VoltaGate? Streak, int Length, bool JustBroke, bool OneByOne)
{
    /// <summary>The shortest run a guest calls a run (bệt).</summary>
    public const int LeastStreak = 4;

    /// <summary>A run this long draws "it will break" as often as "follow it".</summary>
    public const int LongStreak = 6;

    public static VoltaRoad None { get; } = new(null, 0, false, false);

    /// <summary>The road of <paramref name="newestFirst"/> results (stored strings); a string that is no result ends what is read.</summary>
    public static VoltaRoad Of(IReadOnlyList<string> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var sides = new List<VoltaGate>();
        foreach (var raw in newestFirst)
        {
            if (VoltaResult.TryRead(raw) is not { } result)
            {
                break;
            }

            sides.Add(result.Winner);
        }

        if (sides.Count == 0)
        {
            return None;
        }

        var run = 1;
        while (run < sides.Count && sides[run] == sides[0])
        {
            run++;
        }

        // A run just broke: the newest is alone, and the run before it was a run.
        var previous = 0;
        if (run == 1)
        {
            previous = 1;
            while (1 + previous < sides.Count && sides[1 + previous] == sides[1])
            {
                previous++;
            }
        }

        var alternating = sides.Count >= LeastStreak;
        for (var i = 1; i < Math.Min(sides.Count, LeastStreak); i++)
        {
            alternating &= sides[i] != sides[i - 1];
        }

        return new VoltaRoad(run >= LeastStreak ? sides[0] : null, run >= LeastStreak ? run : 0, run == 1 && previous >= LeastStreak, alternating);
    }
}

/// <summary>A line a guest says now: its name at the page and its words.</summary>
internal readonly record struct VoltaGuestLine(string Name, string Text);

/// <summary>
/// What the guests' chat sees at one turn: the time, the part of the day, the table as this host reads it, the match our round is on (its teams),
/// the plan of our round, the guests of that plan and those at the page now (names only), and the recent results the page shows (newest first).
/// </summary>
internal sealed record VoltaChatSight(
    DateTimeOffset Now,
    DayPart Part,
    LiveTableRead? Table,
    (string Home, string Away)? Teams,
    VoltaVirtualRound? Plan,
    IReadOnlyList<VoltaGuest> RoundGuests,
    IReadOnlyList<VoltaGuest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of a Volta page's virtual table talk, and what they say: asked once a turn, it answers the lines to tell. It reads only what every
/// page was shown — the plan's chips, the match's result, the results history — and claims nothing a player could see is false: a call names the side
/// its guest just put its chip on; a road read is of the board the page shows; a reaction is by the rules on the match's real result.
/// <list type="bullet">
/// <item><b>A call / road read</b>: at a guest's chip, or once a round when the board has something to read — said only while betting.</item>
/// <item><b>A reaction</b>: when the result comes, a guest of the round that won or lost says so.</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> to twice that a guest says something.</item>
/// </list>
/// No guest answers another (the owner, 2026-11-16). The lines' ceiling is <see cref="LinesPerMinute"/> a minute with a burst of <see cref="MostBurst"/>.
/// The guests talk whether or not a page is open here unless the bot settings say not to: a page opening is told the room's recent lines. One caller
/// at a time: not thread-safe (its random source with it). The rate is the bot settings' when <paramref name="knobs"/> gives it, read each turn.
/// </summary>
internal sealed class VoltaChatPace(ILiveRules rules, int linesPerMinute, Random random, Func<BotGameSettings?>? knobs = null)
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while.</summary>
    public const int MostBurst = 5;

    /// <summary>How often a guest calls its side at its chip (per mille).</summary>
    public const int CallChance = 60;

    /// <summary>How often a round whose board has something to read has a guest read it (per mille).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 50;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));

    /// <summary>
    /// How long a guest's words are not said again in the room: the pools are small (four evening lines), and three guests saying "tối chơi vài
    /// trận" within seconds is a machine (seen on the real client, 2026-11-18). A time, not a count of lines: with a count, a room whose few
    /// lines all sat in it would never say one again — nothing new, so nothing ever left it.
    /// </summary>
    public static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(3);

    /// <summary>How many times an idle line is drawn again when it was said lately.</summary>
    private const int IdleDraws = 3;

    private readonly List<Waiting> _waiting = [];
    private readonly Queue<(string Text, DateTimeOffset At)> _recent = new();
    private readonly HashSet<string> _recentTexts = new(StringComparer.Ordinal);
    private readonly HashSet<long> _called = [];
    private long _callRound = -1;
    private long _roadRound = -1;
    private long _unrevealedRound = -1;
    private long _reactionRound = -1;
    private double _tokens = MostBurst;
    private DateTimeOffset? _refilledAt;
    private DateTimeOffset? _nextIdle;
    private BotGameSettings? _knobs;

    /// <summary>The lines' ceiling a minute.</summary>
    public double LinesPerMinute => LiveBotKnobs.LinesPerMinute(_knobs, linesPerMinute);

    public IReadOnlyList<VoltaGuestLine> Turn(VoltaChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        _knobs = knobs?.Invoke();
        var now = sight.Now;
        Refill(now);
        Forget(now);
        _nextIdle ??= now + Delay((IdleEvery, IdleEvery * 2));
        var round = sight.Table?.Round;
        Calls(sight, round, now);
        Reactions(sight, round, now);
        Idle(sight, now);
        return Due(round, now);
    }

    private void Calls(VoltaChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
    {
        if (round is not { Status: LiveBetRoundStatus.Open } || sight.Plan is not { } plan || plan.SessionId != round.SessionId
            || sight.Teams is not { } teams)
        {
            return;
        }

        if (_callRound != round.Id)
        {
            _callRound = round.Id;
            _called.Clear();
        }

        var elapsed = now - round.OpensAt;
        foreach (var bet in plan.Bets)
        {
            if (bet.At > elapsed || !_called.Add(bet.PlayerId) || elapsed - bet.At > CallFreshness || random.Next(1000) >= CallChance
                || NameOf(sight.RoundGuests, bet.PlayerId) is not { } name)
            {
                continue;
            }

            Wait(now + Delay(CallDelay), name, VoltaChatComposer.Call(bet.Side, bet.Side == VoltaGate.Home ? teams.Home : teams.Away, random), round.Id);
        }

        // Once a round, if the board the page shows has something to read and a guest is there, a guest reads it.
        if (_roadRound != round.Id && sight.AtTable.Count > 0 && random.Next(1000) < RoadReadChance
            && VoltaChatComposer.Road(VoltaRoad.Of(sight.RecentResults), random) is { } text)
        {
            _roadRound = round.Id;
            Wait(now + Delay(CallDelay), sight.AtTable[random.Next(sight.AtTable.Count)].DisplayName, text, round.Id);
        }
        else
        {
            _roadRound = round.Id;
        }
    }

    private void Reactions(VoltaChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
    {
        if (round is null || sight.Plan is not { } plan || plan.SessionId != round.SessionId || sight.Table?.Dealer is not { } dealer
            || dealer.SessionId != round.SessionId)
        {
            return;
        }

        if (!dealer.ResultIn)
        {
            _unrevealedRound = round.Id;
            return;
        }

        if (_unrevealedRound != round.Id || _reactionRound == round.Id)
        {
            return;
        }

        _reactionRound = round.Id;
        if (dealer.ResultRaw is not { } raw || rules.Returns(raw) is not { } returns)
        {
            return;
        }

        foreach (var bet in plan.Bets)
        {
            var won = returns.GetValueOrDefault(VoltaGates.IdOf(bet.Side)) > 0;
            if (random.Next(1000) >= ReactionChance || NameOf(sight.RoundGuests, bet.PlayerId) is not { } name)
            {
                continue;
            }

            Wait(now + Delay(ReactionDelay), name, VoltaChatComposer.Reaction(won, Slang(bet.PlayerId), random), round: null);
        }
    }

    private void Idle(VoltaChatSight sight, DateTimeOffset now)
    {
        if (now < _nextIdle)
        {
            return;
        }

        _nextIdle = now + Delay((IdleEvery, IdleEvery * 2));
        if (sight.AtTable.Count == 0)
        {
            return;
        }

        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        string? text = null;
        for (var draw = 0; draw < IdleDraws && (text is null || SaidLately(text)); draw++)
        {
            text = VoltaChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text is not null && !SaidLately(text) ? text : null, round: null);
    }

    /// <summary>Whether a guest said <paramref name="text"/> within the last <see cref="RecentFor"/>, or one is about to.</summary>
    private bool SaidLately(string text) => _recentTexts.Contains(text) || _waiting.Exists(wait => wait.Text == text);

    private void Remember(string text, DateTimeOffset now)
    {
        _recent.Enqueue((text, now));
        _recentTexts.Add(text);
    }

    private void Forget(DateTimeOffset now)
    {
        while (_recent.TryPeek(out var said) && now - said.At >= RecentFor)
        {
            _recentTexts.Remove(_recent.Dequeue().Text);
        }
    }

    private List<VoltaGuestLine> Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<VoltaGuestLine>();
        for (var i = 0; i < _waiting.Count;)
        {
            var wait = _waiting[i];
            if (wait.DueAt > now)
            {
                i++;
                continue;
            }

            _waiting.RemoveAt(i);
            // A call or a road read is said only while its round still takes bets.
            if (wait.Round is { } called && (round is not { Status: LiveBetRoundStatus.Open } || round.Id != called))
            {
                continue;
            }

            // Never the same words twice within the room's last lines (a call or a reaction too: two guests calling "Portugal về" at once).
            if (_tokens < 1 || _recentTexts.Contains(wait.Text))
            {
                continue;
            }

            _tokens -= 1;
            Remember(wait.Text, now);
            lines.Add(new VoltaGuestLine(wait.Name, wait.Text));
        }

        return lines;
    }

    private void Wait(DateTimeOffset dueAt, string name, string? text, long? round)
    {
        if (text is not null)
        {
            _waiting.Add(new Waiting(dueAt, name, text, round));
        }
    }

    private void Refill(DateTimeOffset now)
    {
        if (_refilledAt is { } last && now > last)
        {
            _tokens = Math.Min(MostBurst, _tokens + ((now - last).TotalMinutes * LinesPerMinute));
        }

        _refilledAt = now;
    }

    private bool Slang(long guestId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * random.NextDouble());

    private static string? NameOf(IReadOnlyList<VoltaGuest> guests, long playerId)
    {
        foreach (var guest in guests)
        {
            if (guest.PlayerId == playerId)
            {
                return guest.DisplayName;
            }
        }

        return null;
    }

    private readonly record struct Waiting(DateTimeOffset DueAt, string Name, string Text, long? Round);
}

/// <summary>
/// The Volta pages' guests talk in their chat rooms on EVERY host: once a second, for each version whose virtual table is on, it shows the version's
/// pace what this host's pages were shown and tells its lines to this host's chat sockets (ILivestreamChat.Tell: the host's memory, no row, no money).
/// The chat goes on and off with the bot settings, second by second. Chat is decoration: nothing it does fails anything else; a failure is logged and
/// the next second goes on.
/// </summary>
internal sealed partial class VoltaBotChatter(
    VoltaCrowd crowd,
    IEnumerable<VoltaBotOptions> versions,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    VoltaVirtualTable table,
    VoltaBoard board,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<VoltaBotChatter> logger,
    IBotKnobs? knobs = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent results the pace reads the board from.</summary>
    private const int RecentResults = 12;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Off with the table (its compose switch), and only for a version with its rules.
        var paces = new Dictionary<short, (VoltaBotOptions Options, VoltaChatPace Pace)>();
        foreach (var version in versions.Where(version => version.Enabled))
        {
            if (catalog.RulesOf(version.GameId) is { } rules)
            {
                // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
                var gameId = version.GameId;
                paces[gameId] = (version, new VoltaChatPace(rules, version.ChatPerMinute, new Random(), () => knobs?.Now(gameId)));
            }
        }

        if (paces.Count == 0)
        {
            return;
        }

        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            foreach (var (gameId, (options, pace)) in paces)
            {
                try
                {
                    var settings = knobs?.Now(gameId);
                    if (!LiveBotKnobs.Chats(settings, options.Enabled, options.ChatOn) || !LiveBotKnobs.Talks(settings, () => chat.IsHeard(gameId)))
                    {
                        continue;
                    }

                    foreach (var line in pace.Turn(SightAt(gameId, time.GetUtcNow())))
                    {
                        chat.Tell(gameId, line.Name, line.Text);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    if (failures.TryWrite(out var heldBack))
                    {
                        ChatFailed(logger, ex, gameId, heldBack);
                    }
                }
            }
        }
    }

    private VoltaChatSight SightAt(short gameId, DateTimeOffset now)
    {
        var view = desk.TableOf(gameId);
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(gameId, round) : null;
        var match = read?.Round is { } ours ? board.ReadOf(gameId).Matches.FirstOrDefault(row => row.EventId == ours.SessionId) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new VoltaChatSight(
            now,
            clock.NowPart(),
            read,
            match is null ? null : (match.Home, match.Away),
            plan,
            read?.Round is { } opened && plan is not null ? crowd.GuestsAt(gameId, opened.OpensAt) : [],
            crowd.GuestsAt(gameId, now),
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Volta (game {GameId}): the bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, short gameId, long heldBack);
}
