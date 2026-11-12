using System.Globalization;
using Games.XocDia.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>A line a guest says now, in the game's chat room (ILivestreamChat.Tell).</summary>
internal readonly record struct XocDiaLiveGuestLine(string DisplayName, string Text);

/// <summary>
/// The guests of Xóc Đĩa Live's virtual table talk in the game's own chat room (docs/THIET-KE-XOC-DIA-LIVE.md §9.4; the owner, 2026-11-13: our chat
/// and bot chat, never the upstream's) — Sun Rồng's way: a guest calls a gate it was just shown betting, says how it did once the result is told,
/// or an idle word. Each host's own (a bot's line lives in its host's memory, ILivestreamChat.Tell), driven by the narrator's turn; the ceiling
/// (<see cref="XocDiaLiveBotOptions.ChatPerMinute"/>) holds it, however many guests there are. Chat is decoration: nothing here can fail the narrator.
/// 🔴 A reaction is queued only once the result frame (1956) told the result; a call only of a gate the guest was shown betting, and told only
/// while that round still takes bets.
/// </summary>
internal sealed partial class XocDiaLiveBotChatter
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(6);

    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    // Per mille a line: with some forty guest-gates a round at the peak, a few calls and reactions a round beside the idle lines.
    private const int CallChance = 70;
    private const int WonChance = 150;
    private const int LostChance = 60;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly XocDiaLiveBotOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private long _calledSession = -1;
    private TimeSpan _calledUpTo;
    private long? _nextIdleAt;
    private long? _filledAt;
    private double _tokens;

    public XocDiaLiveBotChatter(XocDiaLiveBotOptions options, TimeProvider time, ILogger<XocDiaLiveBotChatter> logger)
        : this(options, time, logger, new Random())
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    internal XocDiaLiveBotChatter(XocDiaLiveBotOptions options, TimeProvider time, ILogger logger, Random random)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(random);
        _options = options;
        _time = time;
        _logger = logger;
        _random = random;
        _failures = new LogThrottle(time, TimeSpan.FromSeconds(10));
    }

    public bool Enabled => _options.ChatEnabled;

    /// <summary>
    /// A look of the narrator: <paramref name="betting"/> the virtual round now taking bets, <paramref name="elapsed"/> into it (null when none
    /// does) — a few guests call the gate their chip just went on — and the lines due now, said only by guests still <paramref name="present"/>,
    /// within the minute's budget.
    /// </summary>
    public IReadOnlyList<XocDiaLiveGuestLine> Look(XocDiaLiveVirtualRound? betting, TimeSpan elapsed, IReadOnlyList<XocDiaLiveGuest> present)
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
                if (betting is not null)
                {
                    Calls(betting, elapsed);
                }

                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now) is { } idle)
                {
                    due.Add(idle);
                }

                var told = new List<XocDiaLiveGuestLine>(due.Count);
                foreach (var line in due)
                {
                    if ((line.Session is not { } session || session == betting?.SessionId)
                        && present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is { DisplayName: { Length: > 0 } name }
                        && TakeToken(now))
                    {
                        told.Add(new XocDiaLiveGuestLine(name, line.Text));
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

    /// <summary>The result is told (1956), <paramref name="reds"/> red faces up: a few of the round's guests it paid more than they put down, and of those it did not, say so.</summary>
    public void Finished(XocDiaLiveVirtualRound round, int reds)
    {
        ArgumentNullException.ThrowIfNull(round);
        if (!Enabled)
        {
            return;
        }

        try
        {
            lock (_lock)
            {
                foreach (var guest in round.Bets.GroupBy(bet => bet.PlayerId))
                {
                    var staked = guest.Sum(bet => bet.Amount);
                    var returned = guest.Where(bet => XocDiaLiveGates.Wins(bet.Gate, reds)).Sum(bet => bet.Amount * XocDiaLiveRules.WinningReturnBp(bet.Gate) / 10_000);
                    if (returned > staked && _random.Next(1_000) < WonChance)
                    {
                        var won = guest.First(bet => XocDiaLiveGates.Wins(bet.Gate, reds)).Gate;
                        Wait(ReactionDelay, guest.Key, XocDiaLiveChatComposer.Won(won, Slang(guest.Key), _random), session: null);
                    }
                    else if (returned < staked && _random.Next(1_000) < LostChance)
                    {
                        Wait(ReactionDelay, guest.Key, XocDiaLiveChatComposer.Lost(Slang(guest.Key), _random), session: null);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
    }

    // Under _lock: the first chip of each guest on each gate, shown since the last look, may bring a call of that gate.
    private void Calls(XocDiaLiveVirtualRound round, TimeSpan elapsed)
    {
        if (_calledSession != round.SessionId)
        {
            _calledSession = round.SessionId;
            _calledUpTo = TimeSpan.MinValue;
        }

        var seen = new HashSet<(long, XocDiaLiveGate)>();
        foreach (var bet in round.Bets)
        {
            if (bet.At > elapsed)
            {
                break;
            }

            if (seen.Add((bet.PlayerId, bet.Gate)) && bet.At > _calledUpTo && _random.Next(1_000) < CallChance)
            {
                Wait(CallDelay, bet.PlayerId, XocDiaLiveChatComposer.Call(bet.Gate, _random), round.SessionId);
            }
        }

        _calledUpTo = elapsed;
    }

    // Under _lock.
    private void Wait((TimeSpan Least, TimeSpan Most) delay, long guestId, string text, long? session) =>
        _waiting.Add(new Line(_time.GetTimestamp() + Ticks(Delay(delay)), guestId, text, session));

    // Under _lock: an idle line when its time came, by a guest at the table.
    private Line? IdleLine(IReadOnlyList<XocDiaLiveGuest> present, long now)
    {
        var due = _nextIdleAt is { } idleAt && now >= idleAt;
        if (_nextIdleAt is null || due)
        {
            _nextIdleAt = now + Ticks(Delay((IdleEvery, IdleEvery * 2)));
        }

        if (!due || present.Count == 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        return new Line(now, speaker, XocDiaLiveChatComposer.Idle(Slang(speaker), _random), null);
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

    /// <summary>A line to tell at <see cref="DueAt"/>; a call, only while its <see cref="Session"/> takes bets.</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Session);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>
/// What a guest of Xóc Đĩa Live's table says: the gate it just bet, how it did once the result is told, an idle word. It decides nothing:
/// <see cref="XocDiaLiveBotChatter"/> asks for a call only of a gate the guest was shown on, and for a reaction only after the result frame (1956).
/// Every line is one a player could type: plain text, well under the page's input box (<c>input_chat</c> maxLength 150), no RichText bracket.
/// </summary>
internal static class XocDiaLiveChatComposer
{
    /// <summary>The longest line a guest says.</summary>
    public const int MostLength = 60;

    /// <summary>The gates in the words players use for them (the page's buttons: Chẵn, Lẻ, 4 Đỏ, 4 Trắng, 3 Đỏ, 3 Trắng).</summary>
    public static string GateWord(XocDiaLiveGate gate) => gate switch
    {
        XocDiaLiveGate.Even => "chẵn",
        XocDiaLiveGate.Odd => "lẻ",
        XocDiaLiveGate.RedX4 => "4 đỏ",
        XocDiaLiveGate.WhiteX4 => "4 trắng",
        XocDiaLiveGate.RedX3 => "3 đỏ",
        XocDiaLiveGate.WhiteX3 => "3 trắng",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 1 to 6."),
    };

    internal static readonly string[] WonWords =
    [
        "ăn rồi", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "may ghê", "húp", "lên tiền", "đẹp", "thơm", "về bờ", "trúng rồi", "bát đẹp",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl"];

    internal static readonly string[] LostWords =
    [
        "toang", "cay", "tạch", "đen quá", "lại thua", "mất rồi", "hụt rồi", "thôi xong", "bay màu", "gỡ thôi", "xịt rồi", "trật rồi", "bẻ cầu à",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "cay vl", "toang vl", "tạch cmnr"];

    internal static readonly string[] IdleWords =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi", "hello ae", "hồi hộp ghê",
        "căng thật", "vào kèo thôi", "lai rai thôi", "tối nay vui ghê", "hóng", "666", "=))", "kkk", "xóc đẹp nha", "cầu đẹp ghê", "đánh nhỏ thôi",
        "mở bát đi", "bát này khó", "dealer xinh quá", "theo cầu thôi", "cầu bệt rồi",
    ];

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " ^^"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =(("];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " ^^"];

    // {0}: the gate the guest just bet. No form says what the bowl holds.
    private static readonly string[] CallForms =
    [
        "{0} thôi", "{0} nha ae", "ván này {0}", "theo {0}", "vào {0}", "{0} đi ae", "tất tay {0}", "{0} nhé", "đánh {0}", "lại {0}", "{0} ơi",
    ];

    // {0}: a gate the result paid, already told by the result frame.
    private static readonly string[] HitForms = ["ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon"];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>A guest's call of a gate it just bet.</summary>
    public static string Call(XocDiaLiveGate gate, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Noise(string.Format(CultureInfo.InvariantCulture, Pick(CallForms, random), GateWord(gate)), random);
    }

    /// <summary>Words of a guest the result paid, now that it is told: now and then naming the gate it won on.</summary>
    public static string Won(XocDiaLiveGate wonOn, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.Next(100) < 40
            ? Noise(string.Format(CultureInfo.InvariantCulture, Pick(HitForms, random), GateWord(wonOn)), random) + Pick(WonTails, random)
            : Said(WonWords, WonSlang, WonTails, slang, random);
    }

    /// <summary>Words of a guest that lost the round.</summary>
    public static string Lost(bool slang, Random random) => Said(LostWords, LostSlang, LostTails, slang, random);

    /// <summary>An idle word: a greeting, a laugh, a wish, never a claim about the round.</summary>
    public static string Idle(bool slang, Random random) => Said(IdleWords, IdleSlang, IdleTails, slang, random);

    private static string Said(string[] words, string[] slangWords, string[] tails, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var core = slang && random.Next(100) < 35 ? Pick(slangWords, random) : Pick(words, random);
        return Noise(core, random) + Pick(tails, random);
    }

    // A person's typing: mostly as written, now and then all lower case or a capital first.
    private static string Noise(string line, Random random)
    {
        var roll = random.Next(100);
        return roll < 65 ? line
            : roll < 90 ? line.ToLower(Vietnamese)
            : char.ToUpper(line[0], Vietnamese) + line[1..];
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}
