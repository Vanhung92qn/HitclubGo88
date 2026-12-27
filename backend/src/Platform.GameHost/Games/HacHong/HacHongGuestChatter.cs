using Games.HacHong;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Protocol.HacHong;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// The guests of Hắc Hồng's virtual table chat at it (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.5; the owner, 2026-12-26: "chat như người gõ thật"),
/// one line at a time at uneven gaps — more of them once a round's cards are up —, at the pace the game's bot settings give an hour
/// (<see cref="LiveBotKnobs.LinesPerMinute"/>). What is said is true: a guest calls an entry its chips are on, says it won when it did and how
/// much, reads the road the table shows; one that asks is sometimes answered, one that wins congratulated. About one guest in four ever talks,
/// each in its own way of typing (<see cref="HacHongVoice"/>), and neither a line nor its pattern comes back while the last
/// <see cref="LinesKept"/> stand. Only on the host that drives the rounds: one table, one voice. Told by the narrator as a player's line is:
/// words only, no row, no money.
/// </summary>
/// <remarks>
/// 🔴 The cards are in the round's row from its close on, but a player sees them only from the 5006 of its settlement, and then one at a time
/// (contract §4: the third is up at 1,89 s, or 6,56 s when it is held back): nothing here speaks of them before the round is settled, and a
/// round's result only once <see cref="Turning"/> of it has passed. The round's own record carries no cards before then (§7).
/// </remarks>
internal sealed partial class HacHongGuestChatter(
    HacHongCrowd crowd,
    HacHongVirtualTable table,
    HacHongBotOptions options,
    HacHongDriver driver,
    HacHongRoundView view,
    HacHongNarrator narrator,
    BusinessCalendar calendar,
    TimeProvider time,
    IConfiguration configuration,
    ILogger<HacHongGuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the table.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    /// <summary>How many of the last lines, and of their patterns, are not said again.</summary>
    public const int LinesKept = 60;

    /// <summary>The patterns kept back: fewer than the lines — some talks have ten patterns only.</summary>
    public const int PatternsKept = 24;

    /// <summary>One guest's lines are at least this far apart, but for an answer.</summary>
    public static readonly TimeSpan OneGuestEvery = TimeSpan.FromSeconds(50);

    private static readonly TimeSpan LeastGap = TimeSpan.FromMilliseconds(700);
    private const int Draws = 12;

    /// <summary>
    /// How long a round's cards take to be up and its chips paid, from the 5006 of its settlement (contract §4, measured): the ordinary turn, the
    /// third card held back (<c>tc</c> = 1), and a jackpot's congratulation (<c>tc</c> = 2). Before it has passed nothing is said of the result.
    /// </summary>
    public static readonly TimeSpan CardsUp = TimeSpan.FromSeconds(5);

    /// <summary>As <see cref="CardsUp"/>, the third card held back.</summary>
    public static readonly TimeSpan CardsUpSlowly = TimeSpan.FromSeconds(10);

    /// <summary>As <see cref="CardsUp"/>, a jackpot popped.</summary>
    public static readonly TimeSpan CardsUpPopping = TimeSpan.FromSeconds(15);

    /// <summary>How many rounds without an entry make it worth saying, by entry: as often as each comes (contract §3.2).</summary>
    private static readonly int[] ColdAfter = [5, 5, 25, 12, 20, 5, 5, 5, 5];

    /// <summary>Whether the jackpot runs here: with it off nothing is said of the pool, though the table still shows one (contract §8.4).</summary>
    private readonly bool _jackpotOn = JackpotSwitch.Read(configuration, HacHongGame.GameId).On;

    private readonly Random _random = new();
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _patterns = new();
    private readonly Dictionary<long, DateTimeOffset> _saidAt = [];

    // The loop only: when the next line is due, and the answer somebody's line is waiting for.
    private DateTimeOffset _nextAt;
    private (HacHongTalk Talk, long NotBy, DateTimeOffset At)? _reply;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Step(time.GetUtcNow());
            }
            catch (Exception ex)
            {
                StepFailed(logger, ex);
            }

            try
            {
                await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>One look at the table at <paramref name="now"/>, this host's clock: a line when one is due.</summary>
    private void Step(DateTimeOffset now)
    {
        var knobs = crowd.Knobs;
        if (!LiveBotKnobs.Chats(knobs, options.Enabled, options.ChatEnabled) || driver.Lease is null
            || !LiveBotKnobs.Talks(knobs, () => narrator.Watching > 0) || view.Current is not { } round || view.DatabaseNow is not { } tableNow)
        {
            return;
        }

        var due = _reply is { } reply && now >= reply.At;
        if (!due && now < _nextAt)
        {
            return;
        }

        if (table.GuestsAt(round, tableNow).Count == 0 || table.DrawnOf(round) is not { } drawn)
        {
            return;
        }

        var said = due ? Reply(round, drawn, tableNow, now) : Speak(round, drawn, tableNow, now);
        if (!due)
        {
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, HacHongBotOptions.DefaultChatPerMinute) * Pace(round, tableNow);
            _nextAt = now + Gap(perMinute, _random);
        }

        if (said)
        {
            Forget(now);
        }
    }

    /// <summary>How long until the next line at <paramref name="perMinute"/> lines a minute: as unevenly as people come to speak.</summary>
    internal static TimeSpan Gap(double perMinute, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var seconds = 60 / perMinute * -Math.Log(1 - random.NextDouble());
        return TimeSpan.FromSeconds(Math.Clamp(seconds, LeastGap.TotalSeconds, 4 * 60 / perMinute));
    }

    /// <summary>The table's moment against its mean: quiet while the cards go up, loud once they are all up; about 1 over a round.</summary>
    private static double Pace(HacHongRoundRecord round, DateTimeOffset now) => PhaseOf(round, now) switch
    {
        Phase.Dealing or Phase.Turning => 0.6,
        Phase.Shown => 2,
        _ => 0.9,
    };

    /// <summary>How long the cards of <paramref name="round"/> take to be up and paid: by how its third card is turned.</summary>
    internal static TimeSpan Turning(HacHongRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Reveal switch
        {
            { Source: ResultSource.Jackpot } => CardsUpPopping,
            { Cards.IsDramaticThirdCard: true } => CardsUpSlowly,
            _ => CardsUp,
        };
    }

    private static Phase PhaseOf(HacHongRoundRecord round, DateTimeOffset now) => round switch
    {
        { Status: HacHongRoundStatus.Open } => Phase.Betting,
        { Status: HacHongRoundStatus.Closed } => Phase.Dealing,
        { Status: HacHongRoundStatus.Settled, SettledAt: { } paid } => now < paid + Turning(round) ? Phase.Turning : Phase.Shown,
        _ => Phase.Other,
    };

    private bool Speak(HacHongRoundRecord round, HacHongDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var talkers = drawn.Guests.Where(guest => HacHongVoice.Talks(guest.PlayerId) && !SpokeLately(guest.PlayerId, now)).ToList();
        for (var draw = 0; draw < Draws && talkers.Count > 0; draw++)
        {
            var guest = talkers[_random.Next(talkers.Count)];
            if (TopicFor(guest.PlayerId, round, drawn, tableNow) is { } topic && Say(guest, topic, now))
            {
                return true;
            }
        }

        return false;
    }

    private bool Reply(HacHongRoundRecord round, HacHongDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var (talk, notBy, _) = _reply!.Value;
        _reply = null;
        var elapsed = Elapsed(round, tableNow);
        for (var draw = 0; draw < Draws; draw++)
        {
            var guest = drawn.Guests[_random.Next(drawn.Guests.Count)];
            if (guest.PlayerId == notBy)
            {
                continue;
            }

            // The entry it is on, to one that asked — while bets are taken: an answer that comes after them helps nobody.
            var topic = new HacHongTopic(talk);
            if (talk == HacHongTalk.Answer)
            {
                var down = drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).ToList();
                if (round.Status != HacHongRoundStatus.Open || down.Count == 0)
                {
                    continue;
                }

                topic = topic with { Entry = down[0].Entry };
            }

            if (Say(guest, topic, now))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What this guest could say now: null when it has nothing true to say of what was drawn — another is asked.</summary>
    private HacHongTopic? TopicFor(long playerId, HacHongRoundRecord round, HacHongDrawnRound drawn, DateTimeOffset now)
    {
        var elapsed = Elapsed(round, now);
        var down = drawn.BetsOf(playerId).Where(bet => bet.At <= elapsed).ToList();
        var roll = _random.Next(100);
        switch (PhaseOf(round, now))
        {
            case Phase.Betting when roll < 58:
                // Its last chips, while they are fresh.
                return down.Count == 0 || elapsed - down[^1].At > TimeSpan.FromSeconds(6) ? null
                    : down.Count > 1 && _random.Next(100) < 45 ? new HacHongTopic(HacHongTalk.CallTwo, down[^1].Entry, down[0].Entry)
                    : new HacHongTopic(HacHongTalk.Call, down[^1].Entry, Amount: down[^1].Amount);
            case Phase.Betting when roll < 74:
                return OfTheRoad(narrator.Road, _random);
            case Phase.Betting when roll < 81:
                return down.Count == 0 ? new HacHongTopic(HacHongTalk.Ask) : null;

            case Phase.Dealing when roll < 80:
                return down.Count == 0 ? null : new HacHongTopic(HacHongTalk.Deal, down.MaxBy(bet => bet.Amount).Entry);

            // The third card is being held back on the felt: everybody watching sees it.
            case Phase.Turning when roll < 85:
                return round.Reveal is { Cards.IsDramaticThirdCard: true } && _random.Next(100) < 70 ? new HacHongTopic(HacHongTalk.Dramatic)
                    : down.Count == 0 ? null : new HacHongTopic(HacHongTalk.Deal, down.MaxBy(bet => bet.Amount).Entry);

            case Phase.Shown when roll < 92 && round.Reveal is { } reveal:
                if (reveal.Source != ResultSource.Jackpot)
                {
                    return OfTheResult(playerId, down, drawn, reveal.Cards, _random);
                }

                // A pop is on the suit entry the admin asked for — the straight flush's own suit —, and on that one alone: its other
                // entries (Đỏ or Đen, Sảnh, Thùng) came, but share nothing (docs/THIET-KE-HU.md §5).
                var popped = (int)Entries.Of(Deck.SuitOf(reveal.Cards.Cards[0]));
                return new HacHongTopic(down.Any(bet => bet.Entry == popped) ? HacHongTalk.PoppedMine : HacHongTalk.PoppedElsewhere, popped);
        }

        return roll >= 97 || !_jackpotOn || narrator.Pool is not { } pool || _random.Next(100) >= 35
            ? new HacHongTopic(HacHongTalk.Idle)
            : new HacHongTopic(HacHongTalk.Pool, Amount: pool);
    }

    /// <summary>How the round went for a guest: as the game pays its entries (<see cref="RoundRules.ReturnOf"/>).</summary>
    internal static HacHongTopic? OfTheResult(long playerId, IReadOnlyList<HacHongGuestBet> bets, HacHongDrawnRound drawn, Outcome outcome, Random random)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(random);
        if (bets.Count == 0)
        {
            return null;
        }

        var staked = bets.Sum(bet => bet.Amount);
        var net = drawn.ReturnOf(playerId, outcome) - staked;
        var won = bets.Where(bet => outcome.Wins((BetEntry)bet.Entry)).ToList();
        if (won.Count == 0)
        {
            // An entry that came, of those it was not on — Đỏ or Đen always came, so there is always one.
            var came = outcome.WinningEntries;
            return new HacHongTopic(HacHongTalk.Lost, bets.MaxBy(bet => bet.Amount).Entry, came[random.Next(came.Count)], Amount: staked);
        }

        var best = won.MaxBy(bet => Paytable.HundredthsOf((BetEntry)bet.Entry) * bet.Amount);
        return net <= 0 ? new HacHongTopic(HacHongTalk.WonLittle, best.Entry)
            : Paytable.HundredthsOf((BetEntry)best.Entry) >= 550 || net >= 4 * staked ? new HacHongTopic(HacHongTalk.WonBig, best.Entry, Amount: net)
            : new HacHongTopic(HacHongTalk.Won, best.Entry, Amount: net);
    }

    /// <summary>
    /// What the settled rounds shown so far say (oldest first): an entry that came in each of the last three, or one missing for as many rounds as
    /// its own <see cref="ColdAfter"/> and more. Null when they say neither.
    /// </summary>
    internal static HacHongTopic? OfTheRoad(IReadOnlyList<HacHongPast> road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var topics = new List<HacHongTopic>();
        for (var entry = 0; entry < Entries.Count; entry++)
        {
            var missing = 0;
            while (missing < road.Count && !Came(road[^(missing + 1)], entry))
            {
                missing++;
            }

            // A road all without it is shorter than its absence: its number would not be true.
            if (missing >= ColdAfter[entry] && missing < road.Count)
            {
                topics.Add(new HacHongTopic(HacHongTalk.Cold, entry, Count: missing));
            }
            else if (road.Count >= 3 && road.TakeLast(3).All(past => Came(past, entry)))
            {
                topics.Add(new HacHongTopic(HacHongTalk.Hot, entry));
            }
        }

        return topics.Count == 0 ? null : topics[random.Next(topics.Count)];

        static bool Came(HacHongPast past, int entry) => past.Cards.Count == Deck.Dealt && Outcome.Of(past.Cards).Wins((BetEntry)entry);
    }

    /// <summary>The guest's line, when one comes that was not said lately; and, to a question or a win, somebody's answer some seconds on.</summary>
    private bool Say(HacHongGuest guest, HacHongTopic topic, DateTimeOffset now)
    {
        if (HacHongChatComposer.Compose(topic, HacHongVoice.Of(guest.PlayerId), calendar.LocalTimeOf(now).Hour, _random) is not { } line
            || _patterns.Contains(line.Pattern))
        {
            return false;
        }

        var key = HacHongChatComposer.KeyOf(line.Text);
        if (_lines.Contains(key))
        {
            return false;
        }

        narrator.TellChat(guest.PlayerId, guest.DisplayName, line.Text);
        Keep(_lines, key, LinesKept);
        Keep(_patterns, line.Pattern, PatternsKept);
        _saidAt[guest.PlayerId] = now;
        var answer = topic.Talk switch
        {
            HacHongTalk.Ask when _random.Next(100) < 70 => HacHongTalk.Answer,
            HacHongTalk.WonBig or HacHongTalk.PoppedMine when _random.Next(100) < 50 => HacHongTalk.Cheer,
            _ => (HacHongTalk?)null,
        };
        if (answer is { } talk)
        {
            _reply = (talk, guest.PlayerId, now + TimeSpan.FromSeconds(2 + (4 * _random.NextDouble())));
        }

        return true;
    }

    private bool SpokeLately(long playerId, DateTimeOffset now) => _saidAt.TryGetValue(playerId, out var at) && now - at < OneGuestEvery;

    private void Forget(DateTimeOffset now)
    {
        foreach (var playerId in _saidAt.Where(said => now - said.Value >= OneGuestEvery).Select(said => said.Key).ToList())
        {
            _saidAt.Remove(playerId);
        }
    }

    private static TimeSpan Elapsed(HacHongRoundRecord round, DateTimeOffset now) =>
        round.Status == HacHongRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hắc Hồng's virtual table: its chat skipped a look at the table")]
    private static partial void StepFailed(ILogger logger, Exception exception);

    /// <summary>The table's moment, as its players see it.</summary>
    private enum Phase
    {
        /// <summary>Bets are taken.</summary>
        Betting,

        /// <summary>They have stopped and the cards are about to be turned.</summary>
        Dealing,

        /// <summary>The cards are going up.</summary>
        Turning,

        /// <summary>They are all up and the chips are paid.</summary>
        Shown,

        /// <summary>A round being refunded, or refunded.</summary>
        Other,
    }
}
