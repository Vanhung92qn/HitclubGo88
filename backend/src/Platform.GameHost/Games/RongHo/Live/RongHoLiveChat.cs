using System.Globalization;
using Games.RongHo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Games.RongHo.Live;

/// <summary>
/// Whether a page of Rồng Hổ Live is open on this host: every live game socket is told the table at least once a second (its heartbeat,
/// C5LiveSocket.Heartbeat), so a seat told within <see cref="Within"/> is a page still there. The guests' chat speaks only to a host with a
/// page to hear it. Any thread.
/// </summary>
internal sealed class RongHoLiveAudience
{
    /// <summary>A page told the table this recently is still open.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(5);

    private long _seenTicks = long.MinValue;

    /// <summary>A seat was told the table at <paramref name="at"/>.</summary>
    public void Seen(DateTimeOffset at) => Interlocked.Exchange(ref _seenTicks, at.UtcTicks);

    public bool WatchedAt(DateTimeOffset now)
    {
        var seen = Interlocked.Read(ref _seenTicks);
        return seen != long.MinValue && now.UtcTicks - seen <= Within.Ticks;
    }
}

/// <summary>What the road the page shows (its last results, newest first) says, read as a player reads it.</summary>
internal enum RongHoLiveRoadKind
{
    /// <summary>The same side four rounds or more running, up to the newest (bệt).</summary>
    Streak,

    /// <summary>The newest round broke a streak of four or more of a side (gãy bệt).</summary>
    Broke,

    /// <summary>Rồng and Hổ taking turns four rounds or more, up to the newest (cầu 1-1).</summary>
    OneByOne,
}

/// <summary>A read of the road: what it says and of which side (the streak's, the broken streak's, or the newest of a 1-1).</summary>
internal readonly record struct RongHoLiveRoad(RongHoLiveRoadKind Kind, RongHoLiveGate Side);

/// <summary>
/// What a guest of Rồng Hổ Live's virtual table says in the page's chat (docs/THIET-KE-RONG-HO-LIVE.md §4.3; the owner's standard of
/// 2026-11-16 for every live page, as Bầu Cua Live's): the family's words (<see cref="RongHoChatComposer"/>, read only — a version's guests
/// never name another's gates, so no colour gate), this page's own Live-only baskets (the dealer lines, the road reads, the crude slang the
/// owner approved for the sandbox) and a call of its suited tie, which the family has not. Every line is kept to what this page takes — no
/// longer than its input box, no "emo::" in words — so a line that does not fit is drawn again, and none is said when none fits. Its emotions
/// are the page's own, <c>"emo::N"</c> (<see cref="RongHoLiveWire.EmotionPrefix"/>), not the family's <c>"emo_N"</c>. Pure: the random source
/// is given.
/// </summary>
internal static class RongHoLiveChatComposer
{
    /// <summary>The page's chat input box (Scenes/c5_rongholive.scene:18801): no guest says more than a player could.</summary>
    public const int MostLength = 100;

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude Live slang is used instead of the family's milder slang (per cent).</summary>
    private const int LiveSlangShare = 45;

    // The page's emotions by mood, read off its own emoji (r001/StringHelper.ts:43-97, the same table as Bầu Cua Live's). Win: 😍 🤗 😆 😀.
    // Loss: 😓 😭 😡 😤. Thinking: 😲 🤨. Idle: 😛 😘 🙃.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    /// <summary>The family's idle words.</summary>
    public static readonly IReadOnlyList<string> IdleWords = RongHoChatComposer.IdleWords;

    /// <summary>The idle words that fit the daytime: the family's, less those about the night ("ai còn thức ko", "tối nay…").</summary>
    public static readonly IReadOnlyList<string> IdleWordsDay =
        [.. IdleWords.Where(word => !word.Contains("thức", StringComparison.Ordinal) && !word.Contains("tối", StringComparison.Ordinal))];

    // The owner's approved slang for the sandbox (2026-11-16, Bầu Cua Live's): the words people really type.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "ngon vl bú"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bu kèo đi", "vl", "gắt vl", "ghê dcm"];

    // A call of the suited tie: the family names no such gate.
    private static readonly string[] SuitedTieCalls =
        ["đồng hoa đi", "Hoà đồng hoa", "xin đồng hoa", "đánh đồng hoa", "đồng hoa ván này", "ôm đồng hoa", "chơi đồng hoa thôi", "đồng hoa ơi"];

    // Lines that talk to the dealer (the owner, 2026-11-16: never the word "dealer"; "em" mostly, "chị" now and then; a wish or a tease, never a
    // claim). {1} is a side's word (Rồng / Hổ). These are said when the dealer has no name of her own.
    private static readonly string[] DealerLines =
    [
        "em ơi lật đẹp đi", "em xinh quá", "em ơi chia bài đi", "em lật nhẹ tay thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá",
        "em hôm nay đẹp ghê", "chị ơi lật đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị chia đẹp lên",
    ];

    // The same, calling her by her own name ({0}): "em {0}" mostly, "chị {0}" now and then. {1} is a side's word.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} lật đẹp đi", "em {0} chia bài đi", "em {0} ra {1} đi", "em {0} lật nhẹ tay",
        "em {0} hôm nay đẹp", "yêu em {0} quá", "em {0} ơi lật đi nào", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} chia đẹp lên",
        "chị {0} cho {1} đi",
    ];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // A dealer's name that would make a line longer than this is not used: the line is said without it.
    private const int MostNamedLineLength = 50;

    // Reads of the road, said only of what the road the page shows says (RoadOf). {0} is the side's word.
    private static readonly string[] StreakReads =
        ["{0} bệt rồi", "bệt {0} đẹp", "theo bệt {0}", "{0} về liên tục", "lại {0} nữa", "{0} đang nóng", "ôm {0} tiếp thôi", "{0} ra mãi"];

    private static readonly string[] BrokeReads = ["gãy bệt {0} rồi", "bệt {0} gãy", "hết bệt {0}", "{0} gãy rồi ae", "bệt {0} toang"];

    private static readonly string[] OneByOneReads = ["cầu 1-1 đẹp", "1-1 đều ghê", "cầu nhảy 1-1", "đánh theo 1-1 đi", "1-1 tiếp ae"];

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): mostly the smallest — 1K about 60 %, 5K 28 %,
    /// 10K 10 % — and over 10K rare (20K and 50K, 1 % each). All the page's own gifts (RongHoLiveWire.Gifts).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a burst repeats: the smallest two (<see cref="BurstTip"/>).</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    // How the shares add up (1 000), and of a burst how often its gift is the smallest (per cent; else 5K).
    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    // The road a read looks at: the newest rounds, at least this many in a row to say anything.
    private const int RoadLeast = 4;

    /// <summary>A call of <paramref name="gate"/> (1–4, this version's), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!RongHoLiveGates.TryGateOfId(gate, out var known))
        {
            throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Rồng Hổ Live gate is 1 to 4.");
        }

        // Rồng, Hổ and Hoà are the family's gates 1–3 (Gate.Dragon, Gate.Tiger, Gate.Tie): its calls name them.
        return known == RongHoLiveGate.SuitedTie
            ? Fitting(() => Pick(SuitedTieCalls, random))
            : Fitting(() => RongHoChatComposer.Call(gate, slang, random));
    }

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => RongHoChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => RongHoChatComposer.Lost(slang, random));

    /// <summary>An idle word, taking the night's words only when it is night (<see cref="DayPart.Evening"/> or <see cref="DayPart.LateNight"/>).</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        var words = part is DayPart.Evening or DayPart.LateNight ? IdleWords : IdleWordsDay;
        return Fitting(() => RongHoChatComposer.Idle(words, slang, random));
    }

    /// <summary>
    /// A line talking to the dealer, or none that fits — "em" or "chị", never the word "dealer" (the owner, 2026-11-16): by her own name
    /// (<see cref="PersonNameOf"/> what the table shows) when she has one that keeps the line short, every such line naming her; else "em"/"chị" alone.
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        if (name is not null)
        {
            var named = Fitting(() => Spoken(Pick(NamedDealerLines, random), name, random), MostNamedLineLength);
            if (named is not null)
            {
                return named;
            }
        }

        return Fitting(() => Spoken(Pick(DealerLines, random), "", random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's: the upstream's <c>dealerName</c>, e.g. "HINNY"), or none: the word
    /// "dealer" dropped, what is left must be a person's name — letters only. A generic "Dealer 05" has none. The page shows it in capitals
    /// (r000/C5_RHLViewController.ts:711); a guest writes it as people do, first letter capital.
    /// </summary>
    public static string? PersonNameOf(string? dealerName)
    {
        if (string.IsNullOrWhiteSpace(dealerName))
        {
            return null;
        }

        var words = dealerName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Equals(DealerWord, StringComparison.OrdinalIgnoreCase))
            .Select(word => word.Length > 1 ? char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant() : word.ToUpperInvariant())
            .ToList();
        var name = string.Join(' ', words);
        return name.Length > 0 && name.All(IsNameCharacter) && !name.Contains(DealerWord, StringComparison.OrdinalIgnoreCase) ? name : null;
    }

    /// <summary>
    /// What the road <paramref name="recentResults"/> (the Dealer results the page shows, newest first, result_raw strings) says, or nothing: a
    /// streak of Rồng or Hổ of four or more up to the newest; else a streak of four or more broken by the newest; else Rồng and Hổ taking turns
    /// four rounds or more. Pure, and truthful — a player reading the same road sees the same (CLAUDE.md rule 17: a bot says only what a player
    /// could see). A tie counts as itself: it breaks a streak and a 1-1, as it does on the page's road.
    /// </summary>
    public static RongHoLiveRoad? RoadOf(IReadOnlyList<string> recentResults)
    {
        ArgumentNullException.ThrowIfNull(recentResults);
        var sides = new List<RongHoLiveGate>();
        foreach (var raw in recentResults)
        {
            if (RongHoLiveGates.WinnerOf(raw) is not { } winner)
            {
                break;
            }

            sides.Add(winner);
        }

        if (sides.Count < RoadLeast)
        {
            return null;
        }

        static bool IsSide(RongHoLiveGate gate) => gate is RongHoLiveGate.Dragon or RongHoLiveGate.Tiger;

        if (IsSide(sides[0]) && Run(sides, 0) >= RoadLeast)
        {
            return new RongHoLiveRoad(RongHoLiveRoadKind.Streak, sides[0]);
        }

        if (sides.Count > RoadLeast && IsSide(sides[1]) && sides[0] != sides[1] && Run(sides, 1) >= RoadLeast)
        {
            return new RongHoLiveRoad(RongHoLiveRoadKind.Broke, sides[1]);
        }

        var turns = 1;
        while (turns < sides.Count && IsSide(sides[turns]) && IsSide(sides[turns - 1]) && sides[turns] != sides[turns - 1])
        {
            turns++;
        }

        return turns >= RoadLeast ? new RongHoLiveRoad(RongHoLiveRoadKind.OneByOne, sides[0]) : null;

        static int Run(IReadOnlyList<RongHoLiveGate> sides, int from)
        {
            var count = 1;
            while (from + count < sides.Count && sides[from + count] == sides[from])
            {
                count++;
            }

            return count;
        }
    }

    /// <summary>A line reading <paramref name="road"/>, or none that fits.</summary>
    public static string? RoadRead(RongHoLiveRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var pool = road.Kind switch
        {
            RongHoLiveRoadKind.Streak => StreakReads,
            RongHoLiveRoadKind.Broke => BrokeReads,
            _ => OneByOneReads,
        };
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(pool, random), RongHoLiveGates.WordOf(road.Side)));
    }

    /// <summary>A gift a guest tips the dealer, drawn by <see cref="TipShares"/>.</summary>
    public static long Tip(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var draw = random.Next(TipShareTotal);
        foreach (var (amount, perMille) in TipShares)
        {
            if (draw < perMille)
            {
                return amount;
            }

            draw -= perMille;
        }

        return TipShares[^1].Amount;
    }

    /// <summary>The gift a burst of tips repeats: the smallest, now and then 5K.</summary>
    public static long BurstTip(Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.Next(100) < BurstSmallestShare ? BurstTips[0] : BurstTips[1];
    }

    /// <summary>One of <paramref name="mood"/>'s emotions as the page writes one: "emo::N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return RongHoLiveWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the page shows <paramref name="line"/> as written: not empty, not too long, nothing it would take for an emotion.</summary>
    public static bool Fits(string line, int mostLength = MostLength)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= mostLength && !line.Contains(RongHoLiveWire.EmotionPrefix, StringComparison.Ordinal)
               && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Fitting(Func<string> draw, int mostLength = MostLength)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (draw() is var line && Fits(line, mostLength))
            {
                return line;
            }
        }

        return null;
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];

    // A letter of a name, its space, or a mark that a decomposed Vietnamese letter carries.
    private static bool IsNameCharacter(char character) =>
        character == ' ' || char.IsLetter(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;

    // A dealer line as said: {0} the dealer's name, {1} a side's word (Rồng / Hổ, drawn only when the line names one).
    private static string Spoken(string line, string name, Random random) =>
        string.Format(
            CultureInfo.InvariantCulture,
            line,
            name,
            line.Contains("{1}", StringComparison.Ordinal) ? RongHoLiveGates.WordOf(random.Next(2) == 0 ? RongHoLiveGate.Dragon : RongHoLiveGate.Tiger) : "");
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct RongHoLiveGuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift amount (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct RongHoLiveGuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record RongHoLiveChatTurn(IReadOnlyList<RongHoLiveGuestLine> Lines, IReadOnlyList<RongHoLiveGuestTip> Tips)
{
    public static RongHoLiveChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, whether a page is open on this host, the part of the day, the table as this host reads
/// it, the plan of our round, the guests of that plan and those at the table now (names only), and the Dealer results the page's road shows
/// (newest first).
/// </summary>
internal sealed record RongHoLiveChatSight(
    DateTimeOffset Now,
    bool Watched,
    DayPart Part,
    LiveTableRead? Table,
    RongHoLiveVirtualRound? Plan,
    IReadOnlyList<RongHoBot> RoundGuests,
    IReadOnlyList<RongHoBot> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of Rồng Hổ Live's virtual table talk, and what they say (docs/THIET-KE-RONG-HO-LIVE.md §4.3; the owner's standard of
/// 2026-11-16, at the live pages' density since the owner's 7th note of 2026-11-17 for every C5 game — "chat ảo RẤT ít": the first pace, Bầu Cua
/// Live's, said about a line a minute and never reached its ceiling; now as Xóc Đĩa C5's, Tài Xỉu Live's and Xóc Đĩa Live's): asked once a turn, it answers the lines to tell and the tips to show. It reads only what every page was shown — the
/// plan's chips, the Dealer's result, the road — and claims nothing a player could see is false: a call names the gate its guest just put the
/// most on; a road read says what the shown road says; a reaction is by the rules on the Dealer's result; a dealer line, an idle word and a tip
/// name nothing false. No guest answers another (the owner, 2026-11-16). The room's ceiling is <see cref="LinesPerMinute"/> lines a minute
/// with a burst of <see cref="MostBurst"/>; the tips have their own, <see cref="TipsPerMinute"/> with a burst of <see cref="TipBurstMost"/>.
/// Nothing is said while no page is open here, and nothing waits for one. One caller at a time: not thread-safe (its random source with it).
/// </summary>
internal sealed class RongHoLiveChatPace(ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random)
{
    /// <summary>Between two idle lines: this, and up to as much again (every 10–20 s; 305/306 speak idly every 6 s).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while (305/306's burst).</summary>
    public const int MostBurst = 5;

    /// <summary>Of the tip turns, how many are a burst: one guest tapping the same small gift again and again (per cent).</summary>
    public const int TipBurstPercent = 25;

    /// <summary>The fewest tips in a burst.</summary>
    public const int TipBurstLeast = 2;

    /// <summary>The most tips in a burst — and the tips' ceiling holds as many at once.</summary>
    public const int TipBurstMost = 3; // owner 2026-11-17: a tip burst is 2-3, no more.

    /// <summary>How often a guest calls its gate at its first chips of a round (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>How often a round whose road says something has a guest read it (per mille; Tài Xỉu Live's 55 %).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    /// <summary>The lines' ceiling a minute: however many guests there are, the room says no more.</summary>
    public int LinesPerMinute { get; } = Math.Clamp(linesPerMinute, 1, 60);

    /// <summary>Between two tip turns: this, and up to half as much again.</summary>
    public TimeSpan TipEvery { get; } = TimeSpan.FromSeconds(Math.Clamp(tipEverySeconds, 1, 3600));

    /// <summary>The tips' own ceiling a minute.</summary>
    public int TipsPerMinute { get; } = Math.Clamp(tipsPerMinute, 1, 120);

    // The share of calls, reactions, idle lines that are an emotion rather than words, and of idle lines that talk to the dealer (per cent).
    private const int CallEmotionShare = 20;
    private const int ReactionEmotionShare = 40;
    private const int IdleEmotionShare = 25;
    private const int DealerShareOfIdle = 25;

    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));
    private static readonly (TimeSpan Least, TimeSpan Most) TipBurstGap = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));

    private readonly List<Waiting> _waiting = [];
    private readonly HashSet<long> _called = [];
    private long _callRound = -1;
    private long _roadRound = -1;
    private long _unrevealedRound = -1;
    private long _reactionRound = -1;
    private double _tokens = MostBurst;
    private double _tipTokens = TipBurstMost;
    private DateTimeOffset? _refilledAt;
    private DateTimeOffset? _nextIdle;
    private DateTimeOffset? _nextTip;

    public RongHoLiveChatTurn Turn(RongHoLiveChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var now = sight.Now;
        if (!sight.Watched)
        {
            // Nobody to hear: nothing said, nothing kept for later; the first idle line and tip come a while after a page opens.
            _waiting.Clear();
            _nextIdle = null;
            _nextTip = null;
            return RongHoLiveChatTurn.Nothing;
        }

        Refill(now);
        _nextIdle ??= now + Delay((IdleEvery, IdleEvery * 2));
        _nextTip ??= now + Delay(TipWait);
        var round = sight.Table?.Round;
        Calls(sight, round, now);
        Reactions(sight, round, now);
        Idle(sight, now);
        Tips(sight, now);
        return Due(round, now);
    }

    private (TimeSpan Least, TimeSpan Most) TipWait => (TipEvery, TipEvery + (TipEvery / 2));

    private void Calls(RongHoLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
    {
        if (round is not { Status: LiveBetRoundStatus.Open } || sight.Plan is not { } plan || plan.SessionId != round.SessionId)
        {
            return;
        }

        if (_callRound != round.Id)
        {
            _callRound = round.Id;
            _called.Clear();
        }

        var elapsed = now - round.OpensAt;
        foreach (var guest in plan.Bets.Where(bet => bet.At <= elapsed).GroupBy(bet => bet.PlayerId))
        {
            if (!_called.Add(guest.Key) || elapsed - guest.Min(bet => bet.At) > CallFreshness || random.Next(1000) >= CallChance
                || NameOf(sight.RoundGuests, guest.Key) is not { } name)
            {
                continue;
            }

            var gate = guest.GroupBy(bet => bet.Gate).OrderByDescending(chips => chips.Sum(bet => bet.Amount)).ThenBy(chips => chips.Key).First().Key;
            var text = random.Next(100) < CallEmotionShare
                ? RongHoLiveChatComposer.Emotion(RongHoLiveChatComposer.ThinkingEmotions, random)
                : RongHoLiveChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        RoadRead(sight, round, now);
    }

    private void RoadRead(RongHoLiveChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the shown road says something and a guest is at the table, a guest reads it — a call of its own.
        if (_roadRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= RoadReadChance
            || RongHoLiveChatComposer.RoadOf(sight.RecentResults) is not { } road)
        {
            return;
        }

        _roadRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, RongHoLiveChatComposer.RoadRead(road, random), round.Id);
    }

    private void Reactions(RongHoLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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

        // A result this turn sees come: never one that was out before a page opened here, never twice.
        if (_unrevealedRound != round.Id || _reactionRound == round.Id)
        {
            return;
        }

        _reactionRound = round.Id;
        if (dealer.ResultRaw is not { } raw || rules.Returns(raw) is not { } returns)
        {
            return;
        }

        foreach (var guest in plan.Bets.GroupBy(bet => bet.PlayerId))
        {
            var net = guest.Sum(bet => (bet.Amount * (long)returns.GetValueOrDefault(bet.Gate) / LiveSettlement.BasisPoints) - bet.Amount);
            if (net == 0 || random.Next(1000) >= ReactionChance || NameOf(sight.RoundGuests, guest.Key) is not { } name)
            {
                continue;
            }

            var won = net > 0;
            var text = random.Next(100) < ReactionEmotionShare
                ? RongHoLiveChatComposer.Emotion(won ? RongHoLiveChatComposer.WinEmotions : RongHoLiveChatComposer.LossEmotions, random)
                : won ? RongHoLiveChatComposer.Won(Slang(guest.Key), random) : RongHoLiveChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(RongHoLiveChatSight sight, DateTimeOffset now)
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
        string? text;
        if (random.Next(100) < DealerShareOfIdle)
        {
            // To the dealer the page shows: by her own name when she has one (the table's, as the page reads it).
            text = RongHoLiveChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = random.Next(100) < IdleEmotionShare
                ? RongHoLiveChatComposer.Emotion(RongHoLiveChatComposer.IdleEmotions, random)
                : RongHoLiveChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(RongHoLiveChatSight sight, DateTimeOffset now)
    {
        if (now < _nextTip)
        {
            return;
        }

        var wait = Delay(TipWait);
        _nextTip = now + wait;
        if (sight.AtTable.Count == 0)
        {
            return;
        }

        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        if (random.Next(100) >= TipBurstPercent)
        {
            Tip(now, guest.DisplayName, RongHoLiveChatComposer.Tip(random));
            return;
        }

        // A burst: the guest taps one small gift again and again, a moment apart. The next turn waits from its last tip.
        var amount = RongHoLiveChatComposer.BurstTip(random);
        var count = TipBurstLeast + random.Next(TipBurstMost - TipBurstLeast + 1);
        var at = now;
        for (var i = 0; i < count; i++)
        {
            if (i > 0)
            {
                at += Delay(TipBurstGap);
            }

            Tip(at, guest.DisplayName, amount);
        }

        _nextTip = at + wait;
    }

    private RongHoLiveChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<RongHoLiveGuestLine>();
        var tips = new List<RongHoLiveGuestTip>();
        for (var i = 0; i < _waiting.Count;)
        {
            var wait = _waiting[i];
            if (wait.DueAt > now)
            {
                i++;
                continue;
            }

            _waiting.RemoveAt(i);
            if (wait.Amount is { } amount)
            {
                // A tip is shown under the tips' own ceiling, not the lines': it is no line, and a burst is many at once.
                if (_tipTokens >= 1)
                {
                    _tipTokens -= 1;
                    tips.Add(new RongHoLiveGuestTip(wait.Name, amount));
                }

                continue;
            }

            if (wait.Round is { } called && (round is not { Status: LiveBetRoundStatus.Open } || round.Id != called))
            {
                // A call is of its round's betting: once it closes, it is not said.
                continue;
            }

            if (_tokens < 1)
            {
                continue;
            }

            _tokens -= 1;
            lines.Add(new RongHoLiveGuestLine(wait.Name, wait.Text!));
        }

        return new RongHoLiveChatTurn(lines, tips);
    }

    private void Wait(DateTimeOffset dueAt, string name, string? text, long? round)
    {
        if (text is not null)
        {
            _waiting.Add(new Waiting(dueAt, name, text, round, Amount: null));
        }
    }

    private void Tip(DateTimeOffset dueAt, string name, long amount) => _waiting.Add(new Waiting(dueAt, name, Text: null, Round: null, amount));

    private void Refill(DateTimeOffset now)
    {
        if (_refilledAt is { } last && now > last)
        {
            var minutes = (now - last).TotalMinutes;
            _tokens = Math.Min(MostBurst, _tokens + (minutes * LinesPerMinute));
            _tipTokens = Math.Min(TipBurstMost, _tipTokens + (minutes * TipsPerMinute));
        }

        _refilledAt = now;
    }

    // Whether a line of this guest reaches for slang — its tier's way, as the family's guests (BotPersonas.SlangChance).
    private bool Slang(long guestId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * random.NextDouble());

    private static string? NameOf(IReadOnlyList<RongHoBot> guests, long playerId)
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

    // A line (Text) or a tip (Amount) due at DueAt; a call carries its round (said only while that round takes bets).
    private readonly record struct Waiting(DateTimeOffset DueAt, string Name, string? Text, long? Round, long? Amount);
}

/// <summary>
/// Rồng Hổ Live's guests talk in its chat room on EVERY host (docs/THIET-KE-RONG-HO-LIVE.md §4.3): once a second it shows the pace what this
/// host's pages were shown and tells its lines — and its virtual tips — to this host's chat sockets (ILivestreamChat.Tell / TellTip: the host's
/// memory, no row, no money; a tip shows as DEALER_TIPS with no ledger). Off unless the virtual table and its chat are both on. Chat is
/// decoration: nothing it does fails anything else; a failure is logged and the next second goes on.
/// </summary>
internal sealed partial class RongHoLiveBotChatter(
    RongHoLiveBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    RongHoLiveVirtualTable table,
    RongHoLiveCrowd crowd,
    RongHoLiveAudience audience,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<RongHoLiveBotChatter> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the road from: the page's road shows 35, a read needs no more than these.</summary>
    private const int RecentResults = 12;

    private const short GameId = RongHoLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.ChatOn || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new RongHoLiveChatPace(rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random());
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var sight = SightAt(time.GetUtcNow());
                var turn = pace.Turn(sight);
                foreach (var line in turn.Lines)
                {
                    chat.Tell(GameId, line.Name, line.Text);
                }

                foreach (var tip in turn.Tips)
                {
                    // The dealer the tip names is this table's now (owner 2026-11-17): the frame shows "<User> đã tip <dealer>", not a fallback.
                    chat.TellTip(GameId, tip.Name, tip.Amount, sight.Table?.Dealer?.DealerName);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (failures.TryWrite(out var heldBack))
                {
                    ChatFailed(logger, ex, heldBack);
                }
            }
        }
    }

    private RongHoLiveChatSight SightAt(DateTimeOffset now)
    {
        var watched = audience.WatchedAt(now);
        var view = watched ? desk.TableOf(GameId) : null;
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new RongHoLiveChatSight(
            now,
            watched,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            watched ? crowd.GuestsAt(now) : [],
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rồng Hổ Live's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
