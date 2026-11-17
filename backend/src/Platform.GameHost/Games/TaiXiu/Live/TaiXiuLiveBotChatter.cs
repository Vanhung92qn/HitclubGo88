using Games.TaiXiu.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// A line a guest says now: the client shows it under the name (<c>1958 {t, dn, mgs}</c>); or, with <see cref="TipAmount"/>, the guest tips the Dealer —
/// a tip of the room's own look (<c>t: "TIP"</c>), shown only: no wallet, no ledger (owner 2026-11-16).
/// </summary>
internal readonly record struct TaiXiuLiveGuestLine(string DisplayName, string Text, long? TipAmount = null);

/// <summary>
/// The guests of Tài Xỉu Live's virtual table talk (docs/THIET-KE-TAI-XIU-LIVE.md §12; the owner, 2026-11-13: our chat and bot chat; 2026-11-16: "giống
/// người"), Sun Rồng's way (<c>SunRongBotChatter</c>). The table's chat is each host's own, so this runs on every host, driven by its narrator: it is
/// handed what the guests put down, what the result did to them and the road the results drew, and asked at each look what is to be said now.
/// <list type="bullet">
/// <item>Its pace follows the round: thick around a result (reactions, the road, banter), thin in the middle of the betting.</item>
/// <item>Its idle talk keeps the hour (Vietnam's clock, the core's <see cref="ILiveChatClock"/>): "ai còn thức ko" only late at night.</item>
/// <item>It reads the road: "bệt tài" only when Tài really ran four or more, "gãy cầu" only when such a run just broke.</item>
/// <item>A guest now and then adds a word to its own line (5–10 s after; when, by the core's <see cref="LiveBanter"/>). Guests never answer one
/// another, never "@name" (owner 2026-11-16: nobody in a real room chats so).</item>
/// <item>However many guests sit, a round brings about as many calls and reactions: each guest's chance shrinks as the table fills.</item>
/// <item>It speaks to the Dealer as "em" or "chị", by name when the table knows a person's name (<see cref="SeeDealer"/>): "em Linh xinh quá",
/// "chị cho con tài phát" — never the word "dealer" (owner 2026-11-16: it sounds like a bot).</item>
/// <item>About every <see cref="TaiXiuLiveBotOptions.TipEvery"/> a guest tips the Dealer one of the page's gifts, 1K mostly (<see cref="Gifts"/>);
/// now and then a burst — the same 1K (or 5K) two to six times, half a second to two apart; sometimes right after a win. Shown only.</item>
/// </list>
/// It talks whether or not a player watches here: what it says is the room's chat history (1959). The ceiling (<see cref="TaiXiuLiveBotOptions.ChatPerMinute"/>,
/// a burst of <see cref="MaxBurst"/>) holds its lines; a line waits for its turn a few seconds, the road and a guest's added word before the rest,
/// then lapses. Tips go apart, under their own ceiling (<see cref="TipsPerMinute"/>, a burst of <see cref="TipBurstMost"/>): never the whole room.
/// Chat is decoration: nothing here can fail the narrator that drives it. 🔴 A reaction or a road line is queued only once the result (1956) told the dice.
/// With the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3) its chat switch, lines an hour, tip pace and tips a minute are theirs, read at each look;
/// without, the options'. Its guests send no icon: the settings' icon share has nothing to change here.
/// </summary>
internal sealed partial class TaiXiuLiveBotChatter
{
    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    /// <summary>For this long after a result the room is busy: its idle talk comes quicker.</summary>
    public static readonly TimeSpan AroundTheResult = TimeSpan.FromSeconds(15);

    /// <summary>Between two idle lines around a result.</summary>
    public static readonly (TimeSpan Least, TimeSpan Most) BusyIdle = (TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));

    /// <summary>Between two idle lines in the middle of a round.</summary>
    public static readonly (TimeSpan Least, TimeSpan Most) QuietIdle = (TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(16));

    /// <summary>How long a line waits for the ceiling to let it through before it lapses.</summary>
    public static readonly TimeSpan MostWait = TimeSpan.FromSeconds(6);

    /// <summary>A round's calls and its reactions to the result, about, whatever the size of the table.</summary>
    public const int CallsARound = 5;

    public const int WinsARound = 4;

    public const int LossesARound = 3;

    /// <summary>Per cent: how often the road, when it says something, is spoken after a result.</summary>
    public const int RoadChance = 55;

    /// <summary>Per cent: how often a guest who just said it won tips the Dealer.</summary>
    public const int TipAfterAWin = 6;

    /// <summary>
    /// The page's gifts a guest tips (<c>TaiXiuLiveWire.TipAmounts</c>), by how often in a thousand (owner 2026-11-16): 1K most, then 5K, 10K;
    /// more than 10K rare.
    /// </summary>
    internal static readonly (long Amount, int Weight)[] Gifts = [(1_000, 600), (5_000, 280), (10_000, 100), (50_000, 15), (100_000, 5)];

    /// <summary>Per cent: how often a tip is a burst — the same small gift <see cref="TipBurstLeast"/> to <see cref="TipBurstMost"/> times in a row.</summary>
    public const int TipBurstChance = 35;

    public const int TipBurstLeast = 2;

    /// <summary>Owner 2026-11-17: a tip burst is 2–3, no more.</summary>
    public const int TipBurstMost = 3;

    /// <summary>Per cent: how often a burst's gift is 5K rather than 1K.</summary>
    public const int TipBurstOfFive = 20;

    /// <summary>Between two tips of a burst, as a hand that likes it presses again.</summary>
    public static readonly (TimeSpan Least, TimeSpan Most) TipBurstGap = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));

    /// <summary>The guests' tips a minute at most, all of them together, apart from the ceiling of their lines: tips never fill the room.</summary>
    public const int TipsPerMinute = 24;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));
    private static readonly (TimeSpan Least, TimeSpan Most) RoadDelay = (TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(5));
    private static readonly (TimeSpan Least, TimeSpan Most) TipAfterAWinDelay = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8));
    private static readonly (TimeSpan Least, TimeSpan Most) MoreDelay = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));

    private readonly TaiXiuLiveBotOptions _options;
    private readonly IBotKnobs? _knobs;
    private readonly TimeProvider _time;
    private readonly ILiveChatClock _clock;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private long? _nextIdleAt;
    private long? _nextTipAt;
    private long? _resultAt;
    private long? _filledAt;
    private double _tokens;
    private long? _tipsFilledAt;
    private double _tipTokens;
    private int _present;
    private string? _dealer;
    private BotGameSettings? _look;

    public TaiXiuLiveBotChatter(
        TaiXiuLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger<TaiXiuLiveBotChatter> logger, IBotKnobs? knobs = null)
        : this(options, time, clock, logger, Random.Shared, knobs)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The bot settings, when the host has them: read at each use.</param>
    internal TaiXiuLiveBotChatter(TaiXiuLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger logger, Random random, IBotKnobs? knobs = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _time = time;
        _clock = clock;
        _logger = logger;
        _random = random;
        _knobs = knobs;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    /// <summary>Whether the guests chat now: the options' switch, or the bot settings' while the table is mounted and its bots shown.</summary>
    public bool Enabled => LiveBotKnobs.Chats(Settings, _options.Enabled, _options.ChatEnabled);

    /// <summary>
    /// Whether what the guests say now is said at all, <paramref name="watched"/> telling whether a player watches here: always, unless the bot
    /// settings say not to talk to nobody (docs/THIET-KE-QUAN-LY-BOT.md §7.2, <c>talk_unwatched</c>).
    /// </summary>
    public bool Talks(Func<bool> watched) => LiveBotKnobs.Talks(Settings, watched);

    // The bot settings of the game in force now, or null (on the configuration: the options rule).
    private BotGameSettings? Settings => _knobs?.Now(TaiXiuLiveNarrator.GameId);

    // Under _lock, as of this look: the lines a minute (the settings' an hour ÷ 60, never below none), the time between two tips (0.8 to 1.2 times
    // it) and the tips a minute — the settings' within the C5 pages' bounds, else the options'.
    private double LinesPerMinute => _look?.ChatPerHour is { } hour ? Math.Max(0, hour / 60.0) : _options.ChatPerMinute;

    private TimeSpan TipEvery => _look?.TipEverySeconds is { } seconds ? TimeSpan.FromSeconds(Math.Clamp((int)seconds, 1, 3600)) : _options.TipEvery;

    private int TipsAMinute => _look?.TipsPerMinute is { } tips ? Math.Clamp((int)tips, 1, 120) : TipsPerMinute;

    /// <summary>The Dealer at the table now, as the narrator last read the Dealer's round (null: no name): the name the guests' words to it say.</summary>
    public void SeeDealer(string? name) => Guarded(() => _dealer = TaiXiuLiveChatComposer.NameOf(name));

    /// <summary>Guests just put these bets down on Dealer round <paramref name="sessionId"/>: a few call their gate, only while that round is still the one narrated.</summary>
    public void Placed(long sessionId, IReadOnlyList<TaiXiuLiveVirtualBet> bets) => Guarded(() =>
    {
        var chance = Share(CallsARound, Math.Max(1, _present));
        foreach (var bet in bets)
        {
            if (_random.NextDouble() < chance)
            {
                var gate = (TaiXiuLiveGate)bet.Gate;
                Wait(CallDelay, bet.PlayerId, TaiXiuLiveChatComposer.Call(gate, Slang(bet.PlayerId), _random, _dealer), sessionId, TaiXiuLiveTalk.Call, gate);
            }
        }
    });

    /// <summary>
    /// The result is told (1956): a few of those it paid more than they put down, and of those it paid nothing, say so; and the <paramref name="road"/>
    /// the results now draw is spoken now and then — only what it really shows.
    /// </summary>
    public void Finished(IReadOnlyList<TaiXiuLiveGuestResult> results, TaiXiuLiveRoad road) => Guarded(() =>
    {
        _resultAt = _time.GetTimestamp();
        var winners = results.Count(result => result.Returned > result.Staked);
        var losers = results.Count(result => result.Returned == 0);
        foreach (var result in results)
        {
            if (result.Returned > result.Staked && _random.NextDouble() < Share(WinsARound, winners))
            {
                Wait(ReactionDelay, result.PlayerId, TaiXiuLiveChatComposer.Reaction(won: true, Slang(result.PlayerId), _random, _dealer), null, TaiXiuLiveTalk.Won, null);
            }
            else if (result.Returned == 0 && _random.NextDouble() < Share(LossesARound, losers))
            {
                Wait(ReactionDelay, result.PlayerId, TaiXiuLiveChatComposer.Reaction(won: false, Slang(result.PlayerId), _random, _dealer), null, TaiXiuLiveTalk.Lost, null);
            }
        }

        if (results.Count > 0 && _random.Next(100) < RoadChance && TaiXiuLiveChatComposer.Road(road, _random) is { } said)
        {
            var speaker = results[_random.Next(results.Count)].PlayerId;
            Wait(RoadDelay, speaker, said, null, TaiXiuLiveTalk.Road, null);
        }
    });

    /// <summary>A look at Dealer round <paramref name="sessionId"/>: the lines due now, said only by guests still <paramref name="present"/>, within the minute's budget.</summary>
    public IReadOnlyList<TaiXiuLiveGuestLine> Tick(long sessionId, IReadOnlyList<TaiXiuLiveGuestName> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        if (!Enabled)
        {
            return [];
        }

        try
        {
            var now = _time.GetTimestamp();
            lock (_lock)
            {
                _look = Settings;
                _present = present.Count;
                if (IdleLine(present, now) is { } idle)
                {
                    _waiting.Add(idle);
                }

                TipTurn(present, now);

                // A line out of its round, or past its wait, lapses; the rest are said in turn — the room's answers and the road first — the lines
                // under their ceiling, the tips under theirs.
                var lapse = Ticks(MostWait);
                _waiting.RemoveAll(line => line.DueAt + lapse < now || (line.Session is { } session && session != sessionId));
                var told = new List<TaiXiuLiveGuestLine>();
                var linesShort = false;
                var tipsShort = false;
                foreach (var line in _waiting.Where(line => line.DueAt <= now).OrderBy(line => Rank(line.Talk)).ThenBy(line => line.DueAt).ToList())
                {
                    if (present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is not { DisplayName: { } name })
                    {
                        _waiting.Remove(line);
                        continue;
                    }

                    var tip = line.Tip is not null;
                    if (tip ? tipsShort : linesShort)
                    {
                        continue;
                    }

                    if (!(tip ? TakeTipToken(now) : TakeToken(now)))
                    {
                        tipsShort |= tip;
                        linesShort |= !tip;
                        continue;
                    }

                    _waiting.Remove(line);
                    told.Add(new TaiXiuLiveGuestLine(name, line.Text, line.Tip));
                    if (!line.FollowUp)
                    {
                        FollowUp(line);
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

    // A guest's chance to speak, when about `wanted` of `among` should.
    private static double Share(int wanted, int among) => among <= 0 ? 0 : Math.Min(1, (double)wanted / among);

    // The order lines are said in when the ceiling is short: what reads the room or adds to a line first, the calls and idle talk last.
    private static int Rank(TaiXiuLiveTalk talk) => talk switch
    {
        TaiXiuLiveTalk.More or TaiXiuLiveTalk.Road or TaiXiuLiveTalk.Tip => 0,
        TaiXiuLiveTalk.Won or TaiXiuLiveTalk.Lost => 1,
        TaiXiuLiveTalk.Call => 2,
        _ => 3,
    };

    // Per cent: how often a guest adds a word to its own line of this talk. No guest ever answers another's (owner 2026-11-16).
    private static int MoreChance(TaiXiuLiveTalk talk) => talk switch
    {
        TaiXiuLiveTalk.Call => 12,
        TaiXiuLiveTalk.Won or TaiXiuLiveTalk.Lost => 15,
        TaiXiuLiveTalk.Idle => 8,
        _ => 0,
    };

    // Under _lock: a line just said may draw a word more from its own guest, never a chain; a guest who just said it won may tip the Dealer
    // (no other tip waiting).
    private void FollowUp(Line said)
    {
        if (said.Talk == TaiXiuLiveTalk.Won && !TipWaiting && _random.Next(100) < TipAfterAWin)
        {
            Tip(said.GuestId, _time.GetTimestamp() + Ticks(Delay(TipAfterAWinDelay)));
            return;
        }

        if (LiveBanter.ReplyAfter(_random, MoreChance(said.Talk), MoreDelay.Least, MoreDelay.Most) is { } later)
        {
            WaitFor(later, said.GuestId, TaiXiuLiveChatComposer.More(said.Talk, _random), said.Session, TaiXiuLiveTalk.More, null, followUp: true);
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
                act();
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    // Under _lock.
    private void Wait((TimeSpan Least, TimeSpan Most) delay, long guestId, string text, long? session, TaiXiuLiveTalk talk, TaiXiuLiveGate? gate, bool followUp = false) =>
        WaitFor(Delay(delay), guestId, text, session, talk, gate, followUp);

    // Under _lock.
    private void WaitFor(TimeSpan delay, long guestId, string text, long? session, TaiXiuLiveTalk talk, TaiXiuLiveGate? gate, bool followUp) =>
        _waiting.Add(new Line(_time.GetTimestamp() + Ticks(delay), guestId, text, session, talk, gate, followUp, Tip: null));

    // Under _lock: an idle line when its time came, by a guest at the table — quicker around a result, slower in the middle of a round; none
    // while other lines (not tips) still wait their turn.
    private Line? IdleLine(IReadOnlyList<TaiXiuLiveGuestName> present, long now)
    {
        var due = _nextIdleAt is { } idleAt && now >= idleAt;
        if (_nextIdleAt is null || due)
        {
            var busy = _resultAt is { } resultAt && _time.GetElapsedTime(resultAt, now) < AroundTheResult;
            _nextIdleAt = now + Ticks(Delay(busy ? BusyIdle : QuietIdle));
        }

        if (!due || present.Count == 0 || _waiting.Any(line => line.Tip is null))
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        var (text, talk) = TaiXiuLiveChatComposer.Idle(_clock.NowPart(), Slang(speaker), _random, _dealer);
        return new Line(now, speaker, text, null, talk, null, FollowUp: false, Tip: null);
    }

    // Under _lock: whether a tip still waits its turn (a burst under way): no other tip starts meanwhile.
    private bool TipWaiting => _waiting.Any(line => line.Tip is not null);

    // Under _lock: a guest at the table tips when the room's time for one came — about the options' TipEvery between (0.8 to 1.2 times), one
    // tip or burst at a time.
    private void TipTurn(IReadOnlyList<TaiXiuLiveGuestName> present, long now)
    {
        var due = _nextTipAt is { } tipAt && now >= tipAt;
        if (_nextTipAt is null || due)
        {
            _nextTipAt = now + Ticks(Delay((TipEvery * 0.8, TipEvery * 1.2)));
        }

        if (due && present.Count > 0 && !TipWaiting)
        {
            Tip(present[_random.Next(present.Count)].PlayerId, now);
        }
    }

    // Under _lock: this guest tips from dueAt — one of the page's gifts by its weight; or, now and then, a burst of the same 1K (or 5K) two to
    // six times, half a second to two apart.
    private void Tip(long guestId, long dueAt)
    {
        if (_random.Next(100) >= TipBurstChance)
        {
            _waiting.Add(new Line(dueAt, guestId, "", null, TaiXiuLiveTalk.Tip, null, FollowUp: false, Tip: Draw(Gifts)));
            return;
        }

        var amount = _random.Next(100) < TipBurstOfFive ? 5_000L : 1_000L;
        var count = _random.Next(TipBurstLeast, TipBurstMost + 1);
        var at = dueAt;
        for (var i = 0; i < count; i++)
        {
            at += i == 0 ? 0 : Ticks(Delay(TipBurstGap));
            _waiting.Add(new Line(at, guestId, "", null, TaiXiuLiveTalk.Tip, null, FollowUp: false, Tip: amount));
        }
    }

    // Under _lock: one of the weighted amounts.
    private long Draw((long Amount, int Weight)[] weighted)
    {
        var roll = _random.Next(weighted.Sum(gift => gift.Weight));
        foreach (var (amount, weight) in weighted)
        {
            if (roll < weight)
            {
                return amount;
            }

            roll -= weight;
        }

        return weighted[^1].Amount;
    }

    // Under _lock: LinesPerMinute lines a minute, a burst of at most MaxBurst after a quiet while, refilled on the clock.
    private bool TakeToken(long now) => Take(ref _tokens, ref _filledAt, LinesPerMinute, MaxBurst, now);

    // Under _lock: TipsAMinute tips a minute, a burst of at most TipBurstMost: a whole burst goes, the room is never only tips.
    private bool TakeTipToken(long now) => Take(ref _tipTokens, ref _tipsFilledAt, TipsAMinute, TipBurstMost, now);

    // Under _lock: a bucket of perMinute a minute, at most `most` at once, refilled on the clock.
    private bool Take(ref double tokens, ref long? filledAt, double perMinute, int most, long now)
    {
        if (perMinute <= 0)
        {
            return false;
        }

        var burst = Math.Clamp(perMinute, 1, most);
        tokens = filledAt is { } filled
            ? Math.Min(burst, tokens + (_time.GetElapsedTime(filled, now).TotalSeconds * perMinute / 60.0))
            : burst;
        filledAt = now;
        if (tokens < 1)
        {
            return false;
        }

        tokens -= 1;
        return true;
    }

    // Under _lock.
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

    /// <summary>
    /// A line to tell at <see cref="DueAt"/>: a call (and what its guest adds), only while its Dealer round <see cref="Session"/> is the one narrated;
    /// what it is about (<see cref="Talk"/>, the gate a call named), whether it adds to another line (then nothing adds to it), and for a tip its gift.
    /// </summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Session, TaiXiuLiveTalk Talk, TaiXiuLiveGate? Gate, bool FollowUp, long? Tip);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
