using Platform.Core.Live;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// What the guests of one gen-B Live game say, drawn from <c>random</c>: null when there is nothing to say. Only WHAT — when, who and whether
/// it is true of the table is <see cref="LiveGenerationBGuestPace"/>'s. The dealer is "em" or "chị", or her own name — never the word "dealer"
/// (the owner, 2026-11-16).
/// </summary>
internal interface ILiveGenerationBVoice
{
    /// <summary>A guest that just put its chips on <paramref name="gate"/>.</summary>
    string? Call(short gate, bool slang, Random random);

    /// <summary>A guest the result paid, on <paramref name="gate"/> among others.</summary>
    string? Won(short gate, bool slang, Random random);

    string? Lost(bool slang, Random random);

    /// <summary>Small talk that fits the hour.</summary>
    string? Idle(DayPart part, bool slang, Random random);

    /// <summary>A read of the road as the page draws it, newest first; null when it has nothing to read.</summary>
    string? Road(IReadOnlyList<string> newestFirst, Random random);

    /// <summary>A word to the dealer, by the name the table shows when it is a person's.</summary>
    string? Dealer(string? dealerName, Random random);
}

/// <summary>A line or a tip a guest shows now: its name, and its words or its gift's price.</summary>
internal readonly record struct LiveGenerationBGuestSaying(string Name, string? Text, long Tip);

/// <summary>What the guests' chat sees at one turn: what every page was shown, and nothing else (CLAUDE.md §3.2 rule 17).</summary>
/// <param name="Round">The guests' chips of the table's round of ours; null for none.</param>
/// <param name="Standing">The guests at the table now.</param>
internal sealed record LiveGenerationBGuestSight(
    DateTimeOffset Now, DayPart Part, LiveTableView View, LiveGenerationBGuestRound? Round, IReadOnlyList<LiveGenerationBPlayer> Standing, BotGameSettings? Knobs);

/// <summary>
/// When the guests of a gen-B Live game talk and tip, at the pace the owner approved for the C5 pages (TaiXiuC5JackpotChatPace): a call as a
/// guest's first chips go down and, more than every other round, a read of the road — said only while our round takes bets —; a word from some
/// the settled round paid or not; every 10 to 20 s an idle word, a quarter of them to the dealer; a tip of a small gift every
/// <c>tip_every_seconds</c> to half as much again, now and then two or three in a row. Nobody answers anybody. No more lines than the bot
/// settings' <c>chat_per_hour</c>, no more tips than their <c>tips_per_minute</c>. Nothing at a table with no Dealer round for
/// <see cref="QuietAfter"/>: nobody talks to an empty chair. One caller at a time.
/// </summary>
internal sealed class LiveGenerationBGuestPace(ILiveGenerationBVoice voice, ILiveRules rules, Random random)
{
    /// <summary>The longest line a guest says: the page's input box.</summary>
    public const int MostLength = LiveGenerationBWire.MostChatLength;

    /// <summary>How long after its last sign of life the Dealer's table counts as empty.</summary>
    public static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(3);

    /// <summary>The gifts and how often each, per mille (the owner, 2026-11-16): every one of the tab's (<see cref="LiveGenerationBGifts"/>).</summary>
    public static readonly IReadOnlyList<(long Price, int PerMille)> TipShares = [(1_000, 600), (5_000, 280), (10_000, 100), (20_000, 10), (50_000, 10)];

    private const int LinesPerMinute = 20;
    private const int TipEverySeconds = 12;
    private const int TipsPerMinute = 24;
    private const int MostLinesAtOnce = 5;
    private const int MostTipsAtOnce = 3;
    private const int CallPerMille = 40;
    private const int RoadPerMille = 550;
    private const int ReactionPerMille = 40;
    private const int DealerPercent = 25;
    private const int TipBurstPercent = 25;
    private const int RoadLength = 12;
    private const int Attempts = 12;
    private static readonly TimeSpan IdleEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CallFreshness = TimeSpan.FromSeconds(3);

    private readonly List<Waiting> _waiting = [];
    private readonly HashSet<long> _called = [];
    private long _taking;
    private long _reacted;
    private double _lines = MostLinesAtOnce;
    private double _tips = MostTipsAtOnce;
    private DateTimeOffset? _lastTurn;
    private DateTimeOffset _nextIdle;
    private DateTimeOffset _nextTip;

    /// <summary>What is said and tipped at this turn, in order.</summary>
    public IReadOnlyList<LiveGenerationBGuestSaying> Turn(LiveGenerationBGuestSight sight)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var (now, table) = (sight.Now, sight.View.Table);
        var minutes = _lastTurn is { } last && now > last ? (now - last).TotalMinutes : 0;
        if (_lastTurn is null)
        {
            _nextIdle = now + Between(IdleEvery, IdleEvery * 2);
            _nextTip = now + TipWait(sight.Knobs);
        }

        _lastTurn = now;
        _lines = Math.Min(MostLinesAtOnce, _lines + (minutes * LiveBotKnobs.LinesPerMinute(sight.Knobs, LinesPerMinute)));
        _tips = Math.Min(MostTipsAtOnce, _tips + (minutes * LiveBotKnobs.TipsPerMinute(sight.Knobs, TipsPerMinute)));
        if (table.Dealer is not { } dealer || LastSignOf(dealer) is not { } sign || now - sign > QuietAfter)
        {
            _waiting.Clear();
            return [];
        }

        if (table.Round is { } round && sight.Round is { } plan)
        {
            if (LiveGenerationBNarration.TakesBets(table, now))
            {
                Calls(sight, round, plan);
            }
            else if (round is { Status: LiveBetRoundStatus.Settled, ResultRaw: { } result } && _taking == round.Id && _reacted != round.Id)
            {
                _reacted = round.Id;
                Reactions(plan, result, now);
            }
        }

        if (sight.Standing.Count > 0)
        {
            Idle(sight, dealer);
            Tips(sight);
        }

        return Due(table, now);
    }

    private static DateTimeOffset? LastSignOf(LiveDealerRound dealer) =>
        new[] { dealer.OpensAt, dealer.ClosesAt, dealer.ResultRecordedAt }.Max();

    private void Calls(LiveGenerationBGuestSight sight, LiveBetRoundRecord round, LiveGenerationBGuestRound plan)
    {
        var elapsed = sight.Now - round.OpensAt;
        if (_taking != round.Id)
        {
            _taking = round.Id;
            _called.Clear();
            if (sight.Standing.Count > 0 && random.Next(1000) < RoadPerMille)
            {
                var road = sight.View.Results.Take(RoadLength).Select(result => result.ResultRaw).ToList();
                Say(sight.Now + Between(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(8)), AnyOf(sight.Standing).Name, () => voice.Road(road, random), round.Id);
            }
        }

        foreach (var bet in plan.Bets.TakeWhile(bet => bet.At <= elapsed))
        {
            if (_called.Add(bet.PlayerId) && elapsed - bet.At <= CallFreshness && random.Next(1000) < CallPerMille)
            {
                Say(sight.Now + Between(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2)), NameOf(plan, bet.PlayerId),
                    () => voice.Call(bet.Gate, Slang(bet.PlayerId), random), round.Id);
            }
        }
    }

    private void Reactions(LiveGenerationBGuestRound plan, string result, DateTimeOffset now)
    {
        if (rules.Returns(result) is not { } returns)
        {
            return;
        }

        foreach (var guest in plan.Bets.GroupBy(bet => bet.PlayerId).Where(_ => random.Next(1000) < ReactionPerMille))
        {
            var net = guest.Sum(bet => (bet.Amount * returns.GetValueOrDefault(bet.Gate) / LiveSettlement.BasisPoints) - bet.Amount);
            if (net != 0)
            {
                var paid = guest.MaxBy(bet => returns.GetValueOrDefault(bet.Gate)).Gate;
                Say(now + Between(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4)), NameOf(plan, guest.Key),
                    () => net > 0 ? voice.Won(paid, Slang(guest.Key), random) : voice.Lost(Slang(guest.Key), random), whileTaking: null);
            }
        }
    }

    private void Idle(LiveGenerationBGuestSight sight, LiveDealerRound dealer)
    {
        if (sight.Now < _nextIdle)
        {
            return;
        }

        _nextIdle = sight.Now + Between(IdleEvery, IdleEvery * 2);
        var guest = AnyOf(sight.Standing);
        var toDealer = random.Next(100) < DealerPercent;
        Say(sight.Now, guest.Name, () => toDealer ? voice.Dealer(dealer.DealerName, random) : voice.Idle(sight.Part, Slang(guest.PlayerId), random), whileTaking: null);
    }

    private void Tips(LiveGenerationBGuestSight sight)
    {
        if (sight.Now < _nextTip)
        {
            return;
        }

        var guest = AnyOf(sight.Standing);
        var burst = random.Next(100) < TipBurstPercent;
        var price = burst ? TipShares[random.Next(100) < 80 ? 0 : 1].Price : DrawnTip();
        var at = sight.Now;
        for (var left = burst ? random.Next(2, MostTipsAtOnce + 1) : 1; left > 0; left--)
        {
            _waiting.Add(new Waiting(at, new LiveGenerationBGuestSaying(guest.Name, null, price), null));
            at += Between(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(2));
        }

        _nextTip = at + TipWait(sight.Knobs);
    }

    /// <summary>What has waited its time; a word about a round that no longer takes bets, and anything over the ceilings, is dropped.</summary>
    private List<LiveGenerationBGuestSaying> Due(LiveTableRead table, DateTimeOffset now)
    {
        var said = new List<LiveGenerationBGuestSaying>();
        foreach (var due in _waiting.Where(waiting => waiting.At <= now).OrderBy(waiting => waiting.At).ToList())
        {
            _waiting.Remove(due);
            if (due.WhileTaking is { } round && (table.Round?.Id != round || !LiveGenerationBNarration.TakesBets(table, now)))
            {
                continue;
            }

            ref var budget = ref due.Saying.Text is null ? ref _tips : ref _lines;
            if (budget >= 1)
            {
                budget -= 1;
                said.Add(due.Saying);
            }
        }

        return said;
    }

    // Drawn again until it fits the page: its box, no bracket (rich text) and none of its own dice marks, never the word "dealer".
    private void Say(DateTimeOffset at, string name, Func<string?> draw, long? whileTaking)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            if (draw() is { } line && Fits(line))
            {
                _waiting.Add(new Waiting(at, new LiveGenerationBGuestSaying(name, line, 0), whileTaking));
                return;
            }
        }
    }

    /// <summary>Whether the pages show <paramref name="line"/> as written, and a guest may say it.</summary>
    internal static bool Fits(string line) =>
        !string.IsNullOrWhiteSpace(line) && line.Length <= MostLength && line.IndexOfAny(['<', '>', '\n']) < 0
        && !line.Contains("txl", StringComparison.OrdinalIgnoreCase) && !line.Contains("dealer", StringComparison.OrdinalIgnoreCase);

    private long DrawnTip()
    {
        var roll = random.Next(TipShares.Sum(share => share.PerMille));
        foreach (var (price, perMille) in TipShares)
        {
            if (roll < perMille)
            {
                return price;
            }

            roll -= perMille;
        }

        return TipShares[0].Price;
    }

    private TimeSpan TipWait(BotGameSettings? knobs) => LiveBotKnobs.TipEvery(knobs, TipEverySeconds) is var every ? Between(every, every * 1.5) : default;

    private TimeSpan Between(TimeSpan least, TimeSpan most) => least + ((most - least) * random.NextDouble());

    private bool Slang(long playerId) => random.Next(100) < BotPersonas.SlangChance(BotPersonas.Of(playerId));

    private LiveGenerationBPlayer AnyOf(IReadOnlyList<LiveGenerationBPlayer> guests) => guests[random.Next(guests.Count)];

    private static string NameOf(LiveGenerationBGuestRound plan, long playerId) => plan.Guests.First(guest => guest.PlayerId == playerId).Name;

    private sealed record Waiting(DateTimeOffset At, LiveGenerationBGuestSaying Saying, long? WhileTaking);
}

/// <summary>
/// The guests of a gen-B Live game's virtual table talk and tip in its room, on every host: once a second the pace is shown what this host's
/// pages are, and what it says is told to them (<see cref="ILivestreamChat.Tell"/>, <see cref="ILivestreamChat.TellTip"/>: the host's memory —
/// a page that comes back finds the last lines —, no row, no money). Off with the virtual table; silent while the game's switch is closed or
/// its bot settings say so. Decoration: a turn that fails is logged and the next goes on.
/// </summary>
internal sealed partial class LiveGenerationBGuestChatter<TGame>(
    TGame game,
    LiveGenerationBGuests<TGame> guests,
    LiveGenerationBNarrator<TGame> narrator,
    ILivestreamChat chat,
    ILiveChatClock clock,
    ILiveBetDesk desk,
    ILiveRulesCatalog catalog,
    TimeProvider time,
    ILogger<LiveGenerationBGuestChatter<TGame>> logger) : BackgroundService
    where TGame : class, ILiveGenerationBGame
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!guests.Enabled || catalog.RulesOf(game.GameId) is not { } rules)
        {
            return;
        }

        var pace = new LiveGenerationBGuestPace(game.Guests.Voice, rules, new Random());
        var failures = new LogThrottle(time, TimeSpan.FromMinutes(1));
        using var timer = new PeriodicTimer(Tick, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                Speak(pace);
            }
            catch (Exception ex)
            {
                if (failures.TryWrite(out var heldBack))
                {
                    ChatFailed(logger, ex, game.Name, heldBack);
                }
            }
        }
    }

    private void Speak(LiveGenerationBGuestPace pace)
    {
        var knobs = guests.Knobs;
        if (!narrator.Open || !LiveBotKnobs.Chats(knobs, guests.Enabled, chatOption: false) || !LiveBotKnobs.Talks(knobs, () => narrator.Watched)
            || desk.TableOf(game.GameId) is not { } view)
        {
            return;
        }

        var round = view.Table.Round is { } ours ? guests.RoundOf(ours) : null;
        foreach (var saying in pace.Turn(new LiveGenerationBGuestSight(time.GetUtcNow(), clock.NowPart(), view, round, guests.Now(), knobs)))
        {
            if (saying.Text is { } text)
            {
                chat.Tell(game.GameId, saying.Name, text);
            }
            else
            {
                chat.TellTip(game.GameId, saying.Name, saying.Tip, view.Table.Dealer?.DealerName);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Game}: the guests' chat failed a turn; the table goes on without it ({HeldBack} more held back)")]
    private static partial void ChatFailed(ILogger logger, Exception exception, string game, long heldBack);
}
