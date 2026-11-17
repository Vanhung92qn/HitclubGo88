using System.Buffers;
using System.Globalization;
using Games.Sicbo.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Sicbo.Live;

/// <summary>
/// Whether a page of Sicbo Live is open on this host: every live game socket is told the table at least once a second (its heartbeat), so a
/// seat told within <see cref="Within"/> is a page still there. The guests' chat speaks only to a host with a page to hear it. Any thread.
/// </summary>
internal sealed class SicboLiveAudience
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
/// The Tài/Xỉu road of the Dealer's results the page shows (its small road draws Tài, Xỉu and Bão: r004/C5SBL_SmallSessionHistory.ts:101-107),
/// newest first: a triple is neither side and breaks a run. What a guest says of the board is read here — pure, and only what a player
/// reading the same road sees (CLAUDE.md rule 17).
/// </summary>
internal sealed record SicboLiveRoad(IReadOnlyList<char> Sides)
{
    /// <summary>A Tài, a Xỉu, a Bão (triple).</summary>
    public const char Tai = 'T';
    public const char Xiu = 'X';
    public const char Bao = 'B';

    /// <summary>A run this long or longer is a streak (bệt).</summary>
    public const int LeastStreak = 4;

    /// <summary>The road of <paramref name="recentResults"/> (result_raw, newest first); results the rules cannot read are left out.</summary>
    public static SicboLiveRoad Of(IReadOnlyList<string> recentResults)
    {
        ArgumentNullException.ThrowIfNull(recentResults);
        var sides = new List<char>(recentResults.Count);
        foreach (var raw in recentResults)
        {
            if (SicboLiveGates.DiceOf(raw) is { } dice)
            {
                sides.Add(dice.IsTriple ? Bao : dice.Total >= 11 ? Tai : Xiu);
            }
        }

        return new SicboLiveRoad(sides);
    }

    /// <summary>How long the newest run of Tài or Xỉu is (0 when the newest is a triple or there is none).</summary>
    public int Run => RunFrom(0);

    /// <summary>The newest result is a triple.</summary>
    public bool TripleJustOut => Sides.Count > 0 && Sides[0] == Bao;

    /// <summary>A streak of <see cref="LeastStreak"/> or more is going on.</summary>
    public bool IsStreak => Run >= LeastStreak;

    /// <summary>A run of three or more just ended: the newest result is the other side.</summary>
    public bool JustBroke => Sides.Count >= 4 && Sides[0] is Tai or Xiu && Sides[1] is Tai or Xiu && Sides[0] != Sides[1] && RunFrom(1) >= 3;

    /// <summary>The last four alternate Tài and Xỉu (cầu 1-1).</summary>
    public bool OneByOne =>
        Sides.Count >= 4 && Enumerable.Range(0, 4).All(i => Sides[i] is Tai or Xiu) && Enumerable.Range(0, 3).All(i => Sides[i] != Sides[i + 1]);

    private int RunFrom(int start)
    {
        if (Sides.Count <= start || Sides[start] == Bao)
        {
            return 0;
        }

        var run = 1;
        while (start + run < Sides.Count && Sides[start + run] == Sides[start])
        {
            run++;
        }

        return run;
    }
}

/// <summary>
/// What a guest of Sicbo Live's virtual table says in the page's chat (docs/THIET-KE-SICBO-LIVE.md §4.5; the owner's round 3, 2026-11-16): the
/// family's words (<see cref="SicboChatComposer"/>, read only — without its Thiềm Thừ, the 407 table's bonus this table has not) plus this
/// page's Live baskets: the dealer lines ("em"/"chị", never the word "dealer", by her own name when the table shows one), the road reads, the
/// crude slang the owner approved for the sandbox, the night's words only at night. The page's chat box takes 100 characters
/// (data/scene/c5-sicbo-livestream.scene <c>_maxLength</c>) and no word limit; its emotions are <c>"emo::N"</c>
/// (r001/C5SBL_ChatItemView.ts:102-160). Pure: the random source is given.
/// </summary>
internal static class SicboLiveChatComposer
{
    /// <summary>The page's chat input box: no guest says more than a player could.</summary>
    public const int MostLength = 100;

    /// <summary>How the page writes an emotion in its chat (r001/C5SBL_ChatItemView.ts:104, 160).</summary>
    public const string EmotionPrefix = "emo::";

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude Live slang is used instead of the family's milder slang (per cent).</summary>
    private const int LiveSlangShare = 45;

    // The page's emotions by mood, read off its own emoji (r001/C5SBL_ChatItemView.ts:105-155). Win: 😍 🤗 😆 😀. Loss: 😓 😭 😡 😤. Thinking:
    // 😲 🤨. Idle: 😛 😘 🙃.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type. A loss line never names a gate.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "ngon vl bú"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bu kèo đi", "vl", "gắt vl", "ghê dcm", "có cl tài", "xỉu cl"];

    // Lines to the dealer (the owner, 2026-11-16): "em" mostly, "chị" now and then, never the word "dealer"; a wish or a tease, never a claim.
    // {1} is a side's word when the line names one. Said when the table shows her no name of her own.
    private static readonly string[] DealerLines =
    [
        "em ơi lắc đẹp đi", "em xinh quá", "em ơi mở bát đi", "em lắc nhẹ tay thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá",
        "em hôm nay đẹp ghê", "chị ơi lắc đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị lắc mạnh lên",
    ];

    // The same, by her own name ({0}): "em {0}" mostly, "chị {0}" now and then. Every one names her.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} lắc đẹp đi", "em {0} mở bát đi", "em {0} ra {1} đi", "em {0} lắc nhẹ tay",
        "em {0} hôm nay đẹp", "yêu em {0} quá", "em {0} ơi lắc đi nào", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} lắc mạnh lên",
        "{0} ơi mở {1} đi",
    ];

    // The sides a dealer line may wish for.
    private static readonly string[] Sides = ["Tài", "Xỉu", "Chẵn", "Lẻ", "bão"];

    // Road reads: said only when the road genuinely shows it (SicboLiveRoad). {0} the running side's word, {1} the run's length.
    private static readonly string[] StreakReads =
        ["{0} bệt {1} tay rồi", "bệt {0} theo thôi ae", "cầu bệt {0} đẹp", "ôm {0} tiếp", "{0} về {1} tay liền", "bệt {0} rồi ae ơi", "theo {0} đến chết"];

    private static readonly string[] BrokeReads = ["gãy cầu rồi ae", "bệt gãy rồi", "cầu gãy, soi lại thôi", "gãy rồi đổi tay thôi", "bẻ cầu rồi"];

    private static readonly string[] OneByOneReads = ["cầu 1-1 đẹp ghê", "đánh 1-1 thôi ae", "cầu nhảy 1-1", "1-1 tiếp đi ae"];

    private static readonly string[] TripleReads = ["bão kìa ae", "vừa ra bão", "ai ăn bão không", "bão về rồi", "ôi bão"];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // The family's words of the 407 table that this one has not.
    private const string NotHere = "thiềm";

    // Night words: "ai còn thức" only late at night, "tối" from the evening on.
    private const string LateWord = "thức";
    private const string EveningWord = "tối";

    // The characters the page takes for a top tipper's badge (r001/C5SBL_ChatItemView.ts:64): never in a guest's words.
    private static readonly SearchValues<char> BadgeCharacters = SearchValues.Create("ĚŠČŘŽěščřžÄ");

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): 1K about 60 %, 5K 28 %, 10K 10 %, over 10K
    /// rare (20K and 50K, 1 % each). All the page's own gifts (<see cref="SicboLiveWire.Gifts"/>).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a burst repeats: the smallest two.</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A call of <paramref name="gate"/> (the family's 1..52), in the family's words.</summary>
    public static string? Call(short gate, bool slang, Random random) => Fitting(() => SicboChatComposer.Call(gate, slang, random));

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => SicboChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => SicboChatComposer.Lost(slang, random));

    /// <summary>An idle word that fits the hour: "ai còn thức" only late at night, the evening's words only from the evening on.</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        return Fitting(() => SicboChatComposer.Idle(slang, random), line => FitsTheHour(line, part));
    }

    /// <summary>A line to the dealer: by her own name (<see cref="PersonNameOf"/>) when the table shows one, every such line naming her.</summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        return Fitting(() => Spoken(Pick(name is null ? DealerLines : NamedDealerLines, random), name ?? "", random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's), or none: the word "dealer" dropped, what is left must be a person's
    /// name — letters only. A generic "Dealer 05" has none.
    /// </summary>
    public static string? PersonNameOf(string? dealerName)
    {
        if (string.IsNullOrWhiteSpace(dealerName))
        {
            return null;
        }

        var name = string.Join(' ', dealerName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Equals(DealerWord, StringComparison.OrdinalIgnoreCase)));
        return name.Length > 0 && name.All(IsNameCharacter) && !name.Contains(DealerWord, StringComparison.OrdinalIgnoreCase) && Fits(name) ? name : null;
    }

    /// <summary>A read of the road, or none when the road shows nothing worth saying.</summary>
    public static string? RoadRead(SicboLiveRoad road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        if (road.TripleJustOut)
        {
            return Fitting(() => Pick(TripleReads, random));
        }

        if (road.IsStreak)
        {
            var side = road.Sides[0] == SicboLiveRoad.Tai ? "Tài" : "Xỉu";
            return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(StreakReads, random), side, road.Run));
        }

        if (road.JustBroke)
        {
            return Fitting(() => Pick(BrokeReads, random));
        }

        return road.OneByOne ? Fitting(() => Pick(OneByOneReads, random)) : null;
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

    /// <summary>
    /// Whether the page shows <paramref name="line"/> as written and it is a line of this table: not empty, not too long, nothing it would take
    /// for an emotion or a badge, no word of the 407 table's bonus, never the word "dealer".
    /// </summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength
            && !line.Contains(EmotionPrefix, StringComparison.Ordinal)
            && line.AsSpan().IndexOfAny(BadgeCharacters) < 0
            && !line.Contains(NotHere, StringComparison.OrdinalIgnoreCase)
            && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether an idle line fits the hour: the night's words only at night.</summary>
    public static bool FitsTheHour(string line, DayPart part)
    {
        ArgumentNullException.ThrowIfNull(line);
        var lower = line.ToLowerInvariant();
        return (part == DayPart.LateNight || !lower.Contains(LateWord, StringComparison.Ordinal))
            && (part is DayPart.Evening or DayPart.LateNight || !lower.Contains(EveningWord, StringComparison.Ordinal));
    }

    private static string? Fitting(Func<string> draw, Func<string, bool>? also = null)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (draw() is var line && Fits(line) && (also is null || also(line)))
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

    // A dealer line as said: {0} the dealer's name, {1} a side's word (drawn only when the line names one).
    private static string Spoken(string line, string name, Random random) =>
        string.Format(CultureInfo.InvariantCulture, line, name, line.Contains("{1}", StringComparison.Ordinal) ? Sides[random.Next(Sides.Length)] : "");
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct SicboLiveGuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct SicboLiveGuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record SicboLiveChatTurn(IReadOnlyList<SicboLiveGuestLine> Lines, IReadOnlyList<SicboLiveGuestTip> Tips)
{
    public static SicboLiveChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, whether a page is open on this host, the part of the day, the table as this host reads it,
/// the plan of our round, the guests of that plan and those at the table now (names only), and the recent Dealer results the page shows (newest
/// first) for reading the road.
/// </summary>
internal sealed record SicboLiveChatSight(
    DateTimeOffset Now,
    bool Watched,
    DayPart Part,
    LiveTableRead? Table,
    SicboLiveVirtualRound? Plan,
    IReadOnlyList<SicboLiveGuest> RoundGuests,
    IReadOnlyList<SicboLiveGuest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of Sicbo Live's virtual table talk, and what they say (docs/THIET-KE-SICBO-LIVE.md §4.5; the owner's round 3, 2026-11-16, as
/// 305/306/323): asked once a turn, it answers the lines to tell and the tips to show. It reads only what every page was shown — the plan's
/// chips, the Dealer's result, the road — and claims nothing false: a call names the gate its guest just put the most on; a road read names
/// what the road genuinely shows; a reaction is by the rules on the Dealer's result; a dealer line, an idle word and a tip name nothing false.
/// The lines bunch around the result (calls while betting, reactions after it) and thin out between. No guest answers another. The lines'
/// ceiling is <see cref="LinesPerMinute"/> a minute; the tips have their own. Nothing is said while no page is open here. One caller at a time.
/// The density is the live pages' standard since the owner's 7th note of 2026-11-17 (Techplay's numbers for every C5 page: idle every 10-20 s,
/// bursts of 5, calls and reactions 40 per mille, the road 55 %), the same as 321/329.
/// </summary>
internal sealed class SicboLiveChatPace(ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random)
{
    /// <summary>Between two idle lines: this, and up to as much again (10-20 s, the live pages' standard).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while (305/306's burst).</summary>
    public const int MostBurst = 5;

    /// <summary>Of the tip turns, how many are a burst: one guest tapping the same small gift again and again (per cent).</summary>
    public const int TipBurstPercent = 30;

    public const int TipBurstLeast = 2;

    /// <summary>The most tips in a burst — and the tips' ceiling holds as many at once.</summary>
    public const int TipBurstMost = 3; // owner 2026-11-17: a tip burst is 2-3, no more.

    /// <summary>How often a guest calls its gate at its first chips of a round (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>How often a round whose road shows something has a guest read it (per mille; Tài Xỉu Live's 55 %).</summary>
    public const int RoadReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    public int LinesPerMinute { get; } = Math.Clamp(linesPerMinute, 1, 60);

    /// <summary>Between two tip turns: this, and up to half as much again.</summary>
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

    public SicboLiveChatTurn Turn(SicboLiveChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var now = sight.Now;
        if (!sight.Watched)
        {
            _waiting.Clear();
            _nextIdle = null;
            _nextTip = null;
            return SicboLiveChatTurn.Nothing;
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

    private void Calls(SicboLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? SicboLiveChatComposer.Emotion(SicboLiveChatComposer.ThinkingEmotions, random)
                : SicboLiveChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        RoadRead(sight, round, now);
    }

    private void RoadRead(SicboLiveChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the road shows a streak, a break, a 1-1 or a triple just out, a guest at the table says so — while betting.
        if (_roadRound == round.Id || sight.AtTable.Count == 0)
        {
            return;
        }

        _roadRound = round.Id;
        if (random.Next(1000) >= RoadReadChance || SicboLiveChatComposer.RoadRead(SicboLiveRoad.Of(sight.RecentResults), random) is not { } text)
        {
            return;
        }

        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, text, round.Id);
    }

    private void Reactions(SicboLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? SicboLiveChatComposer.Emotion(won ? SicboLiveChatComposer.WinEmotions : SicboLiveChatComposer.LossEmotions, random)
                : won ? SicboLiveChatComposer.Won(Slang(guest.Key), random) : SicboLiveChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(SicboLiveChatSight sight, DateTimeOffset now)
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
            text = SicboLiveChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = random.Next(100) < IdleEmotionShare
                ? SicboLiveChatComposer.Emotion(SicboLiveChatComposer.IdleEmotions, random)
                : SicboLiveChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(SicboLiveChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, SicboLiveChatComposer.Tip(random));
            return;
        }

        // A burst: the guest taps one small gift again and again, a moment apart; the next turn waits from its last tip.
        var amount = SicboLiveChatComposer.BurstTip(random);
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

    private SicboLiveChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<SicboLiveGuestLine>();
        var tips = new List<SicboLiveGuestTip>();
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
                    tips.Add(new SicboLiveGuestTip(wait.Name, amount));
                }

                continue;
            }

            if (wait.Round is { } called && (round is not { Status: LiveBetRoundStatus.Open } || round.Id != called))
            {
                // A call or a road read is of its round's betting: once it closes, it is not said.
                continue;
            }

            if (_tokens < 1)
            {
                continue;
            }

            _tokens -= 1;
            lines.Add(new SicboLiveGuestLine(wait.Name, wait.Text!));
        }

        return new SicboLiveChatTurn(lines, tips);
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

    private static string? NameOf(IReadOnlyList<SicboLiveGuest> guests, long playerId)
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
/// Sicbo Live's guests talk in its chat room on EVERY host (docs/THIET-KE-SICBO-LIVE.md §4.5): once a second it shows the pace what this host's
/// pages were shown and tells its lines — and its virtual tips — to this host's chat sockets (ILivestreamChat.Tell / TellTip: the host's memory,
/// no row, no money; a tip shows as DEALER_TIPS with no ledger). Off unless the virtual table and its chat are both on. Decoration: a failure is
/// logged and the next second goes on.
/// </summary>
internal sealed partial class SicboLiveBotChatter(
    SicboLiveBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    SicboLiveVirtualTable table,
    SicboLiveCrowd crowd,
    SicboLiveAudience audience,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<SicboLiveBotChatter> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the road from.</summary>
    private const int RecentResults = 12;

    private const short GameId = SicboLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.ChatOn || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new SicboLiveChatPace(rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random());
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

    private SicboLiveChatSight SightAt(DateTimeOffset now)
    {
        var watched = audience.WatchedAt(now);
        var view = watched ? desk.TableOf(GameId) : null;
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new SicboLiveChatSight(
            now,
            watched,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            watched ? crowd.GuestsAt(now) : [],
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sicbo Live's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
