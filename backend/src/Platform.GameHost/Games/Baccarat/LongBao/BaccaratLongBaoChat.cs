using System.Globalization;
using Games.Baccarat;
using Games.Baccarat.LongBao;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>
/// What a Baccarat Long Bảo guest says in our chat room (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.2): Baccarat Live's words, taken as they are
/// (<see cref="BaccaratLiveChatComposer"/>: the family's calls of its five gates, the owner's slang, idle words of the day's part, a read of the
/// road only when the road says it, lines to the dealer — "em" or "chị", by her own name when she has one, never the word "dealer" —, the
/// virtual tips' gifts, the emotions), the page's four more gates called in their own words, and every line kept under the page's own limit:
/// it refuses a line of 50 characters or more from a person (r002/C5BCLLB_ChatController.ts:165-168), so no guest ever says one. Pure: the
/// randomness is handed in.
/// </summary>
internal static class BaccaratLongBaoChatComposer
{
    /// <summary>The longest line a person can send on this page (it refuses 50 and more, r002/C5BCLLB_ChatController.ts:167).</summary>
    public const int MostLength = 49;

    /// <summary>How many draws a line gets to fit before none is said.</summary>
    public const int Attempts = 12;

    /// <summary>How the page writes an emotion (r002/C5BCLLB_ChatItemView.ts:100-102, 190): its 24, as Baccarat Live's page.</summary>
    public const string EmotionPrefix = BaccaratLiveChatComposer.EmotionPrefix;

    // The word a guest's line never has (the owner, 2026-11-16).
    private const string DealerWord = "dealer";

    // The page's four more gates, in its players' words (the rules image: LONG BẢO, ĐÔI BẤT KỲ, ĐÔI HOÀN HẢO). {0} is Con or Cái.
    private static readonly string[] DragonCalls =
        ["Long Bảo {0}", "{0} Long Bảo đi", "theo Long Bảo {0}", "Long Bảo {0} nào", "ôm Long Bảo {0}", "Long Bảo {0} ăn đậm", "rồng {0} đi ae", "{0} rồng nha"];

    private static readonly string[] EitherPairCalls =
        ["đôi bất kỳ", "đôi bất kỳ đi", "xin đôi bất kỳ", "đánh đôi bất kỳ", "đôi nào cũng được", "chờ đôi bất kỳ"];

    private static readonly string[] PerfectPairCalls =
        ["đôi hoàn hảo", "xin đôi hoàn hảo", "đôi hoàn hảo húp to", "múc đôi hoàn hảo", "đôi đồng chất đi", "hoàn hảo nổ đi ae"];

    public static IReadOnlyList<int> WinEmotions => BaccaratLiveChatComposer.WinEmotions;

    public static IReadOnlyList<int> LossEmotions => BaccaratLiveChatComposer.LossEmotions;

    public static IReadOnlyList<int> ThinkingEmotions => BaccaratLiveChatComposer.ThinkingEmotions;

    public static IReadOnlyList<int> IdleEmotions => BaccaratLiveChatComposer.IdleEmotions;

    /// <summary>A call of stored gate <paramref name="gate"/> (1–9), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return (BaccaratLongBaoGate)gate switch
        {
            >= BaccaratLongBaoGate.Player and <= BaccaratLongBaoGate.BankerPair => Fitting(() => BaccaratLiveChatComposer.Call(gate, slang, random)),
            BaccaratLongBaoGate.EitherPair => Fitting(() => Pick(EitherPairCalls, random)),
            BaccaratLongBaoGate.PerfectPair => Fitting(() => Pick(PerfectPairCalls, random)),
            BaccaratLongBaoGate.PlayerDragon => Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(DragonCalls, random), "Con")),
            BaccaratLongBaoGate.BankerDragon => Fitting(() => string.Format(CultureInfo.InvariantCulture, Pick(DragonCalls, random), "Cái")),
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate is 1 to 9."),
        };
    }

    public static string? Won(bool slang, Random random) => Fitting(() => BaccaratLiveChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) => Fitting(() => BaccaratLiveChatComposer.Lost(slang, random));

    /// <summary>An idle word, the night's words only at night.</summary>
    public static string? Idle(DayPart part, bool slang, Random random) => Fitting(() => BaccaratLiveChatComposer.Idle(part, slang, random));

    /// <summary>
    /// A line to the dealer, or none that fits: by her own name when she has one and the line still fits the page, else "em"/"chị" alone;
    /// never "dealer".
    /// </summary>
    public static string? Dealer(string? dealerName, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return Fitting(() => BaccaratLiveChatComposer.Dealer(dealerName, random)) ?? Fitting(() => BaccaratLiveChatComposer.Dealer(null, random));
    }

    /// <summary>A gift a guest tips the dealer: 1K about 60 %, 5K 28 %, 10K 10 %, over 10K rare (Baccarat Live's, the owner's 2026-11-16).</summary>
    public static long Tip(Random random) => BaccaratLiveChatComposer.Tip(random);

    /// <summary>The gift a burst of tips repeats: the smallest, now and then 5K.</summary>
    public static long BurstTip(Random random) => BaccaratLiveChatComposer.BurstTip(random);

    /// <summary>One of <paramref name="mood"/>'s emotions as the page writes one: "emo::N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random) => BaccaratLiveChatComposer.Emotion(mood, random);

    /// <summary>A read of what <paramref name="board"/> says, or none that fits.</summary>
    public static string? BoardRead(BaccaratBoard board, Random random) => Fitting(() => BaccaratLiveChatComposer.BoardRead(board, random));

    /// <summary>
    /// What the results the page shows say of the board (<paramref name="recentResults"/>, newest first, this table's result_raw strings, read
    /// by its own rules): the family's road reads (<see cref="BaccaratLiveChatComposer.BoardOf(IReadOnlyList{Coup})"/>), or nothing. Truthful:
    /// a player reading the same road sees the same.
    /// </summary>
    public static BaccaratBoard? BoardOf(IReadOnlyList<string> recentResults)
    {
        ArgumentNullException.ThrowIfNull(recentResults);
        return BaccaratLiveChatComposer.BoardOf(
            [.. recentResults.Take(BaccaratLiveChatComposer.BoardWindow).Select(BaccaratLongBaoResult.TryRead).TakeWhile(result => result is not null).Select(result => result!.Coup)]);
    }

    /// <summary>Whether a guest may say <paramref name="line"/> on this page: not empty, under its 50, no emotion's prefix, never "dealer".</summary>
    public static bool Fits(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line.Trim().Length > 0 && line.Length <= MostLength && !line.Contains(EmotionPrefix, StringComparison.Ordinal)
            && !line.Contains(DealerWord, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Fitting(Func<string?> draw)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (draw() is { } line && Fits(line))
            {
                return line;
            }
        }

        return null;
    }

    private static string Pick(string[] pool, Random random) => pool[random.Next(pool.Length)];
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct BaccaratLongBaoGuestLine(string Name, string Text);

/// <summary>A virtual tip a guest gives now: shown in the room only (TellTip), never a row nor a coin.</summary>
internal readonly record struct BaccaratLongBaoGuestTip(string Name, long Amount);

/// <summary>What the guests say and tip this turn.</summary>
internal sealed record BaccaratLongBaoChatTurn(IReadOnlyList<BaccaratLongBaoGuestLine> Lines, IReadOnlyList<BaccaratLongBaoGuestTip> Tips)
{
    public static BaccaratLongBaoChatTurn Nothing { get; } = new([], []);
}

/// <summary>What the chatter sees at a turn: the time, the day's part, the table, the round's plan, its guests, the road.</summary>
internal sealed record BaccaratLongBaoChatSight(
    DateTimeOffset Now,
    DayPart Part,
    LiveTableRead? Table,
    BaccaratLongBaoVirtualRound? Plan,
    IReadOnlyList<BaccaratLongBaoGuest> RoundGuests,
    IReadOnlyList<BaccaratLongBaoGuest> AtTable,
    IReadOnlyList<string> RecentResults);

/// <summary>
/// When Baccarat Long Bảo's guests speak and tip (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.2–§7.3; Baccarat Live's pace, the C5 pages' standard): a
/// few call the gate they just took, most rounds a guest reads the road when it says something, a few react to the result by how they did, an
/// idle line or one to the dealer every 10–20 s; the virtual tips have their own turn every <see cref="TipEvery"/> to half as much again, a
/// quarter of them a burst of one small gift (2–3). No guest answers another (the owner, 2026-11-16). Lines under a ceiling a minute, tips
/// under their own. The rates and the icon share are the bot settings' when <paramref name="knobs"/> gives them, read at each turn; else the
/// options given. Pure but for the randomness handed in.
/// </summary>
internal sealed class BaccaratLongBaoChatPace(
    ILiveRules rules, int linesPerMinute, int tipEverySeconds, int tipsPerMinute, Random random, Func<BotGameSettings?>? knobs = null)
{
    /// <summary>Between two idle lines: this, and up to as much again (the C5 pages' standard).</summary>
    public static readonly TimeSpan IdleEvery = BaccaratLiveChatPace.IdleEvery;

    /// <summary>The most lines the room says at once after a quiet while.</summary>
    public const int MostBurst = BaccaratLiveChatPace.MostBurst;

    public const int TipBurstPercent = BaccaratLiveChatPace.TipBurstPercent;
    public const int TipBurstLeast = BaccaratLiveChatPace.TipBurstLeast;
    public const int TipBurstMost = BaccaratLiveChatPace.TipBurstMost;

    /// <summary>A guest who just put chips down calls them with this chance (per mille).</summary>
    public const int CallChance = BaccaratLiveChatPace.CallChance;

    /// <summary>Once a round, the road is read out with this chance (per mille) when it says something.</summary>
    public const int BoardReadChance = BaccaratLiveChatPace.BoardReadChance;

    /// <summary>A guest who won or lost the round says so with this chance (per mille).</summary>
    public const int ReactionChance = BaccaratLiveChatPace.ReactionChance;

    /// <summary>A call is of chips this fresh at most.</summary>
    public static readonly TimeSpan CallFreshness = BaccaratLiveChatPace.CallFreshness;

    public double LinesPerMinute => LiveBotKnobs.LinesPerMinute(_knobs, linesPerMinute);

    public TimeSpan TipEvery => LiveBotKnobs.TipEvery(_knobs, tipEverySeconds);

    public int TipsPerMinute => LiveBotKnobs.TipsPerMinute(_knobs, tipsPerMinute);

    // An icon line is rare (the owner, 2026-11-17).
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

    public BaccaratLongBaoChatTurn Turn(BaccaratLongBaoChatSight sight)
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

    private void Calls(BaccaratLongBaoChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? BaccaratLongBaoChatComposer.Emotion(BaccaratLongBaoChatComposer.ThinkingEmotions, random)
                : BaccaratLongBaoChatComposer.Call(gate, Slang(guest.Key), random);
            Wait(now + Delay(CallDelay), name, text, round.Id);
        }

        BoardRead(sight, round, now);
    }

    private void BoardRead(BaccaratLongBaoChatSight sight, LiveBetRoundRecord round, DateTimeOffset now)
    {
        // Once a round, if the road says something and a guest is at the table, a guest reads it out — a call of its own.
        if (_boardRound == round.Id || sight.AtTable.Count == 0 || random.Next(1000) >= BoardReadChance
            || BaccaratLongBaoChatComposer.BoardOf(sight.RecentResults) is not { } board)
        {
            return;
        }

        _boardRound = round.Id;
        var guest = sight.AtTable[random.Next(sight.AtTable.Count)];
        Wait(now + Delay(CallDelay), guest.DisplayName, BaccaratLongBaoChatComposer.BoardRead(board, random), round.Id);
    }

    private void Reactions(BaccaratLongBaoChatSight sight, LiveBetRoundRecord? round, DateTimeOffset now)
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
                ? BaccaratLongBaoChatComposer.Emotion(won ? BaccaratLongBaoChatComposer.WinEmotions : BaccaratLongBaoChatComposer.LossEmotions, random)
                : won ? BaccaratLongBaoChatComposer.Won(Slang(guest.Key), random) : BaccaratLongBaoChatComposer.Lost(Slang(guest.Key), random);
            Wait(now + Delay(ReactionDelay), name, text, round: null);
        }
    }

    private void Idle(BaccaratLongBaoChatSight sight, DateTimeOffset now)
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
            text = BaccaratLongBaoChatComposer.Dealer(sight.Table?.Dealer?.DealerName, random);
        }
        else
        {
            text = LiveBotKnobs.Emotes(random, _knobs, IdleEmotionShare)
                ? BaccaratLongBaoChatComposer.Emotion(BaccaratLongBaoChatComposer.IdleEmotions, random)
                : BaccaratLongBaoChatComposer.Idle(sight.Part, Slang(guest.PlayerId), random);
        }

        Wait(now, guest.DisplayName, text, round: null);
    }

    private void Tips(BaccaratLongBaoChatSight sight, DateTimeOffset now)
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
            Tip(now, guest.DisplayName, BaccaratLongBaoChatComposer.Tip(random));
            return;
        }

        // A burst: one small gift tapped again and again, a moment apart; the next turn waits from its last tip.
        var amount = BaccaratLongBaoChatComposer.BurstTip(random);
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

    private BaccaratLongBaoChatTurn Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<BaccaratLongBaoGuestLine>();
        var tips = new List<BaccaratLongBaoGuestTip>();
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
                    tips.Add(new BaccaratLongBaoGuestTip(wait.Name, amount));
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
            lines.Add(new BaccaratLongBaoGuestLine(wait.Name, wait.Text!));
        }

        return new BaccaratLongBaoChatTurn(lines, tips);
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

    private static string? NameOf(IReadOnlyList<BaccaratLongBaoGuest> guests, long playerId)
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
/// Baccarat Long Bảo's guests in our chat room (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.2): every second, the pace's lines and tips told the room
/// through the core (<see cref="ILivestreamChat.Tell"/>, <see cref="ILivestreamChat.TellTip"/>) — this host's memory only, no row, no coin. Only
/// with the virtual table on; the chat goes on and off with the bot settings, second by second.
/// </summary>
internal sealed partial class BaccaratLongBaoBotChatter(
    BaccaratLongBaoBotOptions options,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    BaccaratLongBaoVirtualTable table,
    BaccaratLongBaoCrowd crowd,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<BaccaratLongBaoBotChatter> logger,
    IBotKnobs? knobs = null) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private const short GameId = global::Games.Baccarat.LongBao.BaccaratLongBaoRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new BaccaratLongBaoChatPace(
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
                    // The dealer the tip names is this table's now (owner 2026-11-17): "<User> đã tip <dealer>".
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

    private BaccaratLongBaoChatSight SightAt(DateTimeOffset now)
    {
        var view = desk.TableOf(GameId);
        var read = view?.Table;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        IReadOnlyList<string> recent = view is not null ? [.. view.Results.Take(BaccaratLiveChatComposer.BoardWindow).Select(result => result.ResultRaw)] : [];
        return new BaccaratLongBaoChatSight(
            now,
            clock.NowPart(),
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            crowd.GuestsAt(now),
            recent);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Baccarat Long Bảo's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
