using Games.BatMon;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.BatMon;

namespace Platform.GameHost.Games.BatMon;

/// <summary>
/// The guests of Bát Môn's virtual table chat at it (docs/cong/go88/HOP-DONG-BAT-MON.md §8.5; the owner, 2026-12-26: "chat như người gõ thật"),
/// one line at a time at uneven gaps — more of them once a round's result shows —, at the pace the game's bot settings give an hour
/// (<see cref="LiveBotKnobs.LinesPerMinute"/>). What is said is true: a guest calls a gate its chips are on, says it won when it did and how
/// much, reads the road the table shows; one that asks is sometimes answered, one that wins congratulated. About one guest in four ever talks,
/// each in its own way of typing (<see cref="BatMonVoice"/>), and neither a line nor its pattern comes back while the last
/// <see cref="LinesKept"/> stand. Only on the host that drives the rounds: one table, one voice. Told by the narrator as a player's line is:
/// words only, no row, no money.
/// </summary>
/// <remarks>
/// 🔴 The outcome is in the round's row from its close on (§7), and shown by the 6006 at its payment, whose wheels take ten seconds: nothing here
/// speaks of it before <see cref="WheelsStop"/> after the payment, nor of the X2 cells before the close that drew them has committed.
/// </remarks>
internal sealed partial class BatMonGuestChatter(
    BatMonCrowd crowd,
    BatMonVirtualTable table,
    BatMonBotOptions options,
    BatMonDriver driver,
    BatMonRoundView view,
    BatMonNarrator narrator,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<BatMonGuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the table.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    /// <summary>The wheels have stopped this long after the payment: they turn ten seconds from the 6006 (contract §4).</summary>
    public static readonly TimeSpan WheelsStop = TimeSpan.FromSeconds(11);

    /// <summary>How many of the last lines, and of their patterns, are not said again.</summary>
    public const int LinesKept = 60;

    /// <summary>The patterns kept back: fewer than the lines — some talks have ten patterns only.</summary>
    public const int PatternsKept = 24;

    /// <summary>One guest's lines are at least this far apart, but for an answer.</summary>
    public static readonly TimeSpan OneGuestEvery = TimeSpan.FromSeconds(50);

    private static readonly TimeSpan LeastGap = TimeSpan.FromMilliseconds(700);
    private const int Draws = 12;

    private readonly Random _random = new();
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _patterns = new();
    private readonly Dictionary<long, DateTimeOffset> _saidAt = [];

    // The loop only: when the next line is due, and the answer somebody's line is waiting for.
    private DateTimeOffset _nextAt;
    private (BatMonTalk Talk, long NotBy, DateTimeOffset At)? _reply;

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
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, BatMonBotOptions.DefaultChatPerMinute) * Pace(round, tableNow);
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
        var seconds = 60 / perMinute * -Math.Log(1 - random.NextDouble());
        return TimeSpan.FromSeconds(Math.Clamp(seconds, LeastGap.TotalSeconds, 4 * 60 / perMinute));
    }

    /// <summary>The table's moment against its mean: quiet while the wheels turn, loud once they have stopped; about 1 over a round.</summary>
    private static double Pace(BatMonRoundRecord round, DateTimeOffset now) => PhaseOf(round, now) switch
    {
        Phase.Turning => 0.6,
        Phase.Shown => 2,
        _ => 0.9,
    };

    private static Phase PhaseOf(BatMonRoundRecord round, DateTimeOffset now) => round switch
    {
        { Status: BatMonRoundStatus.Open } => Phase.Betting,
        { Status: BatMonRoundStatus.Closed } => Phase.Bonus,
        { Status: BatMonRoundStatus.Settled, SettledAt: { } paid } => now < paid + WheelsStop ? Phase.Turning : Phase.Shown,
        _ => Phase.Other,
    };

    private bool Speak(BatMonRoundRecord round, BatMonDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var talkers = drawn.Guests.Where(guest => BatMonVoice.Talks(guest.PlayerId) && !SpokeLately(guest.PlayerId, now)).ToList();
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

    private bool Reply(BatMonRoundRecord round, BatMonDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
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

            // The gate it is on, to one that asked — while bets are taken: an answer that comes after them helps nobody.
            var topic = new BatMonTopic(talk);
            if (talk == BatMonTalk.Answer)
            {
                var down = drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).ToList();
                if (round.Status != BatMonRoundStatus.Open || down.Count == 0)
                {
                    continue;
                }

                topic = topic with { Gate = down[0].Gate };
            }

            if (Say(guest, topic, now))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What this guest could say now: null when it has nothing true to say of what was drawn — another is asked.</summary>
    private BatMonTopic? TopicFor(long playerId, BatMonRoundRecord round, BatMonDrawnRound drawn, DateTimeOffset now)
    {
        var elapsed = Elapsed(round, now);
        var down = drawn.BetsOf(playerId).Where(bet => bet.At <= elapsed).ToList();
        var roll = _random.Next(100);
        switch (PhaseOf(round, now))
        {
            case Phase.Betting when roll < 58:
                // Its last chips, while they are fresh.
                return down.Count == 0 || elapsed - down[^1].At > TimeSpan.FromSeconds(9) ? null
                    : down.Count > 1 && _random.Next(100) < 45 ? new BatMonTopic(BatMonTalk.CallTwo, down[^1].Gate, down[0].Gate)
                    : new BatMonTopic(BatMonTalk.Call, down[^1].Gate, Amount: down[^1].Amount);
            case Phase.Betting when roll < 74:
                return OfTheRoad(narrator.Road, _random);
            case Phase.Betting when roll < 81:
                return down.Count == 0 ? new BatMonTopic(BatMonTalk.Ask) : null;

            case Phase.Bonus when round.Bonus is { } bonus && roll < 80:
                var mine = down.Where(bet => bonus.Gates.Contains(bet.Gate)).ToList();
                return mine.Count > 0 ? new BatMonTopic(BatMonTalk.BonusMine, mine[0].Gate)
                    : down.Count > 0 ? new BatMonTopic(BatMonTalk.BonusElsewhere, bonus.Gates[_random.Next(bonus.Gates.Count)])
                    : null;

            case Phase.Turning when roll < 85:
                return down.Count == 0 ? null : new BatMonTopic(BatMonTalk.Spin, down.MaxBy(bet => bet.Amount).Gate);

            case Phase.Shown when roll < 92 && round is { Outcome: { } outcome, Bonus: { } bonus }:
                return round.Jackpot && outcome.IsJackpotPattern
                    ? new BatMonTopic(down.Any(bet => bet.Gate == outcome.Gates[0]) ? BatMonTalk.PoppedMine : BatMonTalk.PoppedElsewhere, outcome.Gates[0])
                    : OfTheResult(playerId, down, drawn, outcome, bonus);
        }

        return roll >= 97 || narrator.Pool is not { } pool || _random.Next(100) >= 35
            ? new BatMonTopic(BatMonTalk.Idle)
            : new BatMonTopic(BatMonTalk.Pool, Amount: pool);
    }

    /// <summary>How the round went for a guest: as the game pays its entries.</summary>
    internal static BatMonTopic? OfTheResult(long playerId, IReadOnlyList<BatMonGuestBet> bets, BatMonDrawnRound drawn, Outcome outcome, BonusCells bonus)
    {
        if (bets.Count == 0)
        {
            return null;
        }

        var staked = bets.Sum(bet => bet.Amount);
        var net = drawn.ReturnOf(playerId, outcome, bonus) - staked;
        var best = bets.MaxBy(bet => outcome.HitsOn(bet.Gate));
        var hits = outcome.HitsOn(best.Gate);
        if (hits == 0)
        {
            // The gate that came most, of those it was not on.
            var came = outcome.Gates.GroupBy(gate => gate).MaxBy(gate => gate.Count())!.Key;
            return new BatMonTopic(BatMonTalk.Lost, bets.MaxBy(bet => bet.Amount).Gate, came, Amount: staked);
        }

        return net <= 0 ? new BatMonTopic(BatMonTalk.WonLittle, best.Gate)
            : hits >= 3 || net >= 4 * staked ? new BatMonTopic(BatMonTalk.WonBig, best.Gate, Count: hits, Amount: net)
            : new BatMonTopic(BatMonTalk.Won, best.Gate, Amount: net);
    }

    /// <summary>
    /// What the paid rounds shown so far say (oldest first): a gate that came in each of the last three, or one missing for five and more. Null
    /// when they say neither.
    /// </summary>
    internal static BatMonTopic? OfTheRoad(IReadOnlyList<Platform.Protocol.BatMon.BatMonPast> road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var topics = new List<BatMonTopic>();
        for (var gate = 0; gate < Wheels.Gates; gate++)
        {
            var missing = 0;
            while (missing < road.Count && !Came(road[^(missing + 1)], gate))
            {
                missing++;
            }

            // A road all without it is shorter than its absence: its number would not be true.
            if (missing >= 5 && missing < road.Count)
            {
                topics.Add(new BatMonTopic(BatMonTalk.Cold, gate, Count: missing));
            }
            else if (road.Count >= 3 && road.TakeLast(3).All(past => Came(past, gate)))
            {
                topics.Add(new BatMonTopic(BatMonTalk.Hot, gate));
            }
        }

        return topics.Count == 0 ? null : topics[random.Next(topics.Count)];

        static bool Came(Platform.Protocol.BatMon.BatMonPast past, int gate) => past.Cells.Any(cell => Wheels.GateOf(cell) == gate);
    }

    /// <summary>The guest's line, when one comes that was not said lately; and, to a question or a win, somebody's answer some seconds on.</summary>
    private bool Say(BatMonGuest guest, BatMonTopic topic, DateTimeOffset now)
    {
        if (BatMonChatComposer.Compose(topic, BatMonVoice.Of(guest.PlayerId), calendar.LocalTimeOf(now).Hour, _random) is not { } line
            || _patterns.Contains(line.Pattern))
        {
            return false;
        }

        var key = BatMonChatComposer.KeyOf(line.Text);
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
            BatMonTalk.Ask when _random.Next(100) < 70 => BatMonTalk.Answer,
            BatMonTalk.WonBig or BatMonTalk.PoppedMine when _random.Next(100) < 50 => BatMonTalk.Cheer,
            _ => (BatMonTalk?)null,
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

    private static TimeSpan Elapsed(BatMonRoundRecord round, DateTimeOffset now) =>
        round.Status == BatMonRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bát Môn's virtual table: its chat skipped a look at the table")]
    private static partial void StepFailed(ILogger logger, Exception exception);

    /// <summary>The table's moment, as its players see it.</summary>
    private enum Phase
    {
        /// <summary>Bets are taken.</summary>
        Betting,

        /// <summary>They have stopped and the X2 cells show.</summary>
        Bonus,

        /// <summary>The wheels turn.</summary>
        Turning,

        /// <summary>They have stopped.</summary>
        Shown,

        /// <summary>A round being refunded, or refunded.</summary>
        Other,
    }
}
