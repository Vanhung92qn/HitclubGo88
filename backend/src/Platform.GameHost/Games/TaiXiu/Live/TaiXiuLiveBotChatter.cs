using Games.TaiXiu.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;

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
/// <item>Guests answer one another (another guest 3–8 s after a line) and add to their own (5–10 s after), one step deep — whether and when by the
/// core's <see cref="LiveBanter"/>, the lines the lane's.</item>
/// <item>However many guests sit, a round brings about as many calls and reactions: each guest's chance shrinks as the table fills.</item>
/// <item>Now and then a guest tips the Dealer one of the page's gifts — small mostly, a whale's larger; sometimes right after a win. Shown only.</item>
/// </list>
/// It talks whether or not a player watches here: what it says is the room's chat history (1959). The ceiling (<see cref="TaiXiuLiveBotOptions.ChatPerMinute"/>,
/// a burst of <see cref="MaxBurst"/>) holds it; a line waits for its turn a few seconds, the room's answers and the road before the rest, then lapses.
/// Chat is decoration: nothing here can fail the narrator that drives it. 🔴 A reaction or a road line is queued only once the result (1956) told the dice.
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

    // The page's gifts a guest tips (TaiXiuLiveWire.TipAmounts), by how often: a regular or a mid tips small, a whale larger.
    private static readonly (long Amount, int Weight)[] SmallTips = [(1_000, 30), (5_000, 25), (10_000, 25), (50_000, 12), (100_000, 6), (500_000, 2)];
    private static readonly (long Amount, int Weight)[] WhaleTips = [(10_000, 20), (50_000, 30), (100_000, 30), (500_000, 15), (1_000_000, 5)];

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));
    private static readonly (TimeSpan Least, TimeSpan Most) RoadDelay = (TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(5));
    private static readonly (TimeSpan Least, TimeSpan Most) ReplyDelay = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8));
    private static readonly (TimeSpan Least, TimeSpan Most) MoreDelay = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));

    private readonly TaiXiuLiveBotOptions _options;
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
    private int _present;

    public TaiXiuLiveBotChatter(TaiXiuLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger<TaiXiuLiveBotChatter> logger)
        : this(options, time, clock, logger, Random.Shared)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal TaiXiuLiveBotChatter(TaiXiuLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger logger, Random random)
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
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public bool Enabled => _options.ChatEnabled;

    /// <summary>Guests just put these bets down on Dealer round <paramref name="sessionId"/>: a few call their gate, only while that round is still the one narrated.</summary>
    public void Placed(long sessionId, IReadOnlyList<TaiXiuLiveVirtualBet> bets) => Guarded(() =>
    {
        var chance = Share(CallsARound, Math.Max(1, _present));
        foreach (var bet in bets)
        {
            if (_random.NextDouble() < chance)
            {
                var gate = (TaiXiuLiveGate)bet.Gate;
                Wait(CallDelay, bet.PlayerId, TaiXiuLiveChatComposer.Call(gate, Slang(bet.PlayerId), _random), sessionId, TaiXiuLiveTalk.Call, gate);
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
                Wait(ReactionDelay, result.PlayerId, TaiXiuLiveChatComposer.Reaction(won: true, Slang(result.PlayerId), _random), null, TaiXiuLiveTalk.Won, null);
            }
            else if (result.Returned == 0 && _random.NextDouble() < Share(LossesARound, losers))
            {
                Wait(ReactionDelay, result.PlayerId, TaiXiuLiveChatComposer.Reaction(won: false, Slang(result.PlayerId), _random), null, TaiXiuLiveTalk.Lost, null);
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
                _present = present.Count;
                if (IdleLine(present, now) is { } idle)
                {
                    _waiting.Add(idle);
                }

                if (TipLine(present, now) is { } tip)
                {
                    _waiting.Add(tip);
                }

                // A line out of its round, or past its wait, lapses; the rest are said in turn — the room's answers and the road first.
                var lapse = Ticks(MostWait);
                _waiting.RemoveAll(line => line.DueAt + lapse < now || (line.Session is { } session && session != sessionId));
                var told = new List<TaiXiuLiveGuestLine>();
                foreach (var line in _waiting.Where(line => line.DueAt <= now).OrderBy(line => Rank(line.Talk)).ThenBy(line => line.DueAt).ToList())
                {
                    if (present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is not { DisplayName: { } name })
                    {
                        _waiting.Remove(line);
                        continue;
                    }

                    if (!TakeToken(now))
                    {
                        break;
                    }

                    _waiting.Remove(line);
                    told.Add(new TaiXiuLiveGuestLine(name, line.Text, line.Tip));
                    if (!line.FollowUp)
                    {
                        FollowUp(line, name, present);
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

    // The order lines are said in when the ceiling is short: what answers or reads the room first, the calls and idle talk last.
    private static int Rank(TaiXiuLiveTalk talk) => talk switch
    {
        TaiXiuLiveTalk.Reply or TaiXiuLiveTalk.Road or TaiXiuLiveTalk.Tip => 0,
        TaiXiuLiveTalk.Won or TaiXiuLiveTalk.Lost => 1,
        TaiXiuLiveTalk.Call => 2,
        _ => 3,
    };

    // Per cent: how often another guest answers a line of this talk, and how often its own guest adds to it.
    private static (int Reply, int More) FollowUpChances(TaiXiuLiveTalk talk) => talk switch
    {
        TaiXiuLiveTalk.Call => (12, 12),
        TaiXiuLiveTalk.Won => (30, 15),
        TaiXiuLiveTalk.Lost => (25, 15),
        TaiXiuLiveTalk.Road => (35, 0),
        TaiXiuLiveTalk.Dealer => (30, 0),
        TaiXiuLiveTalk.Tip => (60, 0),
        _ => (15, 8),
    };

    // Under _lock: a line just said may draw an answer from another guest at the table, or a word more from its own; never a chain. A guest
    // who just said it won may tip the Dealer, which others may answer.
    private void FollowUp(Line said, string speaker, IReadOnlyList<TaiXiuLiveGuestName> present)
    {
        if (said.Talk == TaiXiuLiveTalk.Won && _random.Next(100) < TipAfterAWin)
        {
            _waiting.Add(Tipping(said.GuestId, _time.GetTimestamp() + Ticks(Delay(ReplyDelay))));
            return;
        }

        var (reply, more) = FollowUpChances(said.Talk);
        if (present.Count > 1 && LiveBanter.ReplyAfter(_random, reply, ReplyDelay.Least, ReplyDelay.Most) is { } after)
        {
            var other = present[_random.Next(present.Count)];
            if (other.PlayerId == said.GuestId)
            {
                other = present[(present.ToList().FindIndex(guest => guest.PlayerId == said.GuestId) + 1) % present.Count];
            }

            WaitFor(after, other.PlayerId, TaiXiuLiveChatComposer.Reply(said.Talk, said.Gate, speaker, _random), said.Session, TaiXiuLiveTalk.Reply, null, followUp: true);
        }
        else if (LiveBanter.ReplyAfter(_random, more, MoreDelay.Least, MoreDelay.Most) is { } later)
        {
            WaitFor(later, said.GuestId, TaiXiuLiveChatComposer.More(said.Talk, _random), said.Session, TaiXiuLiveTalk.Reply, null, followUp: true);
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
    // while other lines still wait their turn.
    private Line? IdleLine(IReadOnlyList<TaiXiuLiveGuestName> present, long now)
    {
        var due = _nextIdleAt is { } idleAt && now >= idleAt;
        if (_nextIdleAt is null || due)
        {
            var busy = _resultAt is { } resultAt && _time.GetElapsedTime(resultAt, now) < AroundTheResult;
            _nextIdleAt = now + Ticks(Delay(busy ? BusyIdle : QuietIdle));
        }

        if (!due || present.Count == 0 || _waiting.Count > 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        var (text, talk) = TaiXiuLiveChatComposer.Idle(_clock.NowPart(), Slang(speaker), _random);
        return new Line(now, speaker, text, null, talk, null, FollowUp: false, Tip: null);
    }

    // Under _lock: a guest at the table tips when the room's time for one came (the options' TipEvery, up to three times as long between).
    private Line? TipLine(IReadOnlyList<TaiXiuLiveGuestName> present, long now)
    {
        var due = _nextTipAt is { } tipAt && now >= tipAt;
        if (_nextTipAt is null || due)
        {
            _nextTipAt = now + Ticks(Delay((_options.TipEvery, _options.TipEvery * 3)));
        }

        return due && present.Count > 0 ? Tipping(present[_random.Next(present.Count)].PlayerId, now) : null;
    }

    // Under _lock: a tip of one of the page's gifts by this guest, its size by the guest's tier.
    private Line Tipping(long guestId, long dueAt)
    {
        var gifts = BotPersonas.Of(guestId) == BotPersona.Whale ? WhaleTips : SmallTips;
        var roll = _random.Next(gifts.Sum(gift => gift.Weight));
        var amount = gifts[^1].Amount;
        foreach (var (gift, weight) in gifts)
        {
            if (roll < weight)
            {
                amount = gift;
                break;
            }

            roll -= weight;
        }

        return new Line(dueAt, guestId, "", null, TaiXiuLiveTalk.Tip, null, FollowUp: false, Tip: amount);
    }

    // Under _lock: ChatPerMinute lines a minute, a burst of at most MaxBurst after a quiet while, refilled on the clock.
    private bool TakeToken(long now)
    {
        var perMinute = _options.ChatPerMinute;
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
    /// A line to tell at <see cref="DueAt"/>: a call (and what answers it), only while its Dealer round <see cref="Session"/> is the one narrated;
    /// what it is about (<see cref="Talk"/>, the gate a call named), whether it answers another line (then nothing answers it), and for a tip its gift.
    /// </summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Session, TaiXiuLiveTalk Talk, TaiXiuLiveGate? Gate, bool FollowUp, long? Tip);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Tai Xiu Live bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}
