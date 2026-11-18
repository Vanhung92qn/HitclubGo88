using System.Globalization;
using Games.XocDia.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>A thing a guest does now: a line it says (<see cref="Text"/>), or a tip to the dealer (<see cref="TipAmount"/> &gt; 0, text empty).</summary>
internal readonly record struct XocDiaLiveGuestLine(string DisplayName, string Text, long TipAmount = 0);

/// <summary>
/// The road (cầu) as the page shows it, read from the table's recent results (<c>view.Results</c>, newest first; each <c>ResultRaw</c> a red
/// count "0".."4"): the side on a run and how long, whether the road is jumping 1-1, a run of all-red (4) or all-white (0). A guest only reads
/// the cầu aloud when there IS one (the owner, 2026-11-16: no "cầu bệt rồi" without a real streak). Pure.
/// </summary>
internal readonly record struct XocDiaLiveCau(XocDiaLiveGate? Side, int Streak, bool Alternating, int AllRedStreak, int AllWhiteStreak)
{
    /// <summary>How many of the newest results the road reads.</summary>
    public const int Window = 8;

    /// <summary>No road to read.</summary>
    public static XocDiaLiveCau None => default;

    /// <summary>Whether the road shows something worth calling out.</summary>
    public bool HasFeature => (Side is not null && Streak >= 3) || Alternating || AllRedStreak >= 2 || AllWhiteStreak >= 2;

    /// <summary>
    /// The road from the results newest first (each a red count the game's rules read): the leading parity run (Chẵn when even, Lẻ when odd), its
    /// length, whether the parity is strictly alternating over the lead, and the leading runs of all-red and all-white. A result it cannot read ends
    /// the road there; none at all is <see cref="None"/>.
    /// </summary>
    public static XocDiaLiveCau From(IEnumerable<string> resultRawNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(resultRawNewestFirst);
        var reds = new List<int>(Window);
        foreach (var raw in resultRawNewestFirst)
        {
            if (reds.Count >= Window)
            {
                break;
            }

            if (!XocDiaLiveRules.TryReadReds(raw, out var r))
            {
                break;
            }

            reds.Add(r);
        }

        if (reds.Count == 0)
        {
            return None;
        }

        static bool Even(int r) => r % 2 == 0;
        var leadEven = Even(reds[0]);
        var streak = 0;
        while (streak < reds.Count && Even(reds[streak]) == leadEven)
        {
            streak++;
        }

        var alternating = 1;
        while (alternating < reds.Count && Even(reds[alternating]) != Even(reds[alternating - 1]))
        {
            alternating++;
        }

        var allRed = 0;
        while (allRed < reds.Count && reds[allRed] == 4)
        {
            allRed++;
        }

        var allWhite = 0;
        while (allWhite < reds.Count && reds[allWhite] == 0)
        {
            allWhite++;
        }

        return new XocDiaLiveCau(leadEven ? XocDiaLiveGate.Even : XocDiaLiveGate.Odd, streak, alternating >= 4, allRed, allWhite);
    }
}

/// <summary>
/// The guests of Xóc Đĩa Live's virtual table talk in the game's own chat room (docs/THIET-KE-XOC-DIA-LIVE.md §9.4; the owner, 2026-11-13 and the
/// human-chat overhaul of 2026-11-16) — each host's own (a bot's line lives in its host's memory, ILivestreamChat.Tell / TellTip), driven by the
/// narrator's turn. A guest calls a gate it was just shown betting, says how it did once the result is told, reads the real road aloud when there is
/// one, speaks to the dealer as "em"/"chị" (by the session's real name when it is a person's), and makes small talk that fits the hour
/// (<see cref="ILiveChatClock"/>) — all within the minute's ceiling (<see cref="XocDiaLiveBotOptions.ChatPerMinute"/>), bursting around the result
/// and thinning mid-round. No guest replies to another (the owner, 2026-11-16 round 3: real players do not "@name" each other here). Apart from that
/// budget, guests tip the dealer often (<see cref="XocDiaLiveBotOptions.TipEverySeconds"/>), small gifts mostly and often a spam burst of the same
/// one. Chat is decoration: nothing here can fail the narrator, and a tip moves no money (TellTip keeps no ledger entry and no row). 🔴 A reaction
/// is queued only once the result frame (1956) told the result; a call only of a gate the guest was shown betting, and told only while that round
/// still takes bets; a cầu line only when the road really runs. With the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3) its chat switch, lines an
/// hour, tip pace and tips a minute are theirs, read at each look; without, the options' (and no ceiling on the tips). Its guests send no icon.
/// </summary>
internal sealed partial class XocDiaLiveBotChatter
{
    /// <summary>Between two idle lines when the table is quiet (no round taking bets): this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(6);

    /// <summary>Added to the idle gap while a round is taking bets, so the table thins mid-round and crowds the result (the owner, 2026-11-16).</summary>
    public static readonly TimeSpan IdleEveryBetting = TimeSpan.FromSeconds(6);

    /// <summary>The typical gap between tip EVENTS of the table (<see cref="XocDiaLiveBotOptions.TipEverySeconds"/>); the schedule jitters 0.8–1.2× of it (12–18 s at the default 15), so the mean is this.</summary>
    private TimeSpan TipEvery => TimeSpan.FromSeconds(_look?.TipEverySeconds is { } seconds ? Math.Clamp((int)seconds, 1, 3600) : _options.TipEverySeconds);

    /// <summary>Per cent a tip event is a spam burst — a run of the same small gift (the owner, 2026-11-16; more of them in round 3).</summary>
    public const int TipBurstChance = 30;

    /// <summary>Within a burst, the chance the gift is 5 000 rather than the preferred 1 000.</summary>
    private const int TipBurstFiveChance = 25;

    /// <summary>A burst is this many tips, inclusive (owner 2026-11-17: 2–3, no more).</summary>
    public const int TipBurstLeast = 2;
    public const int TipBurstMost = 3;

    private static readonly (TimeSpan Least, TimeSpan Most) TipBurstGap = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));

    /// <summary>The most lines the table says at once after a quiet while.</summary>
    public const int MaxBurst = 5;

    // Per mille a line: with some guest-gates a round at the peak, a few calls and reactions a round beside the idle lines.
    private const int CallChance = 70;
    private const int WonChance = 160;
    private const int LostChance = 70;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(1_500));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(3));

    private readonly XocDiaLiveBotOptions _options;
    private readonly IBotKnobs? _knobs;
    private readonly TimeProvider _time;
    private readonly ILiveChatClock _clock;
    private readonly ILogger _logger;
    private readonly LogThrottle _failures;

    // Everything below under _lock, the random source with it: a seeded one is not thread-safe.
    private readonly Lock _lock = new();
    private readonly Random _random;
    private readonly List<Line> _waiting = [];
    private readonly List<TipDue> _tips = [];
    private long _calledSession = -1;
    private TimeSpan _calledUpTo;
    private long? _nextIdleAt;
    private long? _nextTipAt;
    private long? _filledAt;
    private double _tokens;
    private long? _tipsFilledAt;
    private double _tipTokens;
    private BotGameSettings? _look;

    public XocDiaLiveBotChatter(
        XocDiaLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger<XocDiaLiveBotChatter> logger, IBotKnobs? knobs = null)
        : this(options, time, clock, logger, new Random(), knobs)
    {
    }

    /// <param name="random">No money depends on it: <see cref="Random"/> is right here.</param>
    /// <param name="knobs">The bot settings, when the host has them: read at each use.</param>
    internal XocDiaLiveBotChatter(XocDiaLiveBotOptions options, TimeProvider time, ILiveChatClock clock, ILogger logger, Random random, IBotKnobs? knobs = null)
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
    private BotGameSettings? Settings => _knobs?.Now(XocDiaLiveRules.LiveGameId);

    /// <summary>
    /// A look of the narrator: <paramref name="betting"/> the virtual round now taking bets, <paramref name="elapsed"/> into it (null when none
    /// does) — a few guests call the gate their chip just went on — <paramref name="cau"/> the road as the page shows it, <paramref name="dealerName"/>
    /// the dealer opening the bowl this session (null/empty when unknown), and the lines due now, said only by guests still <paramref name="present"/>,
    /// within the minute's budget. Tips ride their own schedule (the owner, 2026-11-16): frequent, bursting, and never taxed by the chat budget.
    /// </summary>
    public IReadOnlyList<XocDiaLiveGuestLine> Look(
        XocDiaLiveVirtualRound? betting, TimeSpan elapsed, IReadOnlyList<XocDiaLiveGuest> present, XocDiaLiveCau cau, string? dealerName = null)
    {
        ArgumentNullException.ThrowIfNull(present);
        if (!Enabled)
        {
            return [];
        }

        try
        {
            var now = _time.GetTimestamp();
            var dayPart = _clock.NowPart();
            lock (_lock)
            {
                _look = Settings;
                if (betting is not null)
                {
                    Calls(betting, elapsed);
                }

                var due = _waiting.Where(line => line.DueAt <= now).OrderBy(line => line.DueAt).ToList();
                _waiting.RemoveAll(line => line.DueAt <= now);
                if (IdleLine(present, now, betting is null, dayPart, cau, dealerName) is { } idle)
                {
                    due.Add(idle);
                }

                var told = new List<XocDiaLiveGuestLine>(due.Count + _tips.Count);
                foreach (var line in due)
                {
                    if ((line.Session is not { } session || session == betting?.SessionId)
                        && present.FirstOrDefault(guest => guest.PlayerId == line.GuestId) is { DisplayName: { Length: > 0 } name }
                        && TakeToken(now))
                    {
                        told.Add(new XocDiaLiveGuestLine(name, line.Text));
                    }
                }

                // Tips go on their own channel (1958), not the chat budget: a tip event every ~TipEvery, now and then a spam burst.
                Tips(present, now, told);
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

    // Under _lock: an idle line when its time came, by a guest at the table; sparser mid-round than in the quiet.
    private Line? IdleLine(IReadOnlyList<XocDiaLiveGuest> present, long now, bool quiet, DayPart dayPart, XocDiaLiveCau cau, string? dealerName)
    {
        var gap = quiet ? IdleEvery : IdleEvery + IdleEveryBetting;
        var due = _nextIdleAt is { } idleAt && now >= idleAt;
        if (_nextIdleAt is null || due)
        {
            _nextIdleAt = now + Ticks(Delay((gap, gap * 2)));
        }

        if (!due || present.Count == 0)
        {
            return null;
        }

        var speaker = present[_random.Next(present.Count)].PlayerId;
        return new Line(now, speaker, XocDiaLiveChatComposer.Idle(dayPart, cau, Slang(speaker), _random, dealerName), Session: null);
    }

    // Under _lock: the tips due now go to <paramref name="told"/>, by a guest still present — outside the chat budget. A tip event comes every
    // ~TipEvery: mostly one weighted small gift, now and then (TipBurstChance) a spam burst — the same small gift (1 000, sometimes 5 000)
    // TipBurstLeast..TipBurstMost times, 0.5–2 s apart. Never money: the narrator hands each to TellTip (no ledger entry, no row).
    private void Tips(IReadOnlyList<XocDiaLiveGuest> present, long now, List<XocDiaLiveGuestLine> told)
    {
        var due = _nextTipAt is { } tipAt && now >= tipAt;
        if (_nextTipAt is null || due)
        {
            _nextTipAt = now + Ticks(Delay((TipEvery * 0.8, TipEvery * 1.2)));
        }

        if (due && present.Count > 0)
        {
            var tipper = present[_random.Next(present.Count)].PlayerId;
            if (_random.Next(100) < TipBurstChance)
            {
                var gift = _random.Next(100) < TipBurstFiveChance ? 5_000L : 1_000L;
                var at = now;
                for (var count = _random.Next(TipBurstLeast, TipBurstMost + 1); count > 0; count--)
                {
                    _tips.Add(new TipDue(at, tipper, gift));
                    at += Ticks(Delay(TipBurstGap));
                }
            }
            else
            {
                _tips.Add(new TipDue(now, tipper, XocDiaLiveChatComposer.TipGift(_random)));
            }
        }

        if (_tips.Count == 0)
        {
            return;
        }

        foreach (var tip in _tips.Where(tip => tip.DueAt <= now).OrderBy(tip => tip.DueAt))
        {
            // A guest who left mid-burst tips no more; with the bot settings, the tips a minute are a ceiling of their own.
            if (present.FirstOrDefault(guest => guest.PlayerId == tip.GuestId) is { DisplayName: { Length: > 0 } name } && TakeTipToken(now))
            {
                told.Add(new XocDiaLiveGuestLine(name, string.Empty, tip.Amount));
            }
        }

        _tips.RemoveAll(tip => tip.DueAt <= now);
    }

    // Under _lock: the tips a minute of the bot settings, a burst of at most TipBurstMost (a whole burst goes), refilled on the clock; without
    // the settings, no ceiling — the options never had one.
    private bool TakeTipToken(long now)
    {
        if (_look?.TipsPerMinute is not { } tips)
        {
            return true;
        }

        var perMinute = Math.Clamp((int)tips, 1, 120);
        _tipTokens = _tipsFilledAt is { } filledAt
            ? Math.Min(TipBurstMost, _tipTokens + (_time.GetElapsedTime(filledAt, now).TotalSeconds * perMinute / 60.0))
            : TipBurstMost;
        _tipsFilledAt = now;
        if (_tipTokens < 1)
        {
            return false;
        }

        _tipTokens -= 1;
        return true;
    }

    // Under _lock: the lines a minute (the bot settings' an hour ÷ 60, else the options'), a burst of at most MaxBurst after a quiet while,
    // refilled on the clock.
    private bool TakeToken(long now)
    {
        var perMinute = _look?.ChatPerHour is { } hour ? Math.Max(0, hour / 60.0) : _options.ChatPerMinute;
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

    /// <summary>A line to say at <see cref="DueAt"/>. A call only while its <see cref="Session"/> takes bets.</summary>
    private readonly record struct Line(long DueAt, long GuestId, string Text, long? Session);

    /// <summary>A tip of the dealer due at <see cref="DueAt"/> — one of a burst, or a single gift.</summary>
    private readonly record struct TipDue(long DueAt, long GuestId, long Amount);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Xoc Dia Live bot chat failed; the table goes on without it ({HeldBack} more failures since the last line)")]
        public static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
    }
}

/// <summary>
/// What a guest of Xóc Đĩa Live's table says: the gate it just bet, how it did once the result is told, the real road, a word to the dealer (as
/// "em"/"chị", never the word "dealer"), an idle word that fits the hour, and the small tip it leaves. It decides nothing: <see cref="XocDiaLiveBotChatter"/> asks for a call only
/// of a gate the guest was shown on, a reaction only after the result frame (1956), a cầu line only when the road really runs. Every line is one a
/// player could type: plain text, well under the page's input box (<c>input_chat</c> maxLength 150), no RichText bracket. Slang (the owner's own, a
/// sandbox) rides a bot's <see cref="BotPersonas.SlangChance"/>.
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
        "ăn rồi", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "may ghê", "húp", "lên tiền", "đẹp", "thơm", "về bờ", "trúng rồi", "bát đẹp", "ăn dày",
    ];

    internal static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl", "húp bú rồi", "ngon bú vl", "đỉnh của chóp", "max phê", "ăn dày vl"];

    internal static readonly string[] LostWords =
    [
        "toang", "cay", "tạch", "đen quá", "lại thua", "mất rồi", "hụt rồi", "thôi xong", "bay màu", "gỡ thôi", "xịt rồi", "trật rồi", "bẻ cầu à", "cay thật",
    ];

    internal static readonly string[] LostSlang = ["đen vl", "cay vl", "toang vl", "tạch cmnr", "dcm đen", "clmm", "xui điên người", "cay vcl", "bay sạch vl", "có cl ăn"];

    // Time-neutral small talk: nothing that claims the road or the hour.
    internal static readonly string[] IdleAny =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi", "hello ae", "hồi hộp ghê",
        "căng thật", "vào kèo thôi", "lai rai thôi", "hóng", "666", "=))", "kkk", "xóc đẹp nha", "đánh nhỏ thôi", "vào tay thôi", "máu nhẹ thôi", "gỡ tí thôi",
    ];

    internal static readonly string[] IdleLateNight = ["khuya rồi mà vẫn quất", "đêm dài quá ae", "khuya mà máu ghê", "ngủ muộn soi cầu", "2-3h sáng vẫn chơi", "khuya rồi ngủ đi mà ham"];
    internal static readonly string[] IdleMorning = ["sáng sớm đã chơi", "cà phê soi cầu", "sáng ra làm tí", "sáng sớm xin vía", "sáng ra gỡ tí"];
    internal static readonly string[] IdleNoon = ["trưa làm vài tay", "trưa rảnh quất tí", "nghỉ trưa soi cầu", "cơm trưa xong làm tí"];
    internal static readonly string[] IdleAfternoon = ["chiều rảnh làm tí", "chiều đẹp trời quất tí", "chiều buồn soi cầu", "tan làm làm tí"];
    internal static readonly string[] IdleEvening = ["tối nay vui ghê", "tối rảnh làm tí", "cơm nước xong quất", "tối đẹp trời ghê"];

    // The guest speaks to the dealer (this is a live table) only as "em" or "chị" — never the word "dealer" (the owner, 2026-11-16 round 3). A
    // wish for a side is a wish, never a claim about the road. Without a person's name:
    internal static readonly string[] DealerEmWords =
    [
        "em ơi mở bát đi", "em lắc mạnh tay lên", "em ơi mở nhẹ thôi", "em xóc kỹ vào nha", "em ơi mở bát cái nào", "em xinh quá", "em cho chẵn đi",
        "em cho lẻ đi", "em ơi chờ lâu quá", "em lắc đều tay nha", "em mở chậm thôi hồi hộp quá", "em cười xinh ghê",
    ];

    internal static readonly string[] DealerChiWords =
    [
        "chị ơi mở bát đi", "chị cho chẵn", "chị xóc kỹ vào", "chị ơi lắc mạnh tay", "chị cho ván lẻ nha", "chị xóc đẹp ghê", "chị ơi mở nhẹ thôi",
    ];

    // By the dealer's own name when it is a person's ({0}): still "em {0}" / "chị {0}".
    internal static readonly string[] DealerEmForms =
    [
        "em {0} ơi mở bát đi", "em {0} lắc mạnh tay", "em {0} mở bát cái nào", "em {0} xóc kỹ vào nha", "em {0} mở nhẹ thôi", "em {0} xinh quá",
        "em {0} cho chẵn đi", "em {0} cho lẻ đi", "em {0} lắc lại đi", "em {0} cười xinh ghê", "em {0} mở chậm thôi hồi hộp quá",
    ];

    internal static readonly string[] DealerChiForms =
    [
        "chị {0} cho chẵn đi", "chị {0} xóc kỹ vào", "chị {0} mở bát đi", "chị {0} ơi lắc mạnh tay", "chị {0} cho ván lẻ nha", "chị {0} xóc đẹp ghê",
    ];

    // Out of 100: an "em" line, else a "chị" one.
    private const int DealerEmShare = 65;

    internal static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl", "bú đi ae", "vợ ơi anh gỡ nốt", "máu vl", "bu vào ae", "máu vcl"];

    internal static readonly string[] WonTails = ["", "", "", "", " =))", " hehe", " kkk", " haha", " :D", " ^^"];
    internal static readonly string[] LostTails = ["", "", "", "", " haizz", " hic", " :(", " TT", " =(("];
    internal static readonly string[] IdleTails = ["", "", "", "", " =))", " hehe", " :D", " kkk", " ^^"];

    // The small gifts a bot tips the dealer: the page's own values (XocDiaLiveWire.Tips), weighted as the owner asked (2026-11-16) — 1 000 ~60 %,
    // 5 000 ~28 %, 10 000 ~10 %, above that rare. Never money (TellTip keeps no ledger entry).
    internal static readonly (long Amount, int Weight)[] TipGifts = [(1_000, 60), (5_000, 28), (10_000, 10), (50_000, 1), (100_000, 1)];

    // {0}: the gate the guest just bet. No form says what the bowl holds.
    private static readonly string[] CallForms =
    [
        "{0} thôi", "{0} nha ae", "ván này {0}", "theo {0}", "vào {0}", "{0} đi ae", "tất tay {0}", "{0} nhé", "đánh {0}", "lại {0}", "{0} ơi",
    ];

    // {0}: a gate the result paid, already told by the result frame.
    private static readonly string[] HitForms = ["ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon"];

    // Road lines — said only when the road really runs. {0}: the running side; {1}: the other side.
    private static readonly string[] BetForms = ["cầu bệt {0} rồi", "bệt {0} ghê", "{0} bệt kìa", "theo {0} thôi", "{0} mãi luôn", "{0} miết á", "bệt {0} dài ghê"];
    private static readonly string[] BreakForms = ["sắp gãy bệt thôi", "bẻ {1} phát", "gãy bệt đến nơi", "{1} gỡ phát xem", "bệt {0} mãi cũng gãy"];
    private static readonly string[] JumpForms = ["cầu nhảy 1-1", "1-1 đẹp ghê", "nhảy liên tục ghê", "đảo đều ghê", "theo nhảy không ae", "cầu 1-1 kìa"];
    private static readonly string[] AllRedForms = ["ra 4 đỏ mấy ván liền", "toàn đỏ ghê", "đỏ quá trời đỏ", "4 đỏ miết á"];
    private static readonly string[] AllWhiteForms = ["ra 4 trắng mấy ván liền", "toàn trắng ghê", "trắng quá trời trắng", "4 trắng miết á"];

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

    /// <summary>A single tip a bot leaves the dealer (<see cref="TipGifts"/>: 1 000 most, above 10 000 rare). Money is never moved (TellTip).</summary>
    public static long TipGift(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.Next(TipGifts.Sum(gift => gift.Weight));
        foreach (var (amount, weight) in TipGifts)
        {
            if (roll < weight)
            {
                return amount;
            }

            roll -= weight;
        }

        return TipGifts[^1].Amount;
    }

    /// <summary>
    /// A guest speaking to the dealer, always as "em" (most) or "chị" and never with the word "dealer" (the owner, 2026-11-16 round 3): by
    /// <paramref name="dealerName"/> when it is a person's name (<see cref="IsPersonName"/>), else with no name. A name that would overflow the line
    /// is not used either.
    /// </summary>
    public static string Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var em = random.Next(100) < DealerEmShare;
        if (IsPersonName(dealerName))
        {
            var named = Noise(string.Format(CultureInfo.InvariantCulture, Pick(em ? DealerEmForms : DealerChiForms, random), dealerName!.Trim()), random)
                + Pick(IdleTails, random);
            if (named.Length <= MostLength)
            {
                return named;
            }
        }

        return Noise(Pick(em ? DealerEmWords : DealerChiWords, random), random) + Pick(IdleTails, random);
    }

    /// <summary>
    /// Whether the session's dealer name is a person's, so the guests may say it: letters (and their marks) and spaces only, at least two letters,
    /// and not the page's generic label — "Dealer", "Dealer 05" (the word "dealer", a digit). A RichText bracket is not a letter either.
    /// </summary>
    public static bool IsPersonName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Contains("dealer", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var letters = 0;
        foreach (var c in trimmed)
        {
            if (char.IsLetter(c))
            {
                letters++;
            }
            else if (c != ' ' && char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                return false;
            }
        }

        return letters >= 2;
    }

    /// <summary>
    /// An idle word for the hour: when the road really runs (<paramref name="cau"/>) a minority read it aloud, now and then a word to the dealer
    /// (by <paramref name="dealerName"/> when known), else small talk that fits <paramref name="dayPart"/>. Never a claim about a road that is not there.
    /// </summary>
    public static string Idle(DayPart dayPart, XocDiaLiveCau cau, bool slang, Random random, string? dealerName = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (cau.HasFeature && random.Next(100) < 30)
        {
            return Cau(cau, random);
        }

        if (random.Next(5) == 0)
        {
            return Dealer(dealerName, random);
        }

        var extra = DayExtra(dayPart);
        string core;
        if (slang && random.Next(100) < 35)
        {
            core = Pick(IdleSlang, random);
        }
        else
        {
            var i = random.Next(IdleAny.Length + extra.Length);
            core = i < IdleAny.Length ? IdleAny[i] : extra[i - IdleAny.Length];
        }

        return Noise(core, random) + Pick(IdleTails, random);
    }

    /// <summary>A guest reading the road aloud: the striking all-red/all-white runs first, then the bệt (mostly following it), then the 1-1 jump.</summary>
    public static string Cau(XocDiaLiveCau cau, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (cau.AllRedStreak >= 2 && random.Next(100) < 70)
        {
            return Noise(Pick(AllRedForms, random), random) + Pick(IdleTails, random);
        }

        if (cau.AllWhiteStreak >= 2 && random.Next(100) < 70)
        {
            return Noise(Pick(AllWhiteForms, random), random) + Pick(IdleTails, random);
        }

        if (cau.Side is { } side && cau.Streak >= 3)
        {
            var form = random.Next(100) < 25 ? Pick(BreakForms, random) : Pick(BetForms, random);
            return Noise(string.Format(CultureInfo.InvariantCulture, form, GateWord(side), GateWord(Other(side))), random) + Pick(IdleTails, random);
        }

        if (cau.Alternating)
        {
            return Noise(Pick(JumpForms, random), random) + Pick(IdleTails, random);
        }

        return Noise(Pick(IdleAny, random), random) + Pick(IdleTails, random);
    }

    private static XocDiaLiveGate Other(XocDiaLiveGate side) => side == XocDiaLiveGate.Even ? XocDiaLiveGate.Odd : XocDiaLiveGate.Even;

    private static string[] DayExtra(DayPart dayPart) => dayPart switch
    {
        DayPart.LateNight => IdleLateNight,
        DayPart.Morning => IdleMorning,
        DayPart.Noon => IdleNoon,
        DayPart.Afternoon => IdleAfternoon,
        _ => IdleEvening,
    };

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
