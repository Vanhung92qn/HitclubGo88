using System.Globalization;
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
/// chat and virtual bot chat): the family's words (<see cref="BauCuaChatComposer"/>, read only — the calls, the won and lost words, the
/// idle words but those that name Lộc Thú), kept to what this page shows. It drops, from every chat box, a line with a word longer than
/// <see cref="MostWordLength"/> (r001/C5BCLChatController.ts:111, 184) — the family takes 10 — so a line that does not fit is drawn again,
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

    // The page's emotions by mood, read off its own emoji (r007/C5BCLHelper.ts:66-115). Win: 😍 🤗 😆 😀. Loss: 😓 😭 😡 😤. Thinking: 😲 🤨.
    // Idle: 😛 😘 🙃. Left out: 1 🥶, 3 🤬, 5 🫣, 6 😴, 8 🤮, 14 🥺, 18 😵‍💫, 19 😮‍💨, 21 😱, 22 😵, 23 😑.
    public static readonly IReadOnlyList<int> WinEmotions = [7, 9, 11, 16];
    public static readonly IReadOnlyList<int> LossEmotions = [2, 10, 12, 15];
    public static readonly IReadOnlyList<int> ThinkingEmotions = [13, 20];
    public static readonly IReadOnlyList<int> IdleEmotions = [4, 17, 24];

    /// <summary>The family's idle words but those that name Lộc Thú: a version's guests never name another.</summary>
    public static readonly IReadOnlyList<string> IdleWords = BauCuaChatVoice.Without("Lộc Thú");

    /// <summary>A call of <paramref name="gate"/> (1–6, the live game's: the animal's order plus one), or none that fits.</summary>
    public static string? Call(short gate, bool slang, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gate, (short)1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gate, (short)6);
        return Fitting(() => BauCuaChatComposer.Call(gate - 1, slang, random));
    }

    public static string? Won(bool slang, Random random) => Fitting(() => BauCuaChatComposer.Won(slang, random));

    public static string? Lost(bool slang, Random random) => Fitting(() => BauCuaChatComposer.Lost(slang, random));

    public static string? Idle(bool slang, Random random) => Fitting(() => BauCuaChatComposer.Idle(IdleWords, slang, random));

    /// <summary>One of <paramref name="mood"/>'s emotions as the page writes one: "emo::N".</summary>
    public static string Emotion(IReadOnlyList<int> mood, Random random)
    {
        ArgumentNullException.ThrowIfNull(mood);
        ArgumentNullException.ThrowIfNull(random);
        return BauCuaLiveWire.EmotionPrefix + mood[random.Next(mood.Count)].ToString(CultureInfo.InvariantCulture);
    }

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
}

/// <summary>A line a guest says now: its name at the table and its words.</summary>
internal readonly record struct BauCuaLiveGuestLine(string Name, string Text);

/// <summary>
/// What the guests' chat sees at one turn: the time, whether a page is open on this host, the table as this host reads it, the plan of
/// our round (the chips every page is shown), the guests of that plan and those at the table now (names only).
/// </summary>
internal sealed record BauCuaLiveChatSight(
    DateTimeOffset Now,
    bool Watched,
    LiveTableRead? Table,
    BauCuaLiveVirtualRound? Plan,
    IReadOnlyList<BauCuaBot> RoundGuests,
    IReadOnlyList<BauCuaBot> AtTable);

/// <summary>
/// When the guests of Bầu Cua Live's virtual table talk, and what they say (docs/THIET-KE-BAU-CUA-LIVE.md §4.3): asked once a turn, it
/// answers the lines to say now. It reads only what every page was shown — the plan's chips, the Dealer's result — and claims nothing a
/// player could see is false: a call names the animal its guest just put the most on; a reaction is of a guest that won or lost by the
/// rules on the Dealer's result; an idle word names nothing.
/// <list type="bullet">
/// <item><b>A call</b>: a guest's first chips of our round, as the plan puts them down, now and then have it call that animal, or show a
///   thinking face — only while the round still takes bets, and only of chips put down a moment ago (a page that opens mid-round does not
///   hear a crowd calling chips of a minute ago).</item>
/// <item><b>A reaction</b>: when the Dealer's result comes, seen first without it, a guest of the round that won or lost now and then says
///   so, or shows it; even, it says nothing.</item>
/// <item><b>Idle</b>: every <see cref="IdleEvery"/> or so, a guest at the table says something about nothing in particular.</item>
/// </list>
/// The chances aim at some 15 to 25 lines an hour (a table of 17 to 60 guests, 57 % of them betting each ~55 s Dealer round); the room's
/// ceiling, <see cref="ChatPerHour"/> an hour with a burst of <see cref="MostBurst"/>, holds however many there are. Nothing is said while
/// no page is open here, and nothing waits for one. One caller at a time: not thread-safe (its random source with it).
/// </summary>
internal sealed class BauCuaLiveChatPace(ILiveRules rules, Random random)
{
    /// <summary>Between two idle lines: this, and up to as much again.</summary>
    public static readonly TimeSpan IdleEvery = TimeSpan.FromMinutes(5);

    /// <summary>The most lines the room says in an hour.</summary>
    public const int ChatPerHour = 24;

    /// <summary>The most lines the room says at once after a quiet while.</summary>
    public const int MostBurst = 2;

    /// <summary>How often a guest calls its animal at its first chips of a round (per mille).</summary>
    public const int CallChance = 5;

    /// <summary>How often a guest that won or lost says so, a round (per mille).</summary>
    public const int ReactionChance = 5;

    /// <summary>Chips put down longer ago than this are not called: the call answers what was just shown.</summary>
    public static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    // The share of calls, reactions and idle lines that are an emotion rather than words (per cent).
    private const int CallEmotionShare = 20;
    private const int ReactionEmotionShare = 40;
    private const int IdleEmotionShare = 30;

    // How long after what they answer a call and a reaction come: at least, at most.
    private static readonly (TimeSpan Least, TimeSpan Most) CallDelay = (TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
    private static readonly (TimeSpan Least, TimeSpan Most) ReactionDelay = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4));

    private readonly List<Waiting> _waiting = [];
    private readonly HashSet<long> _called = [];
    private long _callRound = -1;
    private long _unrevealedRound = -1;
    private long _reactionRound = -1;
    private double _tokens = MostBurst;
    private DateTimeOffset? _refilledAt;
    private DateTimeOffset? _nextIdle;

    public IReadOnlyList<BauCuaLiveGuestLine> Turn(BauCuaLiveChatSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var now = sight.Now;
        if (!sight.Watched)
        {
            // Nobody to hear: nothing said, nothing kept for later; the first idle line comes a while after a page opens.
            _waiting.Clear();
            _nextIdle = null;
            return [];
        }

        Refill(now);
        _nextIdle ??= now + Delay((IdleEvery, IdleEvery * 2));
        var round = sight.Table?.Round;
        Calls(sight, round, now);
        Reactions(sight, round, now);
        Idle(sight, now);
        return Due(round, now);
    }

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
        var text = random.Next(100) < IdleEmotionShare
            ? BauCuaLiveChatComposer.Emotion(BauCuaLiveChatComposer.IdleEmotions, random)
            : BauCuaLiveChatComposer.Idle(Slang(guest.PlayerId), random);
        Wait(now, guest.DisplayName, text, round: null);
    }

    private List<BauCuaLiveGuestLine> Due(LiveBetRoundRecord? round, DateTimeOffset now)
    {
        var lines = new List<BauCuaLiveGuestLine>();
        for (var i = 0; i < _waiting.Count;)
        {
            var line = _waiting[i];
            if (line.DueAt > now)
            {
                i++;
                continue;
            }

            _waiting.RemoveAt(i);
            if (line.Round is { } called && (round is not { Status: LiveBetRoundStatus.Open } || round.Id != called))
            {
                // A call is of its round's betting: once it closes, it is not said.
                continue;
            }

            if (_tokens >= 1)
            {
                _tokens -= 1;
                lines.Add(new BauCuaLiveGuestLine(line.Name, line.Text));
            }
        }

        return lines;
    }

    private void Wait(DateTimeOffset dueAt, string name, string? text, long? round)
    {
        if (text is not null)
        {
            _waiting.Add(new Waiting(dueAt, name, text, round));
        }
    }

    private void Refill(DateTimeOffset now)
    {
        if (_refilledAt is { } last && now > last)
        {
            _tokens = Math.Min(MostBurst, _tokens + ((now - last).TotalHours * ChatPerHour));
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

    private readonly record struct Waiting(DateTimeOffset DueAt, string Name, string Text, long? Round);
}

/// <summary>
/// Bầu Cua Live's guests talk in its chat room on EVERY host (docs/THIET-KE-BAU-CUA-LIVE.md §4.3): once a second it shows the pace what
/// this host's pages were shown and tells its lines to this host's chat sockets — the core's bots' way (ILivestreamChat.Tell: the host's
/// memory, no row, no money). Off unless the virtual table and its chat are both on. Chat is decoration: nothing it does fails anything
/// else; a failure is logged and the next second goes on.
/// </summary>
internal sealed partial class BauCuaLiveBotChatter(
    BauCuaLiveBotOptions options,
    ILivestreamChat chat,
    ILiveBetDesk desk,
    BauCuaLiveVirtualTable table,
    BauCuaLiveCrowd crowd,
    BauCuaLiveAudience audience,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<BauCuaLiveBotChatter> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private const short GameId = global::Games.BauCua.Live.BauCuaLiveRules.Id;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.ChatOn || catalog.RulesOf(GameId) is not { } rules)
        {
            return;
        }

        // Display only: no coin depends on it (CLAUDE.md rule 15 is the money's).
        var pace = new BauCuaLiveChatPace(rules, new Random());
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                foreach (var line in pace.Turn(SightAt(time.GetUtcNow())))
                {
                    chat.Tell(GameId, line.Name, line.Text);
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
        var read = watched ? desk.TableOf(GameId)?.Table : null;
        var plan = read?.Round is { } round ? table.PlanOf(round) : null;
        return new BauCuaLiveChatSight(
            now,
            watched,
            read,
            plan,
            read?.Round is { } ours && plan is not null ? crowd.GuestsAt(ours.OpensAt) : [],
            watched ? crowd.GuestsAt(now) : []);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bầu Cua Live's bot chat failed; the table goes on without it ({HeldBack} more failures held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, long heldBack);
}
