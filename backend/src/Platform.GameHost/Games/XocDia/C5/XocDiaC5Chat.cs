using System.Globalization;
using Games.XocDia;
using Games.XocDia.C5;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// Whether a page of a C5 Xóc Đĩa version is open on this host: every live game socket is told the table at least once a second (its heartbeat),
/// so a seat told within <see cref="Within"/> is a page still there. The guests' chat speaks only to a host with a page to hear it. Any thread.
/// </summary>
internal sealed class XocDiaC5Audience<TVersion>
    where TVersion : IXocDiaC5Version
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

/// <summary>
/// The road of the Dealer's results as the page shows it (its <c>history</c>, newest first) — what a guest may say of it, and only what is
/// there (CLAUDE.md rule 17: a bot says only what a player could see): the parity running and for how long, whether it just broke a run, whether
/// it jumps one by one, and how many 4 Đỏ or 4 Trắng came in a row. Pure.
/// </summary>
internal readonly record struct XocDiaC5Road(Gate? Side, int Streak, Gate? BrokenSide, int BrokenStreak, bool Alternating, int FourRedStreak, int FourWhiteStreak)
{
    /// <summary>A parity run this long is a "bệt".</summary>
    public const int LeastStreak = 4;

    /// <summary>A run this long that just broke is worth a word.</summary>
    public const int LeastBroken = 3;

    /// <summary>One-by-one this many rounds is a "cầu 1-1".</summary>
    public const int LeastAlternating = 4;

    /// <summary>Whether there is anything on the road to say.</summary>
    public bool HasFeature =>
        Streak >= LeastStreak || BrokenStreak >= LeastBroken || Alternating || FourRedStreak >= 2 || FourWhiteStreak >= 2;

    public static XocDiaC5Road From(IEnumerable<string> resultRawNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(resultRawNewestFirst);
        var reds = new List<int>();
        foreach (var raw in resultRawNewestFirst)
        {
            if (!XocDiaC5Gates.TryReadReds(raw, out var count))
            {
                break; // the road the page draws stops at a result it cannot read.
            }

            reds.Add(count);
        }

        if (reds.Count == 0)
        {
            return default;
        }

        var parity = reds.Select(red => red % 2 == 0 ? Gate.Even : Gate.Odd).ToList();
        var streak = Run(parity, 0);
        var broken = streak == 1 && parity.Count > 1 ? Run(parity, 1) : 0;
        var alternating = parity.Count >= LeastAlternating && Enumerable.Range(1, LeastAlternating - 1).All(i => parity[i] != parity[i - 1]);
        return new XocDiaC5Road(
            parity[0],
            streak,
            broken > 0 ? parity[1] : null,
            broken,
            alternating,
            reds.TakeWhile(red => red == XocDiaC5Gates.MostReds).Count(),
            reds.TakeWhile(red => red == 0).Count());
    }

    private static int Run(List<Gate> sides, int from)
    {
        var count = 0;
        for (var i = from; i < sides.Count && sides[i] == sides[from]; i++)
        {
            count++;
        }

        return count;
    }
}

/// <summary>
/// What a guest of a C5 Xóc Đĩa virtual table says in the page's chat (docs/THIET-KE-XOC-DIA-C5.md §6; the owner's round 3 of 2026-11-16 for
/// every live page: reads the real road, fits the hour, talks to the dealer as "em" or "chị" and never with the word "dealer", uses the street slang
/// approved for the sandbox, tips the dealer in virtual gifts; no guest answers another). Every line is kept to what the page shows: it drops a
/// line with a word longer than <see cref="MostWordLength"/> (r001/C5XDLChatController.ts:111, 184), and its box takes 60 (321) — so a line
/// that does not fit is drawn again, and none is said when none fits. Its emotions are the page's own, <c>"emo::N"</c> (r007/C5XDLHelper.ts:87-141).
/// Pure: the random source is given.
/// </summary>
internal static class XocDiaC5ChatComposer
{
    /// <summary>The longest word the page shows: a word is what lies between two spaces, in UTF-16 units, as JavaScript counts it.</summary>
    public const int MostWordLength = XocDiaC5Hosting.MostWordLength;

    /// <summary>The longest line a guest says: Xóc Đĩa Techplay's chat box (scenes/C5XocDiaLiveScene.scene:12847) — no guest says more than a player could.</summary>
    public const int MostLength = 60;

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>The page's emotion prefix (r007/C5XDLHelper.ts:87-88, 143-145).</summary>
    public const string EmotionPrefix = "emo::";

    // The page's emotions by mood, read off its own emoji (r007/C5XDLHelper.ts:87-141). Win: 😍 🤗 😆 😀. Loss: 😓 😭 😡 😤. Thinking: 😲 🤨.
    // Idle: 😛 😘 🙃.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    // Of a slang line, how often the owner's crude slang rather than the milder kind (per cent).
    private const int CrudeShare = 45;

    // {0}: the gate the guest just bet. No form says what the bowl holds.
    private static readonly string[] CallForms = ["{0} thôi", "{0} nha ae", "ván này {0}", "theo {0}", "vào {0}", "{0} đi ae", "tất tay {0}", "{0} nhé", "đánh {0}", "lại {0}"];
    private static readonly string[] CallSlang = ["{0} đi dcm", "bú {0} thôi", "{0} húp", "quất {0} vl"];

    // {0}: a gate the result paid the guest on.
    private static readonly string[] HitForms = ["ăn {0} rồi", "{0} về", "trúng {0}", "{0} đẹp", "biết ngay {0}", "{0} ngon"];
    private static readonly string[] WonWords = ["ăn rồi", "ngon", "ngon quá", "lãi rồi", "có ăn", "chuẩn", "may ghê", "húp", "lên tiền", "về bờ", "bát đẹp", "ăn dày"];
    private static readonly string[] WonSlang = ["ngon vl", "húp trọn", "đỉnh vl", "dễ vl", "bú đẹp vl", "ngon dcm", "bú no nê", "vào bờ dcm", "bú sạch"];
    private static readonly string[] LostWords = ["toang", "cay", "tạch", "đen quá", "lại thua", "mất rồi", "hụt rồi", "thôi xong", "bay màu", "gỡ thôi", "xịt rồi", "cay thật"];
    private static readonly string[] LostSlang = ["đen vl", "cay vl", "dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];

    // Small talk that claims neither the road nor the hour; and the hour's own (a night line only at night, owner 2026-11-16).
    private static readonly string[] IdleAny =
    [
        "chào cả nhà", "chơi nhẹ thôi", "vui là chính", "soi cầu đi ae", "xin vía ae", "chúc ae may mắn", "alo ae", "ae ơi", "hồi hộp ghê", "căng thật",
        "vào kèo thôi", "lai rai thôi", "hóng", "666", "=))", "kkk", "xóc đẹp nha", "đánh nhỏ thôi", "máu nhẹ thôi", "gỡ tí thôi",
    ];

    private static readonly string[] IdleLateNight = ["khuya rồi vẫn quất", "ai còn thức ko", "đêm dài quá ae", "khuya mà máu ghê", "khuya rồi ngủ đi"];
    private static readonly string[] IdleMorning = ["sáng sớm đã chơi", "cà phê soi cầu", "sáng ra làm tí", "sáng sớm xin vía"];
    private static readonly string[] IdleNoon = ["trưa làm vài tay", "trưa rảnh quất tí", "nghỉ trưa soi cầu"];
    private static readonly string[] IdleAfternoon = ["chiều rảnh làm tí", "chiều buồn soi cầu", "tan làm làm tí"];
    private static readonly string[] IdleEvening = ["tối nay vui ghê", "tối rảnh làm tí", "cơm xong quất tí", "ai còn thức ko"];
    private static readonly string[] IdleSlang = ["vl", "vãi", "căng vl", "hóng vl", "bú đi ae", "máu vl", "bu kèo đi", "gắt vl", "ghê dcm"];

    // To the dealer: "em" mostly, "chị" now and then, never the word "dealer" (the owner, 2026-11-16). A wish, never a claim of the bowl.
    private static readonly string[] DealerEmWords =
        ["em ơi mở bát đi", "em lắc mạnh tay lên", "em ơi mở nhẹ thôi", "em xóc kỹ vào nha", "em xinh quá", "em cho chẵn đi", "em cho lẻ đi", "em lắc đều tay nha", "em cười xinh ghê"];

    private static readonly string[] DealerChiWords = ["chị ơi mở bát đi", "chị cho chẵn", "chị xóc kỹ vào", "chị ơi lắc mạnh tay", "chị cho ván lẻ nha", "chị xóc đẹp ghê"];

    // By the dealer's own name ({0}) when the table shows a person's ("Cheez" on 321 — the owner's standard: call her by it).
    private static readonly string[] DealerEmForms =
        ["em {0} ơi mở bát đi", "em {0} lắc mạnh tay", "em {0} xóc kỹ vào nha", "em {0} mở nhẹ thôi", "em {0} xinh quá", "em {0} cho chẵn đi", "em {0} cho lẻ đi", "{0} ơi mở bát đi", "yêu em {0} quá"];

    private static readonly string[] DealerChiForms = ["chị {0} cho chẵn đi", "chị {0} xóc kỹ vào", "chị {0} mở bát đi", "chị {0} cho ván lẻ nha", "chị {0} xóc đẹp ghê"];

    private const int DealerEmShare = 65;

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // The road, said only when it is there. {0}: the side running (or that ran); {1}: the other.
    private static readonly string[] StreakForms = ["cầu bệt {0} rồi", "bệt {0} ghê", "{0} bệt kìa", "theo {0} thôi", "{0} mãi luôn", "{0} miết á"];
    private static readonly string[] BrokenForms = ["gãy bệt {0} rồi", "bẻ cầu rồi ae", "hết bệt {0}", "{1} bẻ rồi kìa"];
    private static readonly string[] JumpForms = ["cầu nhảy 1-1", "1-1 đẹp ghê", "nhảy liên tục ghê", "đảo đều ghê", "cầu 1-1 kìa"];
    private static readonly string[] FourRedForms = ["4 đỏ mấy ván liền", "toàn đỏ ghê", "4 đỏ miết á"];
    private static readonly string[] FourWhiteForms = ["4 trắng mấy ván liền", "toàn trắng ghê", "4 trắng miết á"];

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): 1K about 60 %, 5K 28 %, 10K 10 %, over 10K
    /// rare (20K and 50K, 1 % each). All the page's own gifts (<see cref="XocDiaC5Wire.Gifts"/>).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a burst repeats: the smallest two.</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A gate in the words players type for it.</summary>
    public static string GateWord(Gate gate) => gate switch
    {
        Gate.Even => "chẵn",
        Gate.Odd => "lẻ",
        Gate.FourRed => "4 đỏ",
        Gate.FourWhite => "4 trắng",
        Gate.ThreeRed => "3 đỏ",
        Gate.ThreeWhite => "3 trắng",
        Gate.DoublePair => "sấp đôi",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };

    /// <summary>A guest's call of the gate it just bet, or none that fits.</summary>
    public static string? Call(Gate gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(slang && random.Next(100) < CrudeShare ? CallSlang : CallForms, random), GateWord(gate)));
    }

    /// <summary>A guest the result paid: now and then naming a gate it won on.</summary>
    public static string? Won(Gate wonOn, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < CrudeShare)
        {
            return Fitting(() => Pick(WonSlang, random));
        }

        return random.Next(100) < 40
            ? Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(HitForms, random), GateWord(wonOn)))
            : Fitting(() => Pick(WonWords, random));
    }

    /// <summary>A guest the round took money from.</summary>
    public static string? Lost(bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Fitting(() => Pick(slang && random.Next(100) < CrudeShare ? LostSlang : LostWords, random));
    }

    /// <summary>Small talk that fits the hour: a night line only in the evening or late at night.</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < CrudeShare)
        {
            return Fitting(() => Pick(IdleSlang, random));
        }

        var hour = part switch
        {
            DayPart.LateNight => IdleLateNight,
            DayPart.Morning => IdleMorning,
            DayPart.Noon => IdleNoon,
            DayPart.Afternoon => IdleAfternoon,
            _ => IdleEvening,
        };
        return Fitting(() => Pick(random.Next(100) < 30 ? hour : IdleAny, random));
    }

    /// <summary>
    /// A line to the dealer, or none that fits — "em" or "chị", never the word "dealer": by her own name (<see cref="PersonNameOf"/> what the
    /// table shows) when she has one, else "em"/"chị" alone.
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var em = random.Next(100) < DealerEmShare;
        if (PersonNameOf(dealerName) is { } name
            && Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(em ? DealerEmForms : DealerChiForms, random), name)) is { } named)
        {
            return named;
        }

        return Fitting(() => Pick(em ? DealerEmWords : DealerChiWords, random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's), or none: the word "dealer" dropped, what is left must be a person's
    /// name — letters only — whose every word the page shows. A generic "Dealer 05" has none.
    /// </summary>
    public static string? PersonNameOf(string? dealerName)
    {
        if (string.IsNullOrWhiteSpace(dealerName))
        {
            return null;
        }

        var name = string.Join(' ', dealerName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Equals(DealerWord, StringComparison.OrdinalIgnoreCase)));
        return name.Length > 0 && name.All(IsNameCharacter) && !name.Contains(DealerWord, StringComparison.OrdinalIgnoreCase) && Fits(name)
            ? name
            : null;
    }

    /// <summary>A read of the road, or none: only when it has something to say (<see cref="XocDiaC5Road.HasFeature"/>).</summary>
    public static string? Road(XocDiaC5Road road, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (road.FourRedStreak >= 2)
        {
            return Fitting(() => Pick(FourRedForms, random));
        }

        if (road.FourWhiteStreak >= 2)
        {
            return Fitting(() => Pick(FourWhiteForms, random));
        }

        if (road is { Side: { } side, Streak: >= XocDiaC5Road.LeastStreak })
        {
            return Fitting(() => Sided(Pick(StreakForms, random), side));
        }

        if (road is { BrokenSide: { } brokenSide, BrokenStreak: >= XocDiaC5Road.LeastBroken })
        {
            return Fitting(() => Sided(Pick(BrokenForms, random), brokenSide));
        }

        return road.Alternating ? Fitting(() => Pick(JumpForms, random)) : null;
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
        return EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the page shows <paramref name="line"/> as written: not too long, no word too long, nothing it would take for an emotion.</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength
            && !line.Contains(EmotionPrefix, StringComparison.Ordinal)
            && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase)
            && line.Split(' ').All(word => word.Length <= MostWordLength);
    }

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

    private static string Sided(string form, Gate side) =>
        string.Format(CultureInfo.InvariantCulture, form, GateWord(side), GateWord(side == Gate.Even ? Gate.Odd : Gate.Even));

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];

    // A letter of a name, its space, or a mark that a decomposed Vietnamese letter carries.
    private static bool IsNameCharacter(char character) =>
        character == ' ' || char.IsLetter(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct XocDiaC5GuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct XocDiaC5GuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record XocDiaC5ChatTurn(IReadOnlyList<XocDiaC5GuestLine> Lines, IReadOnlyList<XocDiaC5GuestTip> Tips)
{
    public static XocDiaC5ChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, whether a page is open on this host, the part of the day, the table as this host reads it,
/// the plan of our round (the chips every page is shown), the guests of that plan and those at the table now (names only), and the recent Dealer
/// results the page shows (newest first) for reading the road.
/// </summary>
internal sealed record XocDiaC5ChatSight(
    DateTimeOffset Now,
    bool Watched,
    DayPart Part,
    LiveTableRead? Table,
    XocDiaC5VirtualRound? Plan,
    IReadOnlyList<XocDiaC5Guest> RoundGuests,
    IReadOnlyList<XocDiaC5Guest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of a C5 Xóc Đĩa virtual table talk, and what they say — the owner's round 3 (2026-11-16) on Xóc Đĩa's words, at the live
/// pages' density since the owner's 7th note of 2026-11-17 ("chat ảo RẤT ít": the first pace, Bầu Cua Live's, said about one line a minute and
/// never reached its ceiling; now as Tài Xỉu Live's and Xóc Đĩa Live's, which sit at theirs). Asked once a turn, it answers the lines to tell and the tips to show. It reads only what every page was shown — the plan's chips, the
/// Dealer's result, the road — and claims nothing a player could see is false: a call names the gate its guest just put the most on; a road read
/// says only what the road shows; a reaction is by the rules on the Dealer's result; a dealer line, an idle word and a tip name nothing false.
/// No guest answers another. The lines' ceiling is <see cref="LinesPerMinute"/> with a burst of <see cref="MostBurst"/>; the tips have their own,
/// <see cref="TipsPerMinute"/> with a burst of <see cref="TipBurstMost"/>. Nothing is said while no page is open here. Not thread-safe.
/// </summary>
internal sealed class XocDiaC5ChatPace(ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random)
{
    /// <summary>Between two idle lines: this, and up to as much again (305/306 speak idly every 6 s).</summary>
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

    /// <summary>How often a round whose road has something to say has a guest say it (per mille; Tài Xỉu Live's 55 %).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    public int LinesPerMinute { get; } = Math.Clamp(linesPerMinute, 1, 60);

    public TimeSpan TipEvery { get; } = TimeSpan.FromSeconds(Math.Clamp(tipEverySeconds, 1, 3600));

    public int TipsPerMinute { get; } = Math.Clamp(tipsPerMinute, 1, 120);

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

    public XocDiaC5ChatTurn Turn(XocDiaC5ChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var now = sight.Now;
        if (!sight.Watched)
        {
            // Nobody to hear: nothing said, nothing kept for later; the first idle line and tip come a while after a page opens.
            _waiting.Clear();
            _nextIdle = null;
            _nextTip = null;
            return XocDiaC5ChatTurn.Nothing;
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

    private void Calls(XocDiaC5ChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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

            var stored = guest.GroupBy(bet => bet.Gate).OrderByDescending(chips => chips.Sum(bet => bet.Amount)).ThenBy(chips => chips.Key).First().Key;
            if (!XocDiaC5Gates.TryGateOf(stored, out var gate))
            {
                continue;
            }

            var text = random.Next(100) < CallEmotionShare
                ? XocDiaC5ChatComposer.Emotion(XocDiaC5ChatComposer.ThinkingEmotions, random)
                : XocDiaC5ChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        RoadRead(sight, round, now);
    }

    private void RoadRead(XocDiaC5ChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the road the page shows has something to say and a guest is at the table, a guest says it.
        if (_roadRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= RoadReadChance)
        {
            return;
        }

        var road = XocDiaC5Road.From(sight.RecentResults);
        if (!road.HasFeature)
        {
            return;
        }

        _roadRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, XocDiaC5ChatComposer.Road(road, random), round.Id);
    }

    private void Reactions(XocDiaC5ChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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

            string? text;
            if (random.Next(100) < ReactionEmotionShare)
            {
                text = XocDiaC5ChatComposer.Emotion(net > 0 ? XocDiaC5ChatComposer.WinEmotions : XocDiaC5ChatComposer.LossEmotions, random);
            }
            else if (net > 0)
            {
                var wonOn = guest.Where(bet => returns.GetValueOrDefault(bet.Gate) > 0).OrderByDescending(bet => bet.Amount).First().Gate;
                text = XocDiaC5Gates.TryGateOf(wonOn, out var gate) ? XocDiaC5ChatComposer.Won(gate, Slang(guest.Key), random) : null;
            }
            else
            {
                text = XocDiaC5ChatComposer.Lost(Slang(guest.Key), random);
            }

            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(XocDiaC5ChatSight sight, DateTimeOffset now)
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
            text = XocDiaC5ChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = random.Next(100) < IdleEmotionShare
                ? XocDiaC5ChatComposer.Emotion(XocDiaC5ChatComposer.IdleEmotions, random)
                : XocDiaC5ChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(XocDiaC5ChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, XocDiaC5ChatComposer.Tip(random));
            return;
        }

        // A burst: the guest taps one small gift again and again, a moment apart. The next turn waits from its last tip.
        var amount = XocDiaC5ChatComposer.BurstTip(random);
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

    private XocDiaC5ChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<XocDiaC5GuestLine>();
        var tips = new List<XocDiaC5GuestTip>();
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
                if (_tipTokens >= 1)
                {
                    _tipTokens -= 1;
                    tips.Add(new XocDiaC5GuestTip(wait.Name, amount));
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
            lines.Add(new XocDiaC5GuestLine(wait.Name, wait.Text!));
        }

        return new XocDiaC5ChatTurn(lines, tips);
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

    // Whether a line of this guest reaches for slang — its tier's way (BotPersonas.SlangChance).
    private bool Slang(long guestId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * random.NextDouble());

    private static string? NameOf(IReadOnlyList<XocDiaC5Guest> guests, long playerId)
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

    private readonly record struct Waiting(DateTimeOffset DueAt, string Name, string? Text, long? Round, long? Amount);
}

/// <summary>
/// A C5 Xóc Đĩa version's guests talk in its chat room on EVERY host: once a second it shows the pace what this host's pages were shown and tells
/// its lines — and its virtual tips — to this host's chat sockets (ILivestreamChat.Tell / TellTip: the host's memory, no row, no money; a tip shows
/// as DEALER_TIPS with no ledger). Off unless the virtual table and its chat are both on. Chat is decoration: nothing it does fails anything else.
/// </summary>
internal sealed class XocDiaC5BotChatter<TVersion>(
    XocDiaC5BotOptions<TVersion> options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    XocDiaC5VirtualTable<TVersion> table,
    XocDiaC5Crowd<TVersion> crowd,
    XocDiaC5Audience<TVersion> audience,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<XocDiaC5BotChatter<TVersion>> logger) : BackgroundService
    where TVersion : IXocDiaC5Version
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the road from.</summary>
    private const int RecentResults = 12;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var gameId = TVersion.Table.GameId;
        if (!options.ChatOn || catalog.RulesOf(gameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new XocDiaC5ChatPace(rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random());
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var sight = SightAt(gameId, time.GetUtcNow());
                var turn = pace.Turn(sight);
                foreach (var line in turn.Lines)
                {
                    chat.Tell(gameId, line.Name, line.Text);
                }

                foreach (var tip in turn.Tips)
                {
                    // The dealer the tip names is this table's now (owner 2026-11-17): the frame shows "<User> đã tip <dealer>", not a fallback.
                    chat.TellTip(gameId, tip.Name, tip.Amount, sight.Table?.Dealer?.DealerName);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                if (failures.TryWrite(out var heldBack))
                {
                    XocDiaC5Log.ChatFailed(logger, ex, TVersion.Table.Name, heldBack);
                }
            }
        }
    }

    private XocDiaC5ChatSight SightAt(short gameId, DateTimeOffset now)
    {
        var watched = audience.WatchedAt(now);
        var view = watched ? desk.TableOf(gameId) : null;
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new XocDiaC5ChatSight(
            now,
            watched,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            watched ? crowd.GuestsAt(now) : [],
            recent);
    }
}
