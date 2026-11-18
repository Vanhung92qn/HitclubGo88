using System.Globalization;
using Games.Roulette;
using Games.Roulette.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Roulette.Live;

/// <summary>What kind of road the guests read off the results the page shows (docs/THIET-KE-ROULETTE-C5.md §7).</summary>
internal enum RouletteLiveRoadKind
{
    /// <summary>The newest number was a lucky one and hit: "17 nổ x200".</summary>
    LuckyHit,

    /// <summary>The newest number was zero.</summary>
    Zero,

    /// <summary>One colour four times or more in a row, to the newest.</summary>
    ColorStreak,

    /// <summary>A colour streak of four or more just broken by the newest.</summary>
    ColorBroke,

    /// <summary>One parity four times or more in a row, to the newest.</summary>
    ParityStreak,

    /// <summary>The colours alternating four times or more, to the newest.</summary>
    OneByOne,

    /// <summary>A number three times or more in the last twenty.</summary>
    HotNumber,
}

/// <summary>A road the guests may read, with what it names: a number, a colour or parity word, a run's length, a multiplier.</summary>
internal sealed record RouletteLiveRoad(RouletteLiveRoadKind Kind, int Number = 0, string Word = "", int Run = 0, int Multiplier = 0)
{
    /// <summary>The run a streak or alternation must reach.</summary>
    public const int LeastRun = 4;

    /// <summary>The results a hot number is counted over, and how often it must come.</summary>
    public const int HotWindow = 20;

    public const int HotLeast = 3;

    /// <summary>
    /// The road the results show (newest first, as the page draws them), the most telling first — or none. Truthful: a player reading the same
    /// results sees the same road (CLAUDE.md rule 17: a bot says only what a player could see).
    /// </summary>
    public static RouletteLiveRoad? Of(IReadOnlyList<RouletteLiveResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count == 0)
        {
            return null;
        }

        var newest = newestFirst[0];
        if (newest.HitMultiplier is { } multiplier)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.LuckyHit, newest.Number, Multiplier: multiplier);
        }

        if (newest.Number == 0)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.Zero);
        }

        var colors = newestFirst.Select(result => Wheel.ColorOf(result.Number)).ToList();
        var colorRun = RunOf(colors);
        if (colorRun >= LeastRun)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.ColorStreak, Word: ColorWord(colors[0]), Run: colorRun);
        }

        if (colors.Count > 1 && colors[1] != PocketColor.Green && colors[0] != colors[1] && RunOf(colors.Skip(1).ToList()) >= LeastRun)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.ColorBroke, Word: ColorWord(colors[1]), Run: RunOf(colors.Skip(1).ToList()));
        }

        var parities = newestFirst.Select(result => result.Number == 0 ? -1 : result.Number % 2).ToList();
        var parityRun = parities[0] < 0 ? 0 : parities.TakeWhile(parity => parity == parities[0]).Count();
        if (parityRun >= LeastRun)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.ParityStreak, Word: parities[0] == 0 ? "chẵn" : "lẻ", Run: parityRun);
        }

        var alternating = 1;
        while (alternating < colors.Count && colors[alternating] != PocketColor.Green && colors[alternating] != colors[alternating - 1])
        {
            alternating++;
        }

        if (alternating >= LeastRun)
        {
            return new RouletteLiveRoad(RouletteLiveRoadKind.OneByOne, Run: alternating);
        }

        var hot = newestFirst.Take(HotWindow).GroupBy(result => result.Number)
            .Where(number => number.Count() >= HotLeast)
            .OrderByDescending(number => number.Count()).ThenBy(number => number.Key)
            .FirstOrDefault();
        return hot is null ? null : new RouletteLiveRoad(RouletteLiveRoadKind.HotNumber, hot.Key, Run: hot.Count());
    }

    private static int RunOf(List<PocketColor> colors) =>
        colors.Count == 0 || colors[0] == PocketColor.Green ? 0 : colors.TakeWhile(color => color == colors[0]).Count();

    private static string ColorWord(PocketColor color) => color == PocketColor.Red ? "đỏ" : "đen";
}

/// <summary>
/// What a guest of Roulette C5's virtual table says in the page's chat (docs/THIET-KE-ROULETTE-C5.md §7; the owner's standing rules for every
/// live page): a call of the gate it just put the most on, in the page's own words (Đỏ, Đen, Chẵn, Lẻ, Tài, Xỉu, tá, cột, số, đôi, dãy, góc);
/// the family's won / lost / idle words (<see cref="RouletteChatComposer"/>, read only, its 3D-only suggestions left out) and the crude Live
/// slang the owner approved for the sandbox; a read of the road the results genuinely show; lines to the dealer — "em" mostly, "chị" now and
/// then, by her own name when the table shows one, never the word "dealer". Every line is kept to what this page shows — it drops, from every
/// chat box, a line with a word longer than <see cref="MostWordLength"/> (r001/C5RoulletChatController.ts:109-113, 183-185) — so a line that
/// does not fit is drawn again, and none is said when none fits. Its emotions are the page's own, <c>"emo::N"</c>. Pure: the random source is
/// given.
/// </summary>
internal static class RouletteLiveChatComposer
{
    /// <summary>The longest word the page shows: a word is what lies between two spaces, in UTF-16 units, as JavaScript counts it.</summary>
    public const int MostWordLength = RouletteLiveHosting.MostChatWordLength;

    /// <summary>The page's chat input box: no guest says more than a player could.</summary>
    public const int MostLength = RouletteLiveHosting.MostChatLength;

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude Live slang is used instead of the family's milder slang (per cent).</summary>
    private const int LiveSlangShare = 45;

    // The page's emotions by mood, read off its own emoji (r007/C5RoulletHelper.ts:214-272, the same table as Bầu Cua Live's). Win: 😍 🤗 😆 😀.
    // Loss: 😓 😭 😡 😤. Thinking: 😲 🤨. Idle: 😛 😘 🙃.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    /// <summary>The family's idle words that fit the page and name nothing of Roulette 3D's (its jackpot, its hot/cold buttons).</summary>
    public static readonly IReadOnlyList<string> IdleWords = [.. RouletteChatComposer.IdleWords.Where(Fits)];

    /// <summary>The idle words that fit the daytime: less those about the night ("ai còn thức ko").</summary>
    public static readonly IReadOnlyList<string> IdleWordsDay =
        [.. IdleWords.Where(word => !word.Contains("thức", StringComparison.Ordinal) && !word.Contains("tối", StringComparison.Ordinal))];

    private static readonly IReadOnlyList<string> WonWords = [.. RouletteChatComposer.WonWords.Where(Fits)];
    private static readonly IReadOnlyList<string> LostWords = [.. RouletteChatComposer.LostWords.Where(Fits)];
    private static readonly IReadOnlyList<string> WonSlang = [.. RouletteChatComposer.WonSlang.Where(Fits)];
    private static readonly IReadOnlyList<string> LostSlang = [.. RouletteChatComposer.LostSlang.Where(Fits)];
    private static readonly IReadOnlyList<string> IdleSlang = [.. RouletteChatComposer.IdleSlang.Where(Fits)];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type; every word at most MostWordLength.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "ngon vl bú"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bú đi ae", "vl", "gắt vl", "ghê dcm"];

    // A call's dressing, as people type one.
    private static readonly string[] CallOpeners = ["", "", "", "vào ", "theo ", "ôm ", "đánh ", "lên "];
    private static readonly string[] CallOpenersSlang = ["phang ", "múc ", "quất "];
    private static readonly string[] CallSuffixes = ["", "", "", " đê", " nào", " nha", " đi", " đi ae", " ván này", " thôi", "!"];

    // Lines to the dealer when she has no name of her own: "em" mostly, "chị" now and then; {1} a gate a player could call.
    private static readonly string[] DealerLines =
    [
        "em ơi quay đẹp đi", "em xinh quá", "em thả bi nhẹ thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá", "em hôm nay đẹp ghê",
        "chị ơi quay đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị thả bi đi",
    ];

    // The same, calling her by her own name ({0}): "em {0}" mostly, "chị {0}" now and then. Every one names her.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} quay đẹp đi", "em {0} thả bi đi", "em {0} ra {1} đi", "yêu em {0} quá",
        "em {0} hôm nay đẹp", "em {0} ơi quay đi", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} cho {1} đi",
    ];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // What a dealer line may ask for: the page's own words of its even bets.
    private static readonly string[] DealerAsks = ["đỏ", "đen", "chẵn", "lẻ", "tài", "xỉu", "số 0", "số 7", "số 17"];

    // The reads of a road ({0} a number, {1} a word, {2} a run, {3} a multiplier).
    private static readonly string[] LuckyHitReads = ["{0} nổ x{3} vãi", "x{3} kìa ae", "ai ôm {0} ko", "{0} x{3} ngon vl", "nổ x{3} rồi"];
    private static readonly string[] ZeroReads = ["số 0 kìa", "0 ra rồi ae", "về 0 luôn", "lại 0 à", "ăn cả bàn"];
    private static readonly string[] StreakReads = ["{1} bệt rồi", "bệt {1} {2} tay", "theo {1} tiếp", "{1} về liền", "cầu {1} đẹp", "ôm {1} tiếp thôi"];
    private static readonly string[] BrokeReads = ["gãy {1} rồi", "hết bệt {1}", "{1} gãy cầu", "cầu {1} gãy rồi"];
    private static readonly string[] OneByOneReads = ["đỏ đen 1-1", "cầu 1-1 đều", "1-1 đẹp ghê", "đánh 1-1 thôi"];
    private static readonly string[] HotReads = ["số {0} về nhiều", "{0} nóng vl", "lại {0} à", "{0} ra {2} lần rồi", "ôm số {0} thôi"];

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): mostly the smallest — 1K about 60 %,
    /// 5K 28 %, 10K 10 % — and over 10K rare. All the page's own gifts (RouletteLiveWire.Gifts).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a burst repeats: the smallest two.</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A call of <paramref name="gate"/> as people name it at this table, or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!RouletteLiveGates.IsValid(gate))
        {
            return null;
        }

        var names = NamesOf(gate);
        return Fitting(() =>
            (slang && random.Next(100) < 35 ? Pick(CallOpenersSlang, random) : Pick(CallOpeners, random))
            + names[random.Next(names.Count)] + Pick(CallSuffixes, random));
    }

    /// <summary>The ways players name a gate here, as the page's board and history word them (spaces between numbers: no word over 8).</summary>
    public static IReadOnlyList<string> NamesOf(short gate)
    {
        var info = RouletteLiveGates.InfoOf(gate);
        var spaced = string.Join(' ', info.Numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));
        var first = info.Numbers[0].ToString(CultureInfo.InvariantCulture);
        return info.Group switch
        {
            GateGroup.Straight => ["số " + first, first],
            GateGroup.Split => ["đôi " + spaced],
            GateGroup.Street => [(info.Numbers.Contains(0) ? "ba " : "dãy ") + spaced],
            GateGroup.Corner => ["góc " + spaced],
            GateGroup.Line => [string.Create(CultureInfo.InvariantCulture, $"2 hàng {info.Numbers[0]}-{info.Numbers[^1]}")],
            GateGroup.Column => [string.Create(CultureInfo.InvariantCulture, $"cột {info.Numbers[0]}")],
            GateGroup.Dozen => [string.Create(CultureInfo.InvariantCulture, $"tá {(info.Numbers[0] / 12) + 1}"), string.Create(CultureInfo.InvariantCulture, $"{info.Numbers[0]}-{info.Numbers[^1]}")],
            GateGroup.RedBlack => info.Numbers.Contains(1) ? ["đỏ", "Đỏ"] : ["đen", "Đen"],
            GateGroup.OddEven => info.Numbers.Contains(1) ? ["lẻ", "Lẻ"] : ["chẵn", "Chẵn"],
            _ => info.Numbers.Contains(1) ? ["xỉu", "Xỉu"] : ["tài", "Tài"],
        };
    }

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => Pick(slang && WonSlang.Count > 0 && random.Next(100) < 35 ? WonSlang : WonWords, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => Pick(slang && LostSlang.Count > 0 && random.Next(100) < 35 ? LostSlang : LostWords, random));

    /// <summary>An idle word, taking the night's words only when it is night (<see cref="DayPart.Evening"/> or <see cref="DayPart.LateNight"/>).</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        var words = part is DayPart.Evening or DayPart.LateNight ? IdleWords : IdleWordsDay;
        return Fitting(() => Pick(slang && IdleSlang.Count > 0 && random.Next(100) < 35 ? IdleSlang : words, random));
    }

    /// <summary>A read of <paramref name="road"/>, or none that fits.</summary>
    public static string? Read(RouletteLiveRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var reads = road.Kind switch
        {
            RouletteLiveRoadKind.LuckyHit => LuckyHitReads,
            RouletteLiveRoadKind.Zero => ZeroReads,
            RouletteLiveRoadKind.ColorStreak or RouletteLiveRoadKind.ParityStreak => StreakReads,
            RouletteLiveRoadKind.ColorBroke => BrokeReads,
            RouletteLiveRoadKind.OneByOne => OneByOneReads,
            _ => HotReads,
        };
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(reads, random), road.Number, road.Word, road.Run, road.Multiplier));
    }

    /// <summary>
    /// A line talking to the dealer, or none that fits — "em" or "chị", never the word "dealer" (the owner, 2026-11-16): by her own name
    /// (<see cref="PersonNameOf"/> what the table shows) when she has one, every such line naming her; else "em"/"chị" alone.
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        return Fitting(() => string.Format(
            CultureInfo.InvariantCulture, Pick(name is null ? DealerLines : NamedDealerLines, random), name ?? "", Pick(DealerAsks, random)));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's), or none: the word "dealer" dropped, what is left must be a
    /// person's name — letters only, no digit — that the page shows. A generic "Dealer 05" has none.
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
        return RouletteLiveWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Whether the page shows <paramref name="line"/> as written: not too long, no word too long, nothing it would take for an emotion.</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength
            && !line.Contains(RouletteLiveWire.EmotionPrefix, StringComparison.Ordinal)
            && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase)
            && !line.Contains('@', StringComparison.Ordinal)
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

    private static string Pick(IReadOnlyList<string> pool, Random random) => pool[random.Next(pool.Count)];

    // A letter of a name or its space; a decomposed Vietnamese letter's mark. A digit is not: "Dealer 05" is no name.
    private static bool IsNameCharacter(char character) =>
        character == ' ' || char.IsLetter(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct RouletteLiveGuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift amount (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct RouletteLiveGuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record RouletteLiveChatTurn(IReadOnlyList<RouletteLiveGuestLine> Lines, IReadOnlyList<RouletteLiveGuestTip> Tips)
{
    public static RouletteLiveChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, the part of the day, the table as this host reads it, the plan of our round (the chips
/// every page is shown), the guests of that plan and those at the table now (names only), and the Dealer's recent results the page shows
/// (newest first, readable ones) for reading the road.
/// </summary>
internal sealed record RouletteLiveChatSight(
    DateTimeOffset Now,
    DayPart Part,
    LiveTableRead? Table,
    RouletteLiveVirtualRound? Plan,
    IReadOnlyList<RouletteLiveGuest> RoundGuests,
    IReadOnlyList<RouletteLiveGuest> AtTable,
    IReadOnlyList<RouletteLiveResult> RecentResults);

/// <summary>
/// When the guests of Roulette C5's virtual table talk, and what they say (docs/THIET-KE-ROULETTE-C5.md §7; the C5 pages' pace, as Bầu Cua
/// Live's): asked once a turn, it answers the lines to tell and the tips to show. It reads only what every page was shown — the plan's chips,
/// the Dealer's result, the results history — and claims nothing a player could see is false.
/// <list type="bullet">
/// <item><b>A call / road read</b>: at a guest's first chips, or once a round for a road the results show — said only while betting.</item>
/// <item><b>A reaction</b>: when the Dealer's result comes, a guest of the round that won or lost says so, or shows it.</item>
/// <item><b>Idle / dealer</b>: every <see cref="IdleEvery"/> a guest says something — now and then to the dealer, by her own name.</item>
/// <item><b>A tip</b> (shown only): every <see cref="TipEvery"/> to half as much again a guest tips the dealer a gift — mostly the smallest —
///   and <see cref="TipBurstPercent"/> % of the time taps one small gift two or three times, a moment apart.</item>
/// </list>
/// No guest answers another, no "@". The room's ceiling is <see cref="LinesPerMinute"/> lines a minute with a burst of <see cref="MostBurst"/>;
/// the tips have their own. The rates and the icon share are the bot settings' when <paramref name="knobs"/> gives them, read at each turn;
/// else the options given. One caller at a time: not thread-safe (its random source with it).
/// </summary>
internal sealed class RouletteLiveChatPace(
    ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random, Func<BotGameSettings?>? knobs = null)
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while.</summary>
    public const int MostBurst = 5;

    /// <summary>Of the tip turns, how many are a burst: one guest tapping the same small gift again and again (per cent).</summary>
    public const int TipBurstPercent = 25;

    /// <summary>The fewest tips in a burst.</summary>
    public const int TipBurstLeast = 2;

    /// <summary>The most tips in a burst (the owner, 2026-11-17: 2–3, no more) — and the tips' ceiling holds as many at once.</summary>
    public const int TipBurstMost = 3;

    /// <summary>How often a guest calls its gate at its first chips of a round (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>How often a round with a road to read has a guest read it (per mille).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    public double LinesPerMinute => LiveBotKnobs.LinesPerMinute(_knobs, linesPerMinute);

    public TimeSpan TipEvery => LiveBotKnobs.TipEvery(_knobs, tipEverySeconds);

    public int TipsPerMinute => LiveBotKnobs.TipsPerMinute(_knobs, tipsPerMinute);

    // The share of calls, reactions, idle lines that are an emotion rather than words (per cent, without the settings' icon share), and of
    // idle lines that talk to the dealer. An icon line is rare: real people seldom chat an icon.
    private const int CallEmotionShare = 2;
    private const int ReactionEmotionShare = 4;
    private const int IdleEmotionShare = 2;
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
    private BotGameSettings? _knobs;

    public RouletteLiveChatTurn Turn(RouletteLiveChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        _knobs = knobs?.Invoke();
        var now = sight.Now;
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

    private void Calls(RouletteLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
            var text = LiveBotKnobs.Emotes(random, _knobs, CallEmotionShare)
                ? RouletteLiveChatComposer.Emotion(RouletteLiveChatComposer.ThinkingEmotions, random)
                : RouletteLiveChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        RoadRead(sight, round, now);
    }

    private void RoadRead(RouletteLiveChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the results show a road and a guest is at the table, a guest reads it — a round-bound line of its own.
        if (_roadRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= RoadReadChance
            || RouletteLiveRoad.Of(sight.RecentResults) is not { } road)
        {
            return;
        }

        _roadRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, RouletteLiveChatComposer.Read(road, random), round.Id);
    }

    private void Reactions(RouletteLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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

        // A result this turn sees come: never one that was out before the chat started here, never twice.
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
            var net = guest.Sum(bet => bet.Amount * (long)returns.GetValueOrDefault(bet.Gate) / LiveSettlement.BasisPoints - bet.Amount);
            if (net == 0 || random.Next(1000) >= ReactionChance || NameOf(sight.RoundGuests, guest.Key) is not { } name)
            {
                continue;
            }

            var won = net > 0;
            var text = LiveBotKnobs.Emotes(random, _knobs, ReactionEmotionShare, times: 2)
                ? RouletteLiveChatComposer.Emotion(won ? RouletteLiveChatComposer.WinEmotions : RouletteLiveChatComposer.LossEmotions, random)
                : won ? RouletteLiveChatComposer.Won(Slang(guest.Key), random) : RouletteLiveChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(RouletteLiveChatSight sight, DateTimeOffset now)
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
            text = RouletteLiveChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = LiveBotKnobs.Emotes(random, _knobs, IdleEmotionShare)
                ? RouletteLiveChatComposer.Emotion(RouletteLiveChatComposer.IdleEmotions, random)
                : RouletteLiveChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(RouletteLiveChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, RouletteLiveChatComposer.Tip(random));
            return;
        }

        // A burst: the guest taps one small gift again and again, a moment apart. The next turn waits from its last tip.
        var amount = RouletteLiveChatComposer.BurstTip(random);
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

    private RouletteLiveChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<RouletteLiveGuestLine>();
        var tips = new List<RouletteLiveGuestTip>();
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
                    tips.Add(new RouletteLiveGuestTip(wait.Name, amount));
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
            lines.Add(new RouletteLiveGuestLine(wait.Name, wait.Text!));
        }

        return new RouletteLiveChatTurn(lines, tips);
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

    // Whether a line of this guest reaches for slang — its tier's way, as every game's guests (BotPersonas.SlangChance).
    private bool Slang(long guestId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * random.NextDouble());

    private static string? NameOf(IReadOnlyList<RouletteLiveGuest> guests, long playerId)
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
/// Roulette C5's guests talk in its chat room on EVERY host (docs/THIET-KE-ROULETTE-C5.md §7): once a second it shows the pace what this host's
/// pages were shown and tells its lines — and its virtual tips — to this host's chat sockets (ILivestreamChat.Tell / TellTip: the host's memory,
/// no row, no money; a tip shows as DEALER_TIPS naming the table's dealer, with no ledger). Off unless the virtual table is on and its chat too
/// (the bot settings, second by second, when the host has them). They talk whether or not a page is open here, unless the settings say not to
/// (<c>talk_unwatched</c>): a page that comes is told the room's recent lines. Chat is decoration: nothing it does fails anything else.
/// </summary>
internal sealed partial class RouletteLiveBotChatter(
    RouletteLiveBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    RouletteLiveVirtualTable table,
    RouletteLiveCrowd crowd,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<RouletteLiveBotChatter> logger,
    IBotKnobs? knobs = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the road from (a hot number's window).</summary>
    private const int RecentResults = RouletteLiveRoad.HotWindow;

    private const short GameId = RouletteLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new RouletteLiveChatPace(
            rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random(), () => knobs?.Now(GameId));
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var settings = knobs?.Now(GameId);
                var chatOn = options.Enabled && options.ChatEnabled;
                if (!LiveBotKnobs.Chats(settings, options.Enabled, chatOn) || !LiveBotKnobs.Talks(settings, () => chat.IsHeard(GameId)))
                {
                    continue;
                }

                var sight = SightAt(time.GetUtcNow());
                var turn = pace.Turn(sight);
                foreach (var line in turn.Lines)
                {
                    chat.Tell(GameId, line.Name, line.Text);
                }

                foreach (var tip in turn.Tips)
                {
                    // The dealer the tip names is this table's now: the frame shows "<guest> đã tip <dealer>".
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

    private RouletteLiveChatSight SightAt(DateTimeOffset now)
    {
        var view = desk.TableOf(GameId);
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<RouletteLiveResult> recent = view is null
            ? []
            : [.. view.Results.Take(RecentResults).Select(result => RouletteLiveResult.TryRead(result.ResultRaw)).OfType<RouletteLiveResult>()];
        return new RouletteLiveChatSight(
            now,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            crowd.GuestsAt(now),
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Roulette C5's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
