using Games.TamHoa;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// The guests of Tam Hoa's virtual table chat at it (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5; the owner, 2026-12-26: "chat như người gõ thật"),
/// one line at a time at uneven gaps — more of them once the wheel has stopped —, at the pace the game's bot settings give an hour
/// (<see cref="LiveBotKnobs.LinesPerMinute"/>). What is said is true: a guest calls a gate its chips are on, says it won when it did and how
/// much, reads the road the table shows; one that asks is sometimes answered, one that wins congratulated. About one guest in four ever talks,
/// each in its own way of typing (<see cref="TamHoaVoice"/>), and neither a line nor its pattern comes back while the last
/// <see cref="LinesKept"/> stand. Only on the host that drives the rounds: one table, one voice. Told by the narrator as a player's line is:
/// words only, no row, no money. Hắc Hồng's chatter, copied.
/// </summary>
/// <remarks>
/// 🔴 A round's result lies in its row from the open on, but a player learns it from the wheel: 11006 brings it at the settlement and the client
/// turns the wheel for fourteen seconds before it stops (contract §4). Nothing here speaks of a result before the round is settled — the
/// round's own record carries none before then (§7) — nor before <see cref="Turning"/> of it has passed.
/// </remarks>
internal sealed partial class TamHoaGuestChatter(
    TamHoaCrowd crowd,
    TamHoaVirtualTable table,
    TamHoaBotOptions options,
    TamHoaDriver driver,
    TamHoaRoundView view,
    TamHoaNarrator narrator,
    BusinessCalendar calendar,
    TimeProvider time,
    IConfiguration configuration,
    ILogger<TamHoaGuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the table.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    /// <summary>How many of the last lines, and of their patterns, are not said again.</summary>
    public const int LinesKept = 60;

    /// <summary>The patterns kept back: fewer than the lines — some talks have ten patterns only.</summary>
    public const int PatternsKept = 24;

    /// <summary>One guest's lines are at least this far apart, but for an answer.</summary>
    public static readonly TimeSpan OneGuestEvery = TimeSpan.FromSeconds(50);

    /// <summary>
    /// How long a round's wheel takes to stop on its gate, from the 11006 of its settlement: fourteen seconds on the client (contract §4), and
    /// one more for the slowest to see it. Before it has passed nothing is said of the result.
    /// </summary>
    public static readonly TimeSpan WheelStopped = TimeSpan.FromSeconds(15);

    /// <summary>As <see cref="WheelStopped"/>, a jackpot popped: its congratulation comes up 4.2 seconds after the wheel stops (contract §4).</summary>
    public static readonly TimeSpan PopShown = TimeSpan.FromSeconds(19);

    /// <summary>How many rounds in a row of one gate make it worth saying.</summary>
    public const int HotAfter = 3;

    /// <summary>How many rounds without a gate make it worth saying: each comes one round in three.</summary>
    public const int ColdAfter = 6;

    /// <summary>What a round's winnings are said to be big from.</summary>
    public const long BigFrom = 2_000_000;

    private static readonly TimeSpan LeastGap = TimeSpan.FromMilliseconds(700);
    private const int Draws = 12;

    /// <summary>Whether the jackpot runs here: with it off nothing is said of the pool, though the table still shows one (contract §8.4).</summary>
    private readonly bool _jackpotOn = JackpotSwitch.Read(configuration, TamHoaGame.GameId).On;

    private readonly Random _random = new();
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _patterns = new();
    private readonly Dictionary<long, DateTimeOffset> _saidAt = [];

    // The loop only: when the next line is due, and the answer somebody's line is waiting for.
    private DateTimeOffset _nextAt;
    private (TamHoaTalk Talk, long NotBy, DateTimeOffset At)? _reply;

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
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, TamHoaBotOptions.DefaultChatPerMinute) * Pace(round, tableNow);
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

    /// <summary>The table's moment against its mean: quiet while the wheel turns, loud once it has stopped; about 1 over a round.</summary>
    private static double Pace(TamHoaRoundRecord round, DateTimeOffset now) => PhaseOf(round, now) switch
    {
        Phase.Locked or Phase.Turning => 0.5,
        Phase.Shown => 2,
        _ => 0.9,
    };

    /// <summary>How long the players of <paramref name="round"/> wait for its result, from its settlement: a pop's a little longer.</summary>
    internal static TimeSpan Turning(TamHoaRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Reveal is { Source: ResultSource.Jackpot } ? PopShown : WheelStopped;
    }

    private static Phase PhaseOf(TamHoaRoundRecord round, DateTimeOffset now) => round switch
    {
        { Status: TamHoaRoundStatus.Open } => Phase.Betting,
        { Status: TamHoaRoundStatus.Closed } => Phase.Locked,
        { Status: TamHoaRoundStatus.Settled, SettledAt: { } paid } => now < paid + Turning(round) ? Phase.Turning : Phase.Shown,
        _ => Phase.Other,
    };

    private bool Speak(TamHoaRoundRecord round, TamHoaDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var talkers = drawn.Guests.Where(guest => TamHoaVoice.Talks(guest.PlayerId) && !SpokeLately(guest.PlayerId, now)).ToList();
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

    private bool Reply(TamHoaRoundRecord round, TamHoaDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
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
            var topic = new TamHoaTopic(talk);
            if (talk == TamHoaTalk.Answer)
            {
                var down = drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).ToList();
                if (round.Status != TamHoaRoundStatus.Open || down.Count == 0)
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
    private TamHoaTopic? TopicFor(long playerId, TamHoaRoundRecord round, TamHoaDrawnRound drawn, DateTimeOffset now)
    {
        var elapsed = Elapsed(round, now);
        var down = drawn.BetsOf(playerId).Where(bet => bet.At <= elapsed).ToList();
        var roll = _random.Next(100);
        switch (PhaseOf(round, now))
        {
            case Phase.Betting when roll < 58:
                // Its last chips, while they are fresh.
                return down.Count == 0 || elapsed - down[^1].At > TimeSpan.FromSeconds(6) ? null
                    : down.Count == 2 && _random.Next(100) < 45 ? new TamHoaTopic(TamHoaTalk.CallTwo, down[^1].Gate, down[0].Gate)
                    : new TamHoaTopic(TamHoaTalk.Call, down[^1].Gate, Amount: down[^1].Amount);
            case Phase.Betting when roll < 74:
                return OfTheRoad(narrator.Road, _random);
            case Phase.Betting when roll < 81:
                return down.Count == 0 ? new TamHoaTopic(TamHoaTalk.Ask) : null;

            case Phase.Locked when roll < 80:
                return down.Count == 0 ? null : new TamHoaTopic(TamHoaTalk.Locked, down.MaxBy(bet => bet.Amount).Gate);
            case Phase.Turning when roll < 80:
                return down.Count == 0 ? null : new TamHoaTopic(TamHoaTalk.Turning, down.MaxBy(bet => bet.Amount).Gate);

            case Phase.Shown when roll < 92 && round.Reveal is { } reveal:
                return reveal.Source != ResultSource.Jackpot
                    ? OfTheResult(playerId, down, drawn, reveal.Result)
                    : new TamHoaTopic(down.Any(bet => bet.Gate == reveal.Result) ? TamHoaTalk.PoppedMine : TamHoaTalk.PoppedElsewhere, reveal.Result);
        }

        return roll >= 97 || !_jackpotOn || narrator.Pool is not { } pool || _random.Next(100) >= 35
            ? new TamHoaTopic(TamHoaTalk.Idle)
            : new TamHoaTopic(TamHoaTalk.Pool, Amount: pool);
    }

    /// <summary>How the round went for a guest: as the game pays its gates (<see cref="RoundRules.ReturnOf"/>).</summary>
    internal static TamHoaTopic? OfTheResult(long playerId, IReadOnlyList<TamHoaGuestBet> bets, TamHoaDrawnRound drawn, int result)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(drawn);
        if (bets.Count == 0)
        {
            return null;
        }

        var staked = bets.Sum(bet => bet.Amount);
        var net = drawn.ReturnOf(playerId, result) - staked;
        return !bets.Any(bet => bet.Gate == result) ? new TamHoaTopic(TamHoaTalk.Lost, bets.MaxBy(bet => bet.Amount).Gate, result, Amount: staked)
            : net <= 0 ? new TamHoaTopic(TamHoaTalk.WonLittle, result)
            : new TamHoaTopic(net >= BigFrom ? TamHoaTalk.WonBig : TamHoaTalk.Won, result, Amount: net);
    }

    /// <summary>
    /// What the settled rounds shown so far say (oldest first): the gate of the last <see cref="HotAfter"/> rounds or more, or one missing for
    /// <see cref="ColdAfter"/> and more. Null when they say neither.
    /// </summary>
    internal static TamHoaTopic? OfTheRoad(IReadOnlyList<TamHoaPast> road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var topics = new List<TamHoaTopic>();
        foreach (var gate in Wheel.All)
        {
            var missing = 0;
            while (missing < road.Count && road[^(missing + 1)].Result != gate)
            {
                missing++;
            }

            var running = 0;
            while (running < road.Count && road[^(running + 1)].Result == gate)
            {
                running++;
            }

            // A road all without it, or all of it, is shorter than its absence or its run: the number would not be true.
            if (missing >= ColdAfter && missing < road.Count)
            {
                topics.Add(new TamHoaTopic(TamHoaTalk.Cold, gate, Count: missing));
            }
            else if (running >= HotAfter && running < road.Count)
            {
                topics.Add(new TamHoaTopic(TamHoaTalk.Hot, gate, Count: running));
            }
        }

        return topics.Count == 0 ? null : topics[random.Next(topics.Count)];
    }

    /// <summary>The guest's line, when one comes that was not said lately; and, to a question or a win, somebody's answer some seconds on.</summary>
    private bool Say(TamHoaGuest guest, TamHoaTopic topic, DateTimeOffset now)
    {
        if (TamHoaChatComposer.Compose(topic, TamHoaVoice.Of(guest.PlayerId), calendar.LocalTimeOf(now).Hour, _random) is not { } line
            || _patterns.Contains(line.Pattern))
        {
            return false;
        }

        var key = TamHoaChatComposer.KeyOf(line.Text);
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
            TamHoaTalk.Ask when _random.Next(100) < 70 => TamHoaTalk.Answer,
            TamHoaTalk.WonBig or TamHoaTalk.PoppedMine when _random.Next(100) < 50 => TamHoaTalk.Cheer,
            _ => (TamHoaTalk?)null,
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

    private static TimeSpan Elapsed(TamHoaRoundRecord round, DateTimeOffset now) =>
        round.Status == TamHoaRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tam Hoa's virtual table: its chat skipped a look at the table")]
    private static partial void StepFailed(ILogger logger, Exception exception);

    /// <summary>The table's moment, as its players see it.</summary>
    private enum Phase
    {
        /// <summary>Bets are taken.</summary>
        Betting,

        /// <summary>They have stopped and the wheel is about to turn.</summary>
        Locked,

        /// <summary>The wheel is turning.</summary>
        Turning,

        /// <summary>It has stopped, and the bets are paid.</summary>
        Shown,

        /// <summary>A round being refunded, or refunded.</summary>
        Other,
    }
}
