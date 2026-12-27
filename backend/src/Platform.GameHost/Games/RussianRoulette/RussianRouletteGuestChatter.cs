using Games.RussianRoulette;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// The guests of Russian Roulette's virtual table chat at it (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5; the owner, 2026-12-26: "chat như
/// người gõ thật"), one line at a time at uneven gaps — more of them once the gunman has fallen —, at the pace the game's bot settings give an
/// hour (<see cref="LiveBotKnobs.LinesPerMinute"/>). What is said is true: a guest calls a gate its chips are on, says it won when it did and
/// how much, reads the road the table shows; one that asks is sometimes answered, one that wins congratulated. About one guest in four ever
/// talks, each in its own way of typing (<see cref="RussianRouletteVoice"/>), and neither a line nor its pattern comes back while the last
/// <see cref="LinesKept"/> stand. Only on the host that drives the rounds: one table, one voice. Told by the narrator as a player's line is:
/// words only, no row, no money.
/// </summary>
/// <remarks>
/// 🔴 The outcome is in the round's row from its close on, but a player sees it only when the gunman falls, deep inside the show the 8006 of the
/// settlement starts (contract §4: the client spins the cylinder 4,5 s, tosses the coin 6,5 s, then fires a shot every few seconds, the live one
/// at <see cref="BulletAt"/>). Nothing here speaks of a result before <see cref="Turning"/> of the settlement has passed, and nothing of the
/// round's outcome at all before it is settled — the round's own record carries none before then (§7).
/// </remarks>
internal sealed partial class RussianRouletteGuestChatter(
    RussianRouletteCrowd crowd,
    RussianRouletteVirtualTable table,
    RussianRouletteBotOptions options,
    RussianRouletteDriver driver,
    RussianRouletteRoundView view,
    RussianRouletteNarrator narrator,
    BusinessCalendar calendar,
    TimeProvider time,
    IConfiguration configuration,
    ILogger<RussianRouletteGuestChatter> logger) : BackgroundService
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
    /// What the client plays before its first shot, from the 8006 of the settlement: the toast it holds the screen with (1,5 s, UI:139-142),
    /// the cylinder spinning (4,5 s) and the coin toss (6,5 s) — contract §4, CFG:21-28.
    /// </summary>
    public static readonly TimeSpan BeforeTheShots = TimeSpan.FromSeconds(12.5);

    /// <summary>
    /// When each chamber's shot lands, from the first shot's run starting, in seconds (T661/RRConfig.ts:26 <c>TIME_BULLET_WIN_LIST</c>): the
    /// live chamber's is the moment the loser falls and everyone watching sees how the round went.
    /// </summary>
    private static readonly double[] BulletSeconds = [4, 8, 12, 16, 20.5, 26];

    /// <summary>The jackpot's own run, played after the shots on a popped round (CFG:28, the seven seconds of §4).</summary>
    public static readonly TimeSpan JackpotRun = TimeSpan.FromSeconds(7);

    /// <summary>How many rounds without a gate make it worth saying, by gate in <see cref="Entries.All"/>'s order: as often as each comes — a
    /// gunman one round in two, a chamber one in six.</summary>
    private static readonly int[] ColdAfter = [5, 5, 12, 12, 12, 12, 12, 12];

    /// <summary>Whether the jackpot runs here: with it off nothing is said of the pool, though the table still shows one (contract §8.4).</summary>
    private readonly bool _jackpotOn = JackpotSwitch.Read(configuration, RussianRouletteGame.GameId).On;

    private readonly Random _random = new();
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _patterns = new();
    private readonly Dictionary<long, DateTimeOffset> _saidAt = [];

    // The loop only: when the next line is due, and the answer somebody's line is waiting for.
    private DateTimeOffset _nextAt;
    private (RussianRouletteTalk Talk, long NotBy, DateTimeOffset At)? _reply;

    /// <summary>When chamber <paramref name="chamber"/>'s shot lands, from the settlement: nobody sees the result before it.</summary>
    public static TimeSpan BulletAt(int chamber) => Entries.IsChamber(chamber)
        ? BeforeTheShots + TimeSpan.FromSeconds(BulletSeconds[chamber - Entries.FirstChamber])
        : throw new ArgumentOutOfRangeException(nameof(chamber), chamber, "Not a chamber.");

    /// <summary>
    /// How long after its settlement <paramref name="round"/> may be spoken of: the live chamber's shot, and a popped round's own run after it —
    /// the pop is shown by the jackpot's animation, not by the fall.
    /// </summary>
    internal static TimeSpan Turning(RussianRouletteRoundRecord round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Reveal is not { } reveal
            ? BulletAt(Entries.FirstChamber + Entries.Chambers - 1) + JackpotRun
            : BulletAt(reveal.Outcome.Chamber) + (reveal.Source == ResultSource.Jackpot ? JackpotRun : TimeSpan.Zero);
    }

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
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, RussianRouletteBotOptions.DefaultChatPerMinute) * Pace(round, tableNow);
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

    /// <summary>The table's moment against its mean: quiet while the gun is going round, loud the moment the gunman falls; about 1 over a round.</summary>
    private static double Pace(RussianRouletteRoundRecord round, DateTimeOffset now) => PhaseOf(round, now) switch
    {
        Phase.Loading or Phase.Turning => 0.6,
        Phase.Shown => 2.5,
        _ => 0.9,
    };

    private static Phase PhaseOf(RussianRouletteRoundRecord round, DateTimeOffset now) => round switch
    {
        { Status: RussianRouletteRoundStatus.Open } => Phase.Betting,
        { Status: RussianRouletteRoundStatus.Closed } => Phase.Loading,
        { Status: RussianRouletteRoundStatus.Settled, SettledAt: { } paid } => now < paid + Turning(round) ? Phase.Turning : Phase.Shown,
        _ => Phase.Other,
    };

    private bool Speak(RussianRouletteRoundRecord round, RussianRouletteDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var talkers = drawn.Guests.Where(guest => RussianRouletteVoice.Talks(guest.PlayerId) && !SpokeLately(guest.PlayerId, now)).ToList();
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

    private bool Reply(RussianRouletteRoundRecord round, RussianRouletteDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var (talk, notBy, _) = _reply!.Value;
        _reply = null;
        var elapsed = RussianRouletteVirtualTable.Elapsed(round, tableNow);
        for (var draw = 0; draw < Draws; draw++)
        {
            var guest = drawn.Guests[_random.Next(drawn.Guests.Count)];
            if (guest.PlayerId == notBy)
            {
                continue;
            }

            // The gate it is on, to one that asked — while bets are taken: an answer that comes after them helps nobody.
            var topic = new RussianRouletteTopic(talk);
            if (talk == RussianRouletteTalk.Answer)
            {
                var down = drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).ToList();
                if (round.Status != RussianRouletteRoundStatus.Open || down.Count == 0)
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
    private RussianRouletteTopic? TopicFor(
        long playerId, RussianRouletteRoundRecord round, RussianRouletteDrawnRound drawn, DateTimeOffset now)
    {
        var elapsed = RussianRouletteVirtualTable.Elapsed(round, now);
        var down = drawn.BetsOf(playerId).Where(bet => bet.At <= elapsed).ToList();
        var roll = _random.Next(100);
        switch (PhaseOf(round, now))
        {
            case Phase.Betting when roll < 58:
                // Its last chips, while they are fresh.
                return down.Count == 0 || elapsed - down[^1].At > TimeSpan.FromSeconds(6) ? null
                    : down.Count > 1 && _random.Next(100) < 45
                        ? new RussianRouletteTopic(RussianRouletteTalk.CallTwo, down[^1].Gate, down[0].Gate)
                        : new RussianRouletteTopic(RussianRouletteTalk.Call, down[^1].Gate, Amount: down[^1].Amount);
            case Phase.Betting when roll < 74:
                return OfTheRoad(narrator.Road, _random);
            case Phase.Betting when roll < 81:
                return down.Count == 0 ? new RussianRouletteTopic(RussianRouletteTalk.Ask) : null;

            case Phase.Loading or Phase.Turning when roll < 82:
                return down.Count == 0 ? null : new RussianRouletteTopic(RussianRouletteTalk.Fire, down.MaxBy(bet => bet.Amount).Gate);

            case Phase.Shown when roll < 92 && round.Reveal is { } reveal:
                if (reveal.Source != ResultSource.Jackpot)
                {
                    return OfTheResult(playerId, down, drawn, reveal.Outcome, _random);
                }

                // A pop is on the chamber gate the admin asked for — the round's live chamber —, and on that one alone: the gunman left
                // standing came too, but shares nothing (docs/THIET-KE-HU.md §5).
                var popped = reveal.Outcome.Chamber;
                return new RussianRouletteTopic(
                    down.Any(bet => bet.Gate == popped) ? RussianRouletteTalk.PoppedMine : RussianRouletteTalk.PoppedElsewhere, popped);
        }

        return roll >= 97 || !_jackpotOn || narrator.Pool is not { } pool || _random.Next(100) >= 35
            ? new RussianRouletteTopic(RussianRouletteTalk.Idle)
            : new RussianRouletteTopic(RussianRouletteTalk.Pool, Amount: pool);
    }

    /// <summary>How the round went for a guest: as the game pays its gates (<see cref="RoundRules.ReturnOf"/>).</summary>
    internal static RussianRouletteTopic? OfTheResult(
        long playerId, IReadOnlyList<RussianRouletteGuestBet> bets, RussianRouletteDrawnRound drawn, Outcome outcome, Random random)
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
        var won = bets.Where(bet => outcome.Wins(bet.Gate)).ToList();
        if (won.Count == 0)
        {
            // A gate that came, of those it was not on: the gunman left standing and the live chamber — there is always one.
            int[] came = [outcome.Winner, outcome.Chamber];
            return new RussianRouletteTopic(
                RussianRouletteTalk.Lost, bets.MaxBy(bet => bet.Amount).Gate, came[random.Next(came.Length)], Amount: staked);
        }

        var best = won.MaxBy(bet => Paytable.PercentOf(bet.Gate) * bet.Amount);
        return net <= 0 ? new RussianRouletteTopic(RussianRouletteTalk.WonLittle, best.Gate)
            : Paytable.PercentOf(best.Gate) >= Paytable.ChamberPercent || net >= 4 * staked
                ? new RussianRouletteTopic(RussianRouletteTalk.WonBig, best.Gate, Amount: net)
                : new RussianRouletteTopic(RussianRouletteTalk.Won, best.Gate, Amount: net);
    }

    /// <summary>
    /// What the settled rounds shown so far say (oldest first): a gate that came in each of the last three, or one missing for as many rounds as
    /// its own <see cref="ColdAfter"/> and more. Null when they say neither.
    /// </summary>
    internal static RussianRouletteTopic? OfTheRoad(IReadOnlyList<RussianRoulettePast> road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var topics = new List<RussianRouletteTopic>();
        foreach (var gate in Entries.All)
        {
            var missing = 0;
            while (missing < road.Count && !Came(road[^(missing + 1)], gate))
            {
                missing++;
            }

            // A road all without it is shorter than its absence: its number would not be true.
            if (missing >= ColdAfter[Entries.IndexOf(gate)] && missing < road.Count)
            {
                topics.Add(new RussianRouletteTopic(RussianRouletteTalk.Cold, gate, Count: missing));
            }
            else if (road.Count >= 3 && road.TakeLast(3).All(past => Came(past, gate)))
            {
                topics.Add(new RussianRouletteTopic(RussianRouletteTalk.Hot, gate));
            }
        }

        return topics.Count == 0 ? null : topics[random.Next(topics.Count)];

        static bool Came(RussianRoulettePast past, int gate) => gate == past.Winner || gate == past.Chamber;
    }

    /// <summary>The guest's line, when one comes that was not said lately; and, to a question or a win, somebody's answer some seconds on.</summary>
    private bool Say(RussianRouletteGuest guest, RussianRouletteTopic topic, DateTimeOffset now)
    {
        if (RussianRouletteChatComposer.Compose(topic, RussianRouletteVoice.Of(guest.PlayerId), calendar.LocalTimeOf(now).Hour, _random)
                is not { } line
            || _patterns.Contains(line.Pattern))
        {
            return false;
        }

        var key = RussianRouletteChatComposer.KeyOf(line.Text);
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
            RussianRouletteTalk.Ask when _random.Next(100) < 70 => RussianRouletteTalk.Answer,
            RussianRouletteTalk.WonBig or RussianRouletteTalk.PoppedMine when _random.Next(100) < 50 => RussianRouletteTalk.Cheer,
            _ => (RussianRouletteTalk?)null,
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

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Russian Roulette's virtual table: its chat skipped a look at the table")]
    private static partial void StepFailed(ILogger logger, Exception exception);

    /// <summary>The table's moment, as its players see it.</summary>
    private enum Phase
    {
        /// <summary>Bets are taken.</summary>
        Betting,

        /// <summary>They have stopped and the cylinder is about to be loaded.</summary>
        Loading,

        /// <summary>The coin is tossed and the shots are running; the gunman has not fallen yet.</summary>
        Turning,

        /// <summary>The gunman has fallen and the chips are paid.</summary>
        Shown,

        /// <summary>A round being refunded, or refunded.</summary>
        Other,
    }
}
