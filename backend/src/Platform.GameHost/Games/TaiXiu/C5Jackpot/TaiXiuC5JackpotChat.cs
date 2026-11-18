using System.Globalization;
using Games.TaiXiu;
using Games.TaiXiu.C5Jackpot;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.TaiXiu.C5Jackpot;

/// <summary>
/// What a guest of Tài Xỉu Jackpot's virtual table says in the page's chat (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.3; the owner's standard of 2026-11-16
/// for the live pages): the family's words (<see cref="TaiXiuChatComposer"/>, read only) for its calls of Tài or Xỉu, its reactions and its idle
/// words, plus this page's own baskets — Chẵn and Lẻ, the board as the page shows it, the hour, the dealer, the crude slang the owner approved for
/// the sandbox. Never the word "dealer"; the dealer is "em" mostly, "chị" now and then, by her own name when the table shows a person's name. The
/// page shows a line up to its box's 150 and its emotions as <c>"emo::N"</c> (r001/C5TXJP_StringHelper.ts:44-101). Pure: the random source is given.
/// </summary>
internal static class TaiXiuC5JackpotChatComposer
{
    /// <summary>The longest line a guest says: the family's chat line (a person types short), well inside the page's box of 150.</summary>
    public const int MostLength = TaiXiuChatComposer.MaxLength;

    /// <summary>The page's own emotion mark (r001/C5TXJP_StringHelper.ts:44-45, 101).</summary>
    public const string EmotionPrefix = "emo::";

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude Live slang is used instead of the family's milder slang (per cent).</summary>
    private const int LiveSlangShare = 45;

    // The page's emotions by mood (r001/C5TXJP_StringHelper.ts:44-95, the same set as the other C5 pages). Win: 😍 🤗 😆 😀. Loss: 😓 😭 😡 😤.
    // Thinking: 😲 🤨. Idle: 😛 😘 🙃.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    private static readonly string[] EvenCalls = ["chẵn", "chẵn đi", "vào chẵn", "ôm chẵn", "theo chẵn", "chẵn nhé ae", "kèm chẵn", "chẵn phát này"];
    private static readonly string[] OddCalls = ["lẻ", "lẻ đi", "vào lẻ", "ôm lẻ", "theo lẻ", "lẻ nhé ae", "kèm lẻ", "lẻ phát này"];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type. Crude but a Vietnamese chat's cửa miệng.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "bú rồi ae"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bu kèo đi", "vl", "gắt vl", "ghê dcm", "có cl tài", "có cl xỉu"];

    // The hour's own words (the owner, 2026-11-16: a guest knows the time of day); the night's only at night.
    private static readonly string[] Morning = ["chào buổi sáng ae", "sáng sớm đã vào", "cafe sáng làm ván", "sáng nay vào nhẹ", "mới ngủ dậy", "sáng ra soi cầu"];
    private static readonly string[] Noon = ["trưa rồi ae", "ăn trưa chưa ae", "nghỉ trưa làm tí", "trưa nắng vào chơi", "giờ nghỉ trưa"];
    private static readonly string[] Afternoon = ["chiều rồi ae", "chiều chơi tí", "chiều nay cầu sao", "tan làm vào chơi", "chiều buồn vào đây"];
    private static readonly string[] Evening = ["tối rồi vào kiếm tí", "tối nay cầu đẹp ko", "ăn tối xong vào", "tối chơi vài ván", "tối nay đông vui"];
    private static readonly string[] LateNight = ["khuya rồi ae", "ai còn thức ko", "mất ngủ vào chơi", "đêm khuya cầu khó", "thức khuya vãi", "đêm nay cầu đẹp"];

    // The board as the page shows it (RoadOf): said only of a run, a break or a back-and-forth that is really there. {0} the side, {1} the other.
    private static readonly string[] FollowStreak = ["theo bệt {0}", "ôm bệt {0} thôi", "{0} tiếp", "bệt {0} còn dài", "cứ {0} mà theo", "{0} về liên tục"];
    private static readonly string[] BreakStreak = ["sắp đảo rồi", "bẻ cầu thôi", "bệt dài quá sắp gãy", "đánh ngược {1} đi", "dài thế sắp đảo"];
    private static readonly string[] JustBroke = ["gãy cầu rồi", "bệt gãy rồi ae", "đảo cầu rồi", "cầu gãy thật"];
    private static readonly string[] OneByOne = ["cầu 1-1 đẹp", "đang 1-1 kìa", "theo 1-1 thôi", "cầu nhảy 1-1", "đánh 1-1 ăn chắc"];

    // To the dealer, by no name ("em" mostly, "chị" now and then; never the word "dealer"). {1} a gate's word.
    private static readonly string[] DealerLines =
    [
        "em ơi lắc đẹp đi", "em xinh quá", "em ơi mở bát đi", "em lắc nhẹ tay thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá",
        "em hôm nay đẹp ghê", "chị ơi lắc đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị lắc mạnh lên",
    ];

    // The same, by her own name ({0}): "em {0}" mostly, "chị {0}" or "{0} ơi" now and then. {1} a gate's word.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} lắc đẹp đi", "em {0} mở bát đi", "em {0} ra {1} đi", "em {0} lắc nhẹ tay",
        "em {0} hôm nay đẹp", "yêu em {0} quá", "{0} ơi mở {1} đi", "{0} ơi {1} nhé", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} lắc mạnh lên",
    ];

    private static readonly string[] GateWords = ["tài", "xỉu", "chẵn", "lẻ"];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): 1K about 60 %, 5K 28 %, 10K 10 %, over 10K rare —
    /// all the page's own gifts (<see cref="TaiXiuC5JackpotWire.Gifts"/>).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a burst repeats: the smallest two.</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A call of <paramref name="gate"/> (the four gates), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return gate switch
        {
            (short)TaiXiuC5JackpotGate.Tai => Fitting(() => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, slang, random)),
            (short)TaiXiuC5JackpotGate.Xiu => Fitting(() => TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallXiu, slang, random)),
            (short)TaiXiuC5JackpotGate.Even => Fitting(() => Pick(EvenCalls, random)),
            (short)TaiXiuC5JackpotGate.Odd => Fitting(() => Pick(OddCalls, random)),
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Tài Xỉu Jackpot."),
        };
    }

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => TaiXiuChatComposer.Compose(TaiXiuChatEvent.Won, slang, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => TaiXiuChatComposer.Compose(TaiXiuChatEvent.Lost, slang, random));

    /// <summary>An idle word: the hour's own now and then, the family's otherwise; the night's words (who is still awake…) only at night.</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        var night = part is DayPart.Evening or DayPart.LateNight;
        if (random.Next(100) < 40)
        {
            return Fitting(() => Pick(HourWords(part), random));
        }

        return Fitting(() => TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, slang, random, lateNight: night));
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

    /// <summary>A read of the board as the page shows it, or none when it has nothing to read (or nothing fits).</summary>
    public static string? Road(TaiXiuC5JackpotRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        if (road.Streak is { } side && road.Length >= TaiXiuC5JackpotRoad.LeastStreak)
        {
            var (word, other) = side == Side.Tai ? ("tài", "xỉu") : ("xỉu", "tài");
            var pool = road.Length >= TaiXiuC5JackpotRoad.LongStreak && random.Next(100) < 40 ? BreakStreak : FollowStreak;
            return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(pool, random), word, other));
        }

        if (road.JustBroke)
        {
            return Fitting(() => Pick(JustBroke, random));
        }

        return road.OneByOne ? Fitting(() => Pick(OneByOne, random)) : null;
    }

    /// <summary>
    /// A line to the dealer, or none that fits — "em" or "chị", never the word "dealer" (the owner, 2026-11-16): by her own name (<see cref="PersonNameOf"/>)
    /// when she has one and the line stays short, else by none.
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        if (name is not null && Fitting(() => Spoken(Pick(NamedDealerLines, random), name, random)) is { } named)
        {
            return named;
        }

        return Fitting(() => Spoken(Pick(DealerLines, random), "", random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's), or none: the word "dealer" dropped, what is left must be a person's name —
    /// letters only, no digit — that a line can carry. A generic "Dealer 05" has none; "FIONA" is a name.
    /// </summary>
    public static string? PersonNameOf(string? dealerName)
    {
        if (string.IsNullOrWhiteSpace(dealerName))
        {
            return null;
        }

        var name = string.Join(' ', dealerName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Equals(DealerWord, StringComparison.OrdinalIgnoreCase)));
        return name.Length is > 0 and <= 20 && name.All(IsNameCharacter) && !name.Contains(DealerWord, StringComparison.OrdinalIgnoreCase) ? name : null;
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

    /// <summary>Whether the page shows <paramref name="line"/> as written: short, on one line, nothing it would take for an emotion, never "dealer".</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength && !line.Contains('\n', StringComparison.Ordinal)
            && !line.Contains(EmotionPrefix, StringComparison.Ordinal) && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase);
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

    // A letter of a name, its space, or a mark that a decomposed Vietnamese letter carries — never a digit.
    private static bool IsNameCharacter(char character) =>
        character == ' ' || char.IsLetter(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;

    // A dealer line as said: {0} the dealer's name, {1} a gate's word (drawn only when the line names one).
    private static string Spoken(string line, string name, Random random) =>
        string.Format(CultureInfo.InvariantCulture, line, name, line.Contains("{1}", StringComparison.Ordinal) ? GateWords[random.Next(GateWords.Length)] : "");
}

/// <summary>
/// The board of Tài or Xỉu as the page shows it (its <c>history</c>, newest first): the run at its head, whether a run just broke, whether it goes
/// back and forth. Pure and truthful — a player reading the same history sees the same (CLAUDE.md rule 17: a bot says only what a player could see).
/// </summary>
internal sealed record TaiXiuC5JackpotRoad(Side? Streak, int Length, bool JustBroke, bool OneByOne)
{
    /// <summary>The shortest run a guest calls a run (bệt).</summary>
    public const int LeastStreak = 4;

    /// <summary>A run this long draws "it will break" as often as "follow it".</summary>
    public const int LongStreak = 6;

    public static TaiXiuC5JackpotRoad None { get; } = new(null, 0, false, false);

    /// <summary>The road of <paramref name="newestFirst"/> results (stored strings); a result the rules cannot read ends what is read.</summary>
    public static TaiXiuC5JackpotRoad Of(IReadOnlyList<string> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var sides = new List<Side>();
        foreach (var raw in newestFirst)
        {
            if (TaiXiuC5JackpotRules.TryReadDice(raw) is not { } dice)
            {
                break;
            }

            sides.Add(dice.Winner);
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

        return new TaiXiuC5JackpotRoad(
            run >= LeastStreak ? sides[0] : null,
            run >= LeastStreak ? run : 0,
            run == 1 && previous >= LeastStreak,
            alternating);
    }
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct TaiXiuC5JackpotGuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift amount (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct TaiXiuC5JackpotGuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record TaiXiuC5JackpotChatTurn(IReadOnlyList<TaiXiuC5JackpotGuestLine> Lines, IReadOnlyList<TaiXiuC5JackpotGuestTip> Tips)
{
    public static TaiXiuC5JackpotChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, the part of the day, the table as this host reads it, the
/// plan of our round, the guests of that plan and those at the table now (names only), and the recent Dealer results the page shows (newest first).
/// </summary>
internal sealed record TaiXiuC5JackpotChatSight(
    DateTimeOffset Now,
    DayPart Part,
    LiveTableRead? Table,
    TaiXiuC5JackpotVirtualRound? Plan,
    IReadOnlyList<TaiXiuC5JackpotGuest> RoundGuests,
    IReadOnlyList<TaiXiuC5JackpotGuest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of Tài Xỉu Jackpot's virtual table talk and tip, and what they say (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.3): asked once a turn, it
/// answers the lines to tell and the tips to show. It reads only what every page was shown — the plan's chips, the Dealer's result, the results history
/// — and claims nothing a player could see is false: a call names the gate its guest just put the most on; a road read is of the board the page shows;
/// a reaction is by the rules on the Dealer's result; a dealer line, an idle word and a tip name nothing false.
/// <list type="bullet">
/// <item><b>A call / road read</b>: at a guest's first chips, or once a round when the board has something to read — said only while betting.</item>
/// <item><b>A reaction</b>: when the Dealer's result comes, a guest of the round that won or lost says so, or shows it.</item>
/// <item><b>Idle / dealer</b>: every <see cref="IdleEvery"/> a guest says something — a quarter of the time to the dealer.</item>
/// <item><b>A tip</b> (shown only): every <see cref="TipEvery"/> to half as much again a guest tips a gift — mostly the smallest — and
///   <see cref="TipBurstPercent"/> % of the time taps one small gift again and again, a moment apart.</item>
/// </list>
/// No guest answers another (the owner, 2026-11-16). The lines' ceiling is <see cref="LinesPerMinute"/> a minute with a burst of <see cref="MostBurst"/>;
/// the tips have their own, <see cref="TipsPerMinute"/> with a burst of <see cref="TipBurstMost"/>. The guests talk whether or not a page is open
/// here (owner 2026-11-17): a page opening replays the room's recent 50 lines. One caller at a time: not thread-safe (its random source with it).
/// The rates and the icon share are the bot settings' when <paramref name="knobs"/> gives them, read at each turn
/// (docs/THIET-KE-QUAN-LY-BOT.md §3.3); else the options given.
/// </summary>
internal sealed class TaiXiuC5JackpotChatPace(
    ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random, Func<BotGameSettings?>? knobs = null)
{
    /// <summary>Between two idle lines: this, and up to as much again — the live pages' density since the owner's 7th note of 2026-11-17 ("chat ảo
    /// RẤT ít", Techplay's numbers for every C5 game: the first pace, Bầu Cua Live's 2–4 min, said about a line a minute and never reached its
    /// ceiling).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while (305/306's burst).</summary>
    public const int MostBurst = 5;

    /// <summary>Of the tip turns, how many are a burst (per cent).</summary>
    public const int TipBurstPercent = 25;

    /// <summary>The fewest tips in a burst.</summary>
    public const int TipBurstLeast = 2;

    /// <summary>The most tips in a burst — and the tips' ceiling holds as many at once.</summary>
    public const int TipBurstMost = 3; // owner 2026-11-17: a tip burst is 2-3, no more.

    /// <summary>How often a guest calls its gate at its first chips of a round (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>How often a round whose board has something to read has a guest read it (per mille; Tài Xỉu Live's 55 %).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    /// <summary>The lines' ceiling a minute.</summary>
    public double LinesPerMinute => LiveBotKnobs.LinesPerMinute(_knobs, linesPerMinute);

    /// <summary>Between two tip turns: this, and up to half as much again.</summary>
    public TimeSpan TipEvery => LiveBotKnobs.TipEvery(_knobs, tipEverySeconds);

    /// <summary>The tips' own ceiling a minute.</summary>
    public int TipsPerMinute => LiveBotKnobs.TipsPerMinute(_knobs, tipsPerMinute);

    // Owner 2026-11-17: an icon line is rare (about 1 in 30) - real people seldom chat an icon.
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

    public TaiXiuC5JackpotChatTurn Turn(TaiXiuC5JackpotChatSight sight)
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

    private void Calls(TaiXiuC5JackpotChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? TaiXiuC5JackpotChatComposer.Emotion(TaiXiuC5JackpotChatComposer.ThinkingEmotions, random)
                : TaiXiuC5JackpotChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        RoadRead(sight, round, now);
    }

    private void RoadRead(TaiXiuC5JackpotChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the board the page shows has something to read and a guest is at the table, a guest reads it.
        if (_roadRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= RoadReadChance
            || TaiXiuC5JackpotChatComposer.Road(TaiXiuC5JackpotRoad.Of(sight.RecentResults), random) is not { } text)
        {
            return;
        }

        _roadRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, text, round.Id);
    }

    private void Reactions(TaiXiuC5JackpotChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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

        foreach (var guest in plan.Bets.GroupBy(bet => bet.PlayerId))
        {
            var net = guest.Sum(bet => (bet.Amount * (long)returns.GetValueOrDefault(bet.Gate) / LiveSettlement.BasisPoints) - bet.Amount);
            if (net == 0 || random.Next(1000) >= ReactionChance || NameOf(sight.RoundGuests, guest.Key) is not { } name)
            {
                continue;
            }

            var won = net > 0;
            var text = LiveBotKnobs.Emotes(random, _knobs, ReactionEmotionShare, times: 2)
                ? TaiXiuC5JackpotChatComposer.Emotion(won ? TaiXiuC5JackpotChatComposer.WinEmotions : TaiXiuC5JackpotChatComposer.LossEmotions, random)
                : won ? TaiXiuC5JackpotChatComposer.Won(Slang(guest.Key), random) : TaiXiuC5JackpotChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(TaiXiuC5JackpotChatSight sight, DateTimeOffset now)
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
            text = TaiXiuC5JackpotChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = LiveBotKnobs.Emotes(random, _knobs, IdleEmotionShare)
                ? TaiXiuC5JackpotChatComposer.Emotion(TaiXiuC5JackpotChatComposer.IdleEmotions, random)
                : TaiXiuC5JackpotChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(TaiXiuC5JackpotChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, TaiXiuC5JackpotChatComposer.Tip(random));
            return;
        }

        // A burst: one guest taps one small gift again and again, a moment apart; the next turn waits from its last tip.
        var amount = TaiXiuC5JackpotChatComposer.BurstTip(random);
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

    private TaiXiuC5JackpotChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<TaiXiuC5JackpotGuestLine>();
        var tips = new List<TaiXiuC5JackpotGuestTip>();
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
                    tips.Add(new TaiXiuC5JackpotGuestTip(wait.Name, amount));
                }

                continue;
            }

            if (wait.Round is { } called && (round is not { Status: LiveBetRoundStatus.Open } || round.Id != called))
            {
                continue;
            }

            if (_tokens < 1)
            {
                continue;
            }

            _tokens -= 1;
            lines.Add(new TaiXiuC5JackpotGuestLine(wait.Name, wait.Text!));
        }

        return new TaiXiuC5JackpotChatTurn(lines, tips);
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

    private bool Slang(long guestId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(guestId));

    private TimeSpan Delay((TimeSpan Least, TimeSpan Most) range) => range.Least + ((range.Most - range.Least) * random.NextDouble());

    private static string? NameOf(IReadOnlyList<TaiXiuC5JackpotGuest> guests, long playerId)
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
/// Tài Xỉu Jackpot's guests talk and tip in its chat room on EVERY host (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.3): once a second it shows the pace what
/// this host's pages were shown and tells its lines and tips to this host's chat sockets (ILivestreamChat.Tell / TellTip: the host's memory, no row,
/// no money — a tip shows as DEALER_TIPS with no ledger). Off unless the virtual table and its chat are both on. Chat is decoration: nothing it does
/// fails anything else; a failure is logged and the next second goes on.
/// </summary>
internal sealed partial class TaiXiuC5JackpotBotChatter(
    TaiXiuC5JackpotBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    TaiXiuC5JackpotVirtualTable table,
    TaiXiuC5JackpotCrowd crowd,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<TaiXiuC5JackpotBotChatter> logger,
    IBotKnobs? knobs = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the board from.</summary>
    private const int RecentResults = 12;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Off with the table (its compose switch); the chat itself goes on and off with the bot settings, second by second
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        if (!options.Enabled || catalog.RulesOf(TaiXiuC5JackpotRules.Gid) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new TaiXiuC5JackpotChatPace(
            rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random(), () => knobs?.Now(TaiXiuC5JackpotRules.Gid));
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var settings = knobs?.Now(TaiXiuC5JackpotRules.Gid);
                if (!LiveBotKnobs.Chats(settings, options.Enabled, options.ChatOn)
                    || !LiveBotKnobs.Talks(settings, () => chat.IsHeard(TaiXiuC5JackpotRules.Gid)))
                {
                    continue;
                }

                var sight = SightAt(time.GetUtcNow());
                var turn = pace.Turn(sight);
                foreach (var line in turn.Lines)
                {
                    chat.Tell(TaiXiuC5JackpotRules.Gid, line.Name, line.Text);
                }

                foreach (var tip in turn.Tips)
                {
                    // The dealer the tip names is this table's now (owner 2026-11-17): the frame shows "<User> đã tip <dealer>", not a fallback.
                    chat.TellTip(TaiXiuC5JackpotRules.Gid, tip.Name, tip.Amount, sight.Table?.Dealer?.DealerName);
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

    private TaiXiuC5JackpotChatSight SightAt(DateTimeOffset now)
    {
        var view = desk.TableOf(TaiXiuC5JackpotRules.Gid);
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new TaiXiuC5JackpotChatSight(
            now,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            crowd.GuestsAt(now),
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu Jackpot's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
