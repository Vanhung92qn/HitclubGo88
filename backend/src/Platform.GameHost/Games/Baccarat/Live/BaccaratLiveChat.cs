using System.Globalization;
using Games.Baccarat;
using Games.Baccarat.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.Live;

/// <summary>
/// What a Baccarat Live guest says in our chat room (docs/THIET-KE-BACCARAT-LIVE.md §7; 323's round-4 standard, the owner 2026-11-16/17): the
/// family's calls and words (<see cref="BaccaratChatComposer"/>: Con, Cái, Hoà, Con Đôi, Cái Đôi), the owner's slang, idle words of the day's
/// part, a read of the board only when the board says it, lines to the dealer — "em" or "chị", by her own name when she has one, never the
/// word "dealer" — and the virtual tips' gifts. Every line fits the page's box (100, no word limit for family B) and is no emotion unless it
/// is one ("emo::N", the page's own: r002/C5BCL_ChatItemView.ts:101-160). Pure: the randomness is handed in.
/// </summary>
internal static class BaccaratLiveChatComposer
{
    /// <summary>The page's input box (scenes/c5_baccarat_livestream.scene, <c>cc.EditBox._maxLength</c>).</summary>
    public const int MostLength = 100;

    /// <summary>How the page writes an emotion (r002/C5BCL_ChatItemView.ts:101-104).</summary>
    public const string EmotionPrefix = "emo::";

    /// <summary>How many draws a line gets to fit before none is said.</summary>
    public const int Attempts = 12;

    // How often a line that may reach for slang takes the live slang rather than the family's (per cent).
    private const int LiveSlangShare = 45;

    // The page's emotions by mood (its 24, r002/C5BCL_ChatItemView.ts:104-155; 323's sets — the same pictures).
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    /// <summary>The family's idle words: the night's ("ai còn thức ko", "tối nay…") only at night.</summary>
    public static readonly IReadOnlyList<string> IdleWords = BaccaratChatComposer.IdleWords;

    /// <summary>The idle words that fit the daytime: the family's, less those about the night.</summary>
    public static readonly IReadOnlyList<string> IdleWordsDay =
        [.. IdleWords.Where(word => !word.Contains("thức", StringComparison.Ordinal) && !word.Contains("tối", StringComparison.Ordinal))];

    // The owner's approved slang for the sandbox (2026-11-16): the words people really type. A loss line never names a gate.
    private static readonly string[] WonSlangLive = ["bú đẹp vl", "húp trọn dcm", "ngon dcm", "bú no nê", "vào bờ dcm", "ăn dày vl", "bú sạch", "nặn bú vl"];
    private static readonly string[] LostSlangLive = ["dcm cay", "clmm", "xui điên", "vãi cả xui", "toang dcm", "cay vl dcm", "vợ ơi tạch", "đen vl clmm", "bay màu dcm"];
    private static readonly string[] IdleSlangLive = ["vãi", "dcm", "căng vl", "máu vl", "bu kèo đi", "vl", "gắt vl", "ghê dcm"];

    // Lines to the dealer, when she has no name of her own (the owner, 2026-11-16: "em" mostly, "chị" now and then, never "dealer"). A
    // wish or a tease, never a claim; {1} is Con or Cái when the line names one.
    private static readonly string[] DealerLines =
    [
        "em ơi chia đẹp đi", "em xinh quá", "em ơi lật bài đi", "em nặn từ từ thôi", "em ơi cho {1} đi", "em ra {1} đi", "yêu em quá",
        "em hôm nay đẹp ghê", "chị ơi chia đi nào", "chị xinh thế", "chị ơi ra {1} phát", "chị lật nhanh lên",
    ];

    // The same, calling her by her own name ({0}): every one names her; {1} is Con or Cái.
    private static readonly string[] NamedDealerLines =
    [
        "em {0} xinh quá", "em {0} ơi cho {1} đi", "em {0} chia đẹp đi", "em {0} lật bài đi", "em {0} ra {1} đi", "em {0} nặn nhẹ tay",
        "em {0} hôm nay đẹp", "yêu em {0} quá", "em {0} ơi chia đi nào", "chị {0} xinh thế", "chị {0} ra {1} phát", "chị {0} chia đẹp nha",
        "chị {0} cho {1} đi",
    ];

    // The word a guest's line never has (the owner, 2026-11-16), and so never a dealer's name kept: a generic "Dealer 05" is no name.
    private const string DealerWord = "dealer";

    // Reads of the board (đọc cầu): each said only when the results the page shows say it (BoardOf). {0} a side's word, {1} a count.
    private static readonly string[] StreakReads = ["{0} bệt {1} tay rồi", "bệt {0} theo đi ae", "{0} về liền {1} ván", "cầu bệt {0} đẹp", "ôm {0} tiếp thôi", "{0} đang bệt"];
    private static readonly string[] BrokeReads = ["gãy bệt {0} rồi", "{0} gãy rồi ae", "bệt {0} gãy", "hết bệt {0} rồi"];
    private static readonly string[] PingPongReads = ["cầu 1-1 đẹp", "đang 1-1 ae", "nhảy 1-1 kìa", "cầu nhảy Con Cái"];
    private static readonly string[] TieReads = ["Hoà ra nhiều ghê", "Hoà liên tục", "nay Hoà nhiều thế"];
    private static readonly string[] PairReads = ["vừa ra đôi kìa", "đôi về rồi", "ra đôi ngon"];

    /// <summary>
    /// The gifts a guest tips the dealer with and how often each, per mille (the owner, 2026-11-16): 1K about 60 %, 5K 28 %, 10K 10 %, over
    /// 10K rare. All the page's own gifts (<see cref="BaccaratLiveWire.Gifts"/>).
    /// </summary>
    public static readonly IReadOnlyList<(long Amount, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    public static readonly IReadOnlyList<long> SmallTips = [.. TipShares.Select(share => share.Amount)];

    /// <summary>The gifts a burst repeats: the smallest two.</summary>
    public static readonly IReadOnlyList<long> BurstTips = [1_000, 5_000];

    private static readonly int TipShareTotal = TipShares.Sum(share => share.PerMille);
    private const int BurstSmallestShare = 80;

    /// <summary>A call of stored gate <paramref name="gate"/> (1–5, the family's), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gate, (short)1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gate, (short)5);
        return Fitting(() => BaccaratChatComposer.Call(gate, slang, random));
    }

    public static string? Won(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(WonSlangLive, random)) : Fitting(() => BaccaratChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) =>
        slang && random.Next(100) < LiveSlangShare ? Fitting(() => Pick(LostSlangLive, random)) : Fitting(() => BaccaratChatComposer.Lost(slang, random));

    /// <summary>An idle word, the night's words only at night (<see cref="DayPart.Evening"/>, <see cref="DayPart.LateNight"/>).</summary>
    public static string? Idle(DayPart part, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (slang && random.Next(100) < LiveSlangShare)
        {
            return Fitting(() => Pick(IdleSlangLive, random));
        }

        var words = part is DayPart.Evening or DayPart.LateNight ? IdleWords : IdleWordsDay;
        return Fitting(() => words[random.Next(words.Count)] + Pick(BaccaratChatComposer.IdleTails, random));
    }

    /// <summary>A line to the dealer, or none that fits: by her own name when she has one, else "em"/"chị" alone; never "dealer".</summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var name = PersonNameOf(dealerName);
        return Fitting(() => Spoken(Pick(name is null ? DealerLines : NamedDealerLines, random), name ?? "", random));
    }

    /// <summary>
    /// The dealer's own name in <paramref name="dealerName"/> (the table's: HONNEY, Andrea, Amelie on table 77778), or none: the word
    /// "dealer" dropped, what is left must be letters — a person's name. A generic "Dealer 05" has none.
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
        return EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A read of what <paramref name="board"/> says, or none that fits.</summary>
    public static string? BoardRead(BaccaratBoard board, Random random)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(random);
        var side = board.Side is Winner.Player ? "Con" : "Cái";
        var pool = board.Kind switch
        {
            BaccaratBoardKind.Streak => StreakReads,
            BaccaratBoardKind.Broke => BrokeReads,
            BaccaratBoardKind.PingPong => PingPongReads,
            BaccaratBoardKind.Ties => TieReads,
            _ => PairReads,
        };
        return Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(pool, random), side, board.Count));
    }

    /// <summary>The most recent rounds a board read looks at.</summary>
    public const int BoardWindow = 8;

    /// <summary>A streak is this many winners of one side in a row, ties not breaking it (as the big road draws them).</summary>
    public const int StreakLeast = 4;

    /// <summary>
    /// What the results the page shows say of the board (<paramref name="recentResults"/>, newest first, result_raw strings), or nothing: a
    /// streak of one side (≥ <see cref="StreakLeast"/>, ties skipped), a streak of ≥ 3 that the newest round broke, four sides alternating, two
    /// ties or more in the window, or a pair in the newest round. Pure and truthful: a player reading the same road sees the same (CLAUDE.md
    /// rule 17: a bot says only what a player could see).
    /// </summary>
    public static BaccaratBoard? BoardOf(IReadOnlyList<string> recentResults)
    {
        ArgumentNullException.ThrowIfNull(recentResults);
        return BoardOf([.. recentResults.Take(BoardWindow).Select(BaccaratLiveResult.TryRead).TakeWhile(result => result is not null).Select(result => result!.Coup)]);
    }

    /// <summary>
    /// What the coups the page shows say of the board (<paramref name="recentCoups"/>, newest first, read already): the same reads as
    /// <see cref="BoardOf(IReadOnlyList{string})"/> — the family's road, whichever page's result form the coups were read from (Baccarat Long
    /// Bảo, 328, reads its own form and asks here).
    /// </summary>
    public static BaccaratBoard? BoardOf(IReadOnlyList<Coup> recentCoups)
    {
        ArgumentNullException.ThrowIfNull(recentCoups);
        var results = recentCoups.Take(BoardWindow).ToList();
        if (results.Count == 0)
        {
            return null;
        }

        var sides = results.Where(coup => coup.Winner != Winner.Tie).Select(coup => coup.Winner).ToList();
        var run = sides.Count == 0 ? 0 : sides.TakeWhile(side => side == sides[0]).Count();
        if (run >= StreakLeast)
        {
            return new BaccaratBoard(BaccaratBoardKind.Streak, sides[0], run);
        }

        if (run == 1 && sides.Count >= 4)
        {
            var before = sides.Skip(1).TakeWhile(side => side == sides[1]).Count();
            if (before >= 3)
            {
                return new BaccaratBoard(BaccaratBoardKind.Broke, sides[1], before);
            }

            if (sides.Take(4).Zip(sides.Skip(1).Take(3)).All(pair => pair.First != pair.Second))
            {
                return new BaccaratBoard(BaccaratBoardKind.PingPong, sides[0], 4);
            }
        }

        var ties = results.Count(coup => coup.Winner == Winner.Tie);
        if (ties >= 2)
        {
            return new BaccaratBoard(BaccaratBoardKind.Ties, Winner.Tie, ties);
        }

        var newest = results[0];
        return newest.PlayerPair || newest.BankerPair ? new BaccaratBoard(BaccaratBoardKind.Pair, newest.Winner, 1) : null;
    }

    /// <summary>Whether the page shows <paramref name="line"/> as written: not empty, not too long, nothing it would take for an emotion.</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength && !line.Contains(EmotionPrefix, StringComparison.Ordinal);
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

    // A dealer line as said: {0} the dealer's name, {1} Con or Cái (drawn only when the line names one).
    private static string Spoken(string line, string name, Random random) =>
        string.Format(CultureInfo.InvariantCulture, line, name, line.Contains("{1}", StringComparison.Ordinal) ? (random.Next(2) == 0 ? "Con" : "Cái") : "");
}

/// <summary>What the road shows that a guest may read out loud.</summary>
internal enum BaccaratBoardKind
{
    Streak,
    Broke,
    PingPong,
    Ties,
    Pair,
}

/// <summary>A read of the road: its kind, the side it is about (the streak's, the one broken, the newest), and its count.</summary>
internal sealed record BaccaratBoard(BaccaratBoardKind Kind, Winner Side, int Count);

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct BaccaratLiveGuestLine(string Name, string Text);

/// <summary>A virtual tip a guest gives now: shown in the room only (TellTip), never a row nor a coin.</summary>
internal readonly record struct BaccaratLiveGuestTip(string Name, long Amount);

/// <summary>What the guests say and tip this turn.</summary>
internal sealed record BaccaratLiveChatTurn(IReadOnlyList<BaccaratLiveGuestLine> Lines, IReadOnlyList<BaccaratLiveGuestTip> Tips)
{
    public static BaccaratLiveChatTurn Nothing { get; } = new([], []);
}

/// <summary>What the chatter sees at a turn: the time, the day's part, the table, the round's plan, its guests.</summary>
internal sealed record BaccaratLiveChatSight(
    DateTimeOffset Now,
    DayPart Part,
    LiveTableRead? Table,
    BaccaratLiveVirtualRound? Plan,
    IReadOnlyList<BaccaratLiveGuest> RoundGuests,
    IReadOnlyList<BaccaratLiveGuest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When Baccarat Live's guests speak and tip (docs/THIET-KE-BACCARAT-LIVE.md §7; 323's round-4 words): a few of them call the side they just
/// took, most rounds a guest reads the road when it says something, a few react to the result by how they did, an idle line or one to the
/// dealer every 10–20 s; the virtual tips have their own turn every <see cref="TipEvery"/> to half as much again, a quarter of them a burst of
/// one small gift. No guest answers another (the owner, 2026-11-16). Lines under a ceiling a minute, tips under their own. The guests talk
/// whether or not a page is open here (owner 2026-11-17). Pure but for the randomness handed in. The lines' density is the C5 pages' standard the owner set from Techplay (321/329) for
/// every C5 game (2026-11-17, the lead's unblock #7: "chat ảo RẤT ít" — 323's first pace said about a line a minute and never reached its
/// ceiling of 4).
/// The rates and the icon share are the bot settings' when <paramref name="knobs"/> gives them, read at each turn
/// (docs/THIET-KE-QUAN-LY-BOT.md §3.3); else the options given.
/// </summary>
internal sealed class BaccaratLiveChatPace(
    ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random, Func<BotGameSettings?>? knobs = null)
{
    /// <summary>Between two idle lines: this, and up to as much again (the C5 pages' standard; 305/306 speak idly every 6 s).</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);

    /// <summary>The most lines the room says at once after a quiet while (305/306's burst).</summary>
    public const int MostBurst = 5;

    public const int TipBurstPercent = 25;
    public const int TipBurstLeast = 2;
    public const int TipBurstMost = 3; // owner 2026-11-17: a tip burst is 2-3, no more.

    /// <summary>A guest who just put chips down calls them with this chance (per mille).</summary>
    public const int CallChance = 40;

    /// <summary>Once a round, the road is read out with this chance (per mille) when it says something (Tài Xỉu Live's 55 %).</summary>
    public const int BoardReadChance = 550;

    /// <summary>A guest who won or lost the round says so with this chance (per mille).</summary>
    public const int ReactionChance = 40;

    /// <summary>A call is of chips this fresh at most.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    public double LinesPerMinute => LiveBotKnobs.LinesPerMinute(_knobs, linesPerMinute);

    public TimeSpan TipEvery => LiveBotKnobs.TipEvery(_knobs, tipEverySeconds);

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
    private long _boardRound = -1;
    private long _unrevealedRound = -1;
    private long _reactionRound = -1;
    private double _tokens = MostBurst;
    private double _tipTokens = TipBurstMost;
    private DateTimeOffset? _refilledAt;
    private DateTimeOffset? _nextIdle;
    private DateTimeOffset? _nextTip;
    private BotGameSettings? _knobs;

    public BaccaratLiveChatTurn Turn(BaccaratLiveChatSight sight)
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

    private void Calls(BaccaratLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? BaccaratLiveChatComposer.Emotion(BaccaratLiveChatComposer.ThinkingEmotions, random)
                : BaccaratLiveChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        BoardRead(sight, round, now);
    }

    private void BoardRead(BaccaratLiveChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the road says something and a guest is at the table, a guest reads it out — a call of its own.
        if (_boardRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= BoardReadChance
            || BaccaratLiveChatComposer.BoardOf(sight.RecentResults) is not { } board)
        {
            return;
        }

        _boardRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, BaccaratLiveChatComposer.BoardRead(board, random), round.Id);
    }

    private void Reactions(BaccaratLiveChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
            var text = LiveBotKnobs.Emotes(random, _knobs, ReactionEmotionShare, times: 2)
                ? BaccaratLiveChatComposer.Emotion(won ? BaccaratLiveChatComposer.WinEmotions : BaccaratLiveChatComposer.LossEmotions, random)
                : won ? BaccaratLiveChatComposer.Won(Slang(guest.Key), random) : BaccaratLiveChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(BaccaratLiveChatSight sight, DateTimeOffset now)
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
            text = BaccaratLiveChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = LiveBotKnobs.Emotes(random, _knobs, IdleEmotionShare)
                ? BaccaratLiveChatComposer.Emotion(BaccaratLiveChatComposer.IdleEmotions, random)
                : BaccaratLiveChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(BaccaratLiveChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, BaccaratLiveChatComposer.Tip(random));
            return;
        }

        // A burst: one small gift tapped again and again, a moment apart; the next turn waits from its last tip.
        var amount = BaccaratLiveChatComposer.BurstTip(random);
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

    private BaccaratLiveChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<BaccaratLiveGuestLine>();
        var tips = new List<BaccaratLiveGuestTip>();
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
                    tips.Add(new BaccaratLiveGuestTip(wait.Name, amount));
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
            lines.Add(new BaccaratLiveGuestLine(wait.Name, wait.Text!));
        }

        return new BaccaratLiveChatTurn(lines, tips);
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

    private static string? NameOf(IReadOnlyList<BaccaratLiveGuest> guests, long playerId)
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
/// Baccarat Live's guests in our chat room (docs/THIET-KE-BACCARAT-LIVE.md §7): every second, the pace's lines and tips told the room through
/// the core (<see cref="ILivestreamChat.Tell"/>, <see cref="ILivestreamChat.TellTip"/>) — this host's memory only, no row, no coin. Only with
/// the virtual table and its chat on.
/// </summary>
internal sealed partial class BaccaratLiveBotChatter(
    BaccaratLiveBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    BaccaratLiveVirtualTable table,
    BaccaratLiveCrowd crowd,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<BaccaratLiveBotChatter> logger,
    IBotKnobs? knobs = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private const short GameId = global::Games.Baccarat.Live.BaccaratLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Off with the table (its compose switch); the chat itself goes on and off with the bot settings, second by second
        // (docs/THIET-KE-QUAN-LY-BOT.md §3.3).
        if (!options.Enabled || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new BaccaratLiveChatPace(
            rules, options.ChatPerMinute, options.TipEverySeconds, options.TipsPerMinute, new Random(), () => knobs?.Now(GameId));
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var settings = knobs?.Now(GameId);
                if (!LiveBotKnobs.Chats(settings, options.Enabled, options.ChatOn) || !LiveBotKnobs.Talks(settings, () => chat.IsHeard(GameId)))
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

    private BaccaratLiveChatSight SightAt(DateTimeOffset now)
    {
        var view = desk.TableOf(GameId);
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(BaccaratLiveChatComposer.BoardWindow).Select(result => result.ResultRaw)] : [];
        return new BaccaratLiveChatSight(
            now,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            crowd.GuestsAt(now),
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Live's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
