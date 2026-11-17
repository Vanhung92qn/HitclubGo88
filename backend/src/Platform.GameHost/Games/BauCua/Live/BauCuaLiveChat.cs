using System.Globalization;
using Games.BauCua;
using Games.BauCua.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.BauCua.Live;

/// <summary>
/// Whether a page of Bầu Cua Live is open on this host: every live game socket is told the table at least once a second (its heartbeat,
/// C5LiveSocket.Heartbeat), so a seat told within <see cref="Within"/> is a page still there. The guests' chat speaks only to a host
/// with a page to hear it. Any thread.
/// </summary>
internal sealed class BauCuaLiveAudience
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
/// What a guest of Bầu Cua Live's virtual table says in the page's chat (docs/THIET-KE-BAU-CUA-LIVE.md §4.3; the owner, 2026-11-13: our
/// chat and virtual bot chat; 2026-11-16: livelier — reads the board, talks to the dealer, uses street slang, fits the hour): the family's
/// words (<see cref="BauCuaChatComposer"/>, read only) plus this page's own Live-only baskets (the dealer lines, the board reads, the crude
/// slang the owner approved for the sandbox). Every line is kept to what this page shows — it drops, from every chat box, a line
/// with a word longer than <see cref="MostWordLength"/> (r001/C5BCLChatController.ts:111, 184) — so a line that does not fit is drawn again,
/// and none is said when none fits. Its emotions are the page's own, <c>"emo::N"</c> (<see cref="BauCuaLiveWire.EmotionPrefix"/>), not the
/// family's <c>"emo_N"</c>. Pure: the random source is given.
/// </summary>
internal static class BauCuaLiveChatComposer
{
    /// <summary>The longest word the page shows: a word is what lies between two spaces, in UTF-16 units, as JavaScript counts it.</summary>
    public const int MostWordLength = 8;

    /// <summary>The page's chat input box (scenes/c5baucualive.scene:16094): no guest says more than a player could.</summary>
    public const int MostLength = 100;

    /// <summary>How many draws a line gets to fit before nothing is said.</summary>
    public const int Attempts = 12;

    /// <summary>Of a slang line, how often the owner's crude Live slang is used instead of the family's milder slang (per cent).</summary>
    private const int LiveSlangShare = 45;

    // The page's emotions by mood, read off its own emoji (r007/C5BCLHelper.ts:66-115). Win: 😍 🤗 😆 😀. Loss: 😓 😭 😡 😤. Thinking: 😲 🤨.
    // Idle: 😛 😘 🙃. Left out: 1 🥶, 3 🤬, 5 🫣, 6 😴, 8 🤮, 14 🥺, 18 😵‍💫, 19 😮‍💨, 21 😱, 22 😵, 23 😑.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    /// <summary>The family's idle words but those that name Lộc Thú: a version's guests never name another.</summary>
    public static readonly IReadOnlyList<string> IdleWords = BauCuaChatVoice.Without("Lộc Thú");

    /// <summary>The idle words that fit the daytime: the family's, less those about the night ("ai còn thức ko", "tối nay…").</summary>
    public static readonly IReadOnlyList<string> IdleWordsDay =
        [.. IdleWords.Where(word => !word.Contains("thức", StringComparison.Ordinal) && !word.Contains("tối", StringComparison.Ordinal))];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type. Every word is at most MostWordLength, so the
    // page shows the line. Crude but a Vietnamese chat's cửa miệng; a loss line never names an animal, as the family's.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "ngon vl bú"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bu kèo đi", "vl", "gắt vl", "ghê dcm"];

    // Lines that talk to the dealer: only Bầu Cua Live has a dealer (the family's RNG games do not), so these live here, not in the shared
    // composer. The owner (2026-11-16): never the word "dealer" — a guest calls her "em" mostly, "chị" now and then, as people do. A wish or
    // a tease, never a claim; {1} is a random animal's word when the line names one. These are said when the dealer has no name of her own.
    private static readonly string[] DealerLines =
    [
        "em ơi lắc đẹp đi", "em xinh quá", "em ơi mở bát đi", "em lắc nhẹ tay thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá",
        "em hôm nay đẹp ghê", "chị ơi lắc đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị lắc mạnh lên",
    ];

    // The same, calling her by her own name ({0}, PersonNameOf the table's LiveDealerRound.DealerName): "em {0}" mostly, "chị {0}" now and
    // then. Every one names her; {1} is a random animal's word.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} lắc đẹp đi", "em {0} mở bát đi", "em {0} ra {1} đi", "em {0} lắc nhẹ tay",
        "em {0} hôm nay đẹp", "yêu em {0} quá", "em {0} ơi lắc đi nào", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} lắc mạnh lên",
        "chị {0} cho {1} đi",
    ];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // A read of the board (đọc cầu): said only of an animal that is genuinely hot in the results the page shows (HotGate), so nothing here
    // claims what a player could not see. {0} is the hot animal's word (Nai/Bầu/Gà/Cá/Cua/Tôm).
    private static readonly string[] BoardReads =
    [
        "{0} về nhiều ghê", "{0} đang về", "lại {0} nữa", "theo {0} đi ae", "con {0} đang nóng", "{0} ra liên tục",
        "cầu {0} đẹp", "vào {0} đi đang về", "{0} nóng vl", "ôm {0} tiếp thôi",
    ];

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): mostly the smallest — 1K about 60 %,
    /// 5K 28 %, 10K 10 % — and over 10K rare (20K and 50K, 1 % each). All the page's own gifts (r001/C5BCLGiftPopup; BauCuaLiveWire.Gifts).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    /// <summary>The gifts a guest tips with: <see cref="TipShares"/>' amounts.</summary>
    public static readonly IReadOnlyList<long> SmallTips = [.. TipShares.Select(share => share.Amount)];

    /// <summary>The gifts a burst repeats: the smallest two (<see cref="BurstTip"/>).</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    // How the shares add up (1 000), and of a burst how often its gift is the smallest (per cent; else 5K).
    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A call of <paramref name="gate"/> (1–6, the live game's: the animal's order plus one), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gate, (short)1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gate, (short)6);
        return Fitting(() => BauCuaChatComposer.Call(gate - 1, slang, random));
    }

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => BauCuaChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => BauCuaChatComposer.Lost(slang, random));

    /// <summary>An idle word, taking the night's words only when it is night (<see cref="DayPart.Evening"/> or <see cref="DayPart.LateNight"/>).</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        var words = part is DayPart.Evening or DayPart.LateNight ? IdleWords : IdleWordsDay;
        return Fitting(() => BauCuaChatComposer.Idle(words, slang, random));
    }

    /// <summary>
    /// A line talking to the dealer, or none that fits — "em" or "chị", never the word "dealer" (the owner, 2026-11-16): by her own name
    /// (<see cref="PersonNameOf"/> what the table shows) when she has one, every such line naming her; else "em"/"chị" alone.
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        return Fitting(() => Spoken(Pick(name is null ? DealerLines : NamedDealerLines, random), name ?? "", random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's), or none: the word "dealer" dropped, what is left must be a
    /// person's name — letters only — that the page shows. A generic "Dealer 05" has none.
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

    /// <summary>A read of the hot animal <paramref name="word"/> (its Vietnamese name), or none that fits.</summary>
    public static string? BoardRead(string word, Random random)
    {
        ArgumentException.ThrowIfNullOrEmpty(word);
        ArgumentNullException.ThrowIfNull(random);
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(BoardReads, random), word));
    }

    /// <summary>One of <paramref name="mood"/>'s emotions as the page writes one: "emo::N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return BauCuaLiveWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The gate (1–6) of the animal that is hot in <paramref name="recentResults"/> (newest first, result_raw strings), or none: over the
    /// last few rounds the page shows, the animal that appeared in at least <see cref="HotShare"/> of them. Pure, and truthful — a player
    /// reading the same history sees the same streak (CLAUDE.md rule 17: a bot says only what a player could see).
    /// </summary>
    public static short? HotGate(IReadOnlyList<string> recentResults)
    {
        ArgumentNullException.ThrowIfNull(recentResults);
        var window = Math.Min(HotWindow, recentResults.Count);
        if (window < HotLeast)
        {
            return null;
        }

        var seen = new int[BauCuaLiveAnimals.All.Count];
        for (var i = 0; i < window; i++)
        {
            if (BauCuaLiveAnimals.DiceOf(recentResults[i]) is not { } dice)
            {
                continue;
            }

            var inRound = new bool[seen.Length];
            foreach (var animal in new[] { dice.First, dice.Second, dice.Third })
            {
                inRound[BauCuaLiveAnimals.GateOf(animal) - 1] = true;
            }

            for (var g = 0; g < seen.Length; g++)
            {
                if (inRound[g])
                {
                    seen[g]++;
                }
            }
        }

        var best = 0;
        var bestGate = -1;
        for (var g = 0; g < seen.Length; g++)
        {
            if (seen[g] > best)
            {
                best = seen[g];
                bestGate = g;
            }
        }

        return bestGate >= 0 && best >= (int)Math.Ceiling(window * HotShare) ? (short)(bestGate + 1) : null;
    }

    /// <summary>The most recent rounds a board read looks at.</summary>
    private const int HotWindow = 8;

    /// <summary>The fewest rounds there must be before a board read is allowed.</summary>
    private const int HotLeast = 4;

    /// <summary>The share of the window an animal must appear in to be hot.</summary>
    private const double HotShare = 0.6;

    /// <summary>Whether the page shows <paramref name="line"/> as written: not too long, no word too long, nothing it would take for an emotion.</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength
            && !line.Contains(BauCuaLiveWire.EmotionPrefix, StringComparison.Ordinal)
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

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];

    // A letter of a name, its space, or a mark that a decomposed Vietnamese letter carries.
    private static bool IsNameCharacter(char character) =>
        character == ' ' || char.IsLetter(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;

    // A dealer line as said: {0} the dealer's name, {1} a random animal's word (drawn only when the line names one).
    private static string Spoken(string line, string name, Random random) =>
        string.Format(
            CultureInfo.InvariantCulture,
            line,
            name,
            line.Contains("{1}", StringComparison.Ordinal) ? BauCuaLiveAnimals.WordOf(BauCuaLiveAnimals.All[random.Next(BauCuaLiveAnimals.All.Count)]) : "");
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct BauCuaLiveGuestLine(string Name, string Text);

/// <summary>A tip a guest gives the dealer now: its name and the gift amount (shown only — no coin, no row; ILivestreamChat.TellTip).</summary>
internal readonly record struct BauCuaLiveGuestTip(string Name, long Amount);

/// <summary>What the pace says this turn: the lines to tell (Tell) and the tips to show (TellTip).</summary>
internal sealed record BauCuaLiveChatTurn(IReadOnlyList<BauCuaLiveGuestLine> Lines, IReadOnlyList<BauCuaLiveGuestTip> Tips)
{
    public static BauCuaLiveChatTurn Nothing { get; } = new([], []);
}

/// <summary>
/// What the guests' chat sees at one turn: the time, whether a page is open on this host, the part of the day (for idle words that fit the
/// hour), the table as this host reads it, the plan of our round (the chips every page is shown), the guests of that plan and those at the
/// table now (names only), and the recent Dealer results the page shows (newest first) for reading the board.
/// </summary>
internal sealed record BauCuaLiveChatSight(
    DateTimeOffset Now,
    bool Watched,
    DayPart Part,
    LiveTableRead? Table,
    BauCuaLiveVirtualRound? Plan,
    IReadOnlyList<BauCuaBot> RoundGuests,
    IReadOnlyList<BauCuaBot> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When the guests of Bầu Cua Live's virtual table talk, and what they say (docs/THIET-KE-BAU-CUA-LIVE.md §4.3; the owner, 2026-11-16:
/// livelier; at the live pages' density since the owner's 7th note of 2026-11-17, "chat ảo RẤT ít", for every C5 page: this first pace,
/// which 320/321/322/324/327/329 copied, said about a line a minute and never reached its ceiling — now Tài Xỉu Live's and Xóc Đĩa Live's,
/// as 321/329's): asked once a turn, it answers the lines to tell and the tips to show. It reads only what every page was shown — the plan's
/// chips, the Dealer's result, the results history — and claims nothing a player could see is false: a call names the animal its guest just
/// put the most on; a board read names an animal genuinely hot in the shown history; a reaction is by the rules on the Dealer's result; a
/// dealer line, an idle word and a tip name nothing false.
/// <list type="bullet">
/// <item><b>A call / board read</b>: at a guest's first chips, or once a round for a hot animal — round-bound, said only while betting.</item>
/// <item><b>A reaction</b>: when the Dealer's result comes, a guest of the round that won or lost says so, or shows it.</item>
/// <item><b>Idle / dealer</b>: every <see cref="IdleEvery"/> a guest says something — now and then to the dealer, by her own name when
///   the table shows one.</item>
/// <item><b>A tip</b> (shown only): every <see cref="TipEvery"/> to half as much again a guest tips the dealer a gift — mostly the smallest —
///   and <see cref="TipBurstPercent"/> % of the time taps one small gift again and again, a moment apart (the owner, 2026-11-16).</item>
/// </list>
/// No guest answers another (the owner, 2026-11-16: people here do not chat that way). The room's ceiling is <see cref="LinesPerMinute"/>
/// lines a minute with a burst of <see cref="MostBurst"/>; the tips have their own, <see cref="TipsPerMinute"/> with a burst of
/// <see cref="TipBurstMost"/> — they are not lines, and a burst is many at once. Nothing is said while no page is open here, and nothing
/// waits for one. One caller at a time: not thread-safe (its random source with it).
/// </summary>
internal sealed class BauCuaLiveChatPace(ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random)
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

    /// <summary>How often a guest calls its animal at its first chips of a round (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>How often a round with a hot animal has a guest read the board (per mille; Tài Xỉu Live's 55 %).</summary>
    public const int BoardReadChance = 550;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    /// <summary>The lines' ceiling a minute: however many guests there are, the room says no more.</summary>
    public int LinesPerMinute { get; } = Math.Clamp(linesPerMinute, 1, 60);

    /// <summary>Between two tip turns: this, and up to half as much again (the owner, 2026-11-16: about every 12–18 s by default).</summary>
    public TimeSpan TipEvery { get; } = TimeSpan.FromSeconds(Math.Clamp(tipEverySeconds, 1, 3600));

    /// <summary>The tips' own ceiling a minute: a page is never flooded with them, however the turns and bursts fall.</summary>
    public int TipsPerMinute { get; } = Math.Clamp(tipsPerMinute, 1, 120);

    // The share of calls, reactions, idle lines that are an emotion rather than words, and of idle lines that talk to the dealer (per cent).
    private const int CallEmotionShare = 20;
    private const int ReactionEmotionShare = 40;
    private const int IdleEmotionShare = 25;
    private const int DealerShareOfIdle = 25;

    // How long after what they answer a call, a board read and a reaction come, and between two tips of a burst: at least, at most.
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));
    private static readonly (TimeSpan Least, TimeSpan Most) TipBurstGap = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));

    private readonly List<Waiting> _waiting = [];
    private readonly HashSet<long> _called = [];
    private long _callRound = -1;
    private long _boardRound = -1;
    private long _unrevealedRound = -1;
    private long _reactionRound = -1;
    private double _tokens = MostBurst;
    private double _tipTokens = TipBurstMost;
    private DateTimeOffset? _refilledAt;
    private DateTimeOffset? _nextIdle;
    private DateTimeOffset? _nextTip;

    public BauCuaLiveChatTurn Turn(BauCuaLiveChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var now = sight.Now;
        if (!sight.Watched)
        {
            // Nobody to hear: nothing said, nothing kept for later; the first idle line and tip come a while after a page opens.
            _waiting.Clear();
            _nextIdle = null;
            _nextTip = null;
            return BauCuaLiveChatTurn.Nothing;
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

    // Between two tip turns: TipEvery, and up to half as much again.
    private (TimeSpan Least, TimeSpan Most) TipWait => (TipEvery, TipEvery + (TipEvery / 2));

    private void Calls(BauCuaLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? BauCuaLiveChatComposer.Emotion(BauCuaLiveChatComposer.ThinkingEmotions, random)
                : BauCuaLiveChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        BoardRead(sight, round, now);
    }

    private void BoardRead(BauCuaLiveChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if an animal is genuinely hot and a guest is at the table, a guest calls the streak — a call of its own.
        if (_boardRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= BoardReadChance
            || BauCuaLiveChatComposer.HotGate(sight.RecentResults) is not { } gate || !BauCuaLiveAnimals.TryAnimalOfGate(gate, out var animal))
        {
            return;
        }

        _boardRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, BauCuaLiveChatComposer.BoardRead(BauCuaLiveAnimals.WordOf(animal), random), round.Id);
    }

    private void Reactions(BauCuaLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
            var net = guest.Sum(bet => bet.Amount * (long)returns.GetValueOrDefault(bet.Gate) / LiveSettlement.BasisPoints - bet.Amount);
            if (net == 0 || random.Next(1000) >= ReactionChance || NameOf(sight.RoundGuests, guest.Key) is not { } name)
            {
                continue;
            }

            var won = net > 0;
            var text = random.Next(100) < ReactionEmotionShare
                ? BauCuaLiveChatComposer.Emotion(won ? BauCuaLiveChatComposer.WinEmotions : BauCuaLiveChatComposer.LossEmotions, random)
                : won ? BauCuaLiveChatComposer.Won(Slang(guest.Key), random) : BauCuaLiveChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(BauCuaLiveChatSight sight, DateTimeOffset now)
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
            // To the dealer the page shows: by her own name when she has one (the table's, as the page's video reads it).
            text = BauCuaLiveChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = random.Next(100) < IdleEmotionShare
                ? BauCuaLiveChatComposer.Emotion(BauCuaLiveChatComposer.IdleEmotions, random)
                : BauCuaLiveChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(BauCuaLiveChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, BauCuaLiveChatComposer.Tip(random));
            return;
        }

        // A burst: the guest taps one small gift again and again, a moment apart (the owner, 2026-11-16: "spam" a tip). The next turn waits
        // from its last tip — one burst at a time.
        var amount = BauCuaLiveChatComposer.BurstTip(random);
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

    private BauCuaLiveChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<BauCuaLiveGuestLine>();
        var tips = new List<BauCuaLiveGuestTip>();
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
                    tips.Add(new BauCuaLiveGuestTip(wait.Name, amount));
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
            lines.Add(new BauCuaLiveGuestLine(wait.Name, wait.Text!));
        }

        return new BauCuaLiveChatTurn(lines, tips);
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

    private static string? NameOf(IReadOnlyList<BauCuaBot> guests, long playerId)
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
/// Bầu Cua Live's guests talk in its chat room on EVERY host (docs/THIET-KE-BAU-CUA-LIVE.md §4.3): once a second it shows the pace what
/// this host's pages were shown and tells its lines — and its virtual tips — to this host's chat sockets (ILivestreamChat.Tell / TellTip:
/// the host's memory, no row, no money; a tip shows as DEALER_TIPS with no ledger). Off unless the virtual table and its chat are both on.
/// Chat is decoration: nothing it does fails anything else; a failure is logged and the next second goes on.
/// </summary>
internal sealed partial class BauCuaLiveBotChatter(
    BauCuaLiveBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    BauCuaLiveVirtualTable table,
    BauCuaLiveCrowd crowd,
    BauCuaLiveAudience audience,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<BauCuaLiveBotChatter> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>The most recent Dealer results the pace reads the board from.</summary>
    private const int RecentResults = 8;

    private const short GameId = global::Games.BauCua.Live.BauCuaLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.ChatOn || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new BauCuaLiveChatPace(rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random());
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

    private BauCuaLiveChatSight SightAt(DateTimeOffset now)
    {
        var watched = audience.WatchedAt(now);
        var view = watched ? desk.TableOf(GameId) : null;
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(RecentResults).Select(result => result.ResultRaw)] : [];
        return new BauCuaLiveChatSight(
            now,
            watched,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            watched ? crowd.GuestsAt(now) : [],
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bầu Cua Live's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
