using Games.LongTu;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.LongTu;
using Platform.Protocol.LongTu;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// The guests of Long Tu's virtual table chat at it (contract §8.4; the owner, 2026-12-26: "chat như người gõ thật"), one line at a time
/// at uneven gaps — more of them once a round's cards are over —, at the pace the game's bot settings give an hour
/// (<see cref="LiveBotKnobs.LinesPerMinute"/>). What is said is true: a guest calls the side its chips are on and the quote it took, reads
/// the standing on the table (the cards face up are the players' own to see) and the road, says it won when it did and how much; one that
/// asks is sometimes answered, one that wins congratulated. About one guest in four ever talks, each in its own way of typing
/// (<see cref="LongTuVoice"/>), and neither a line nor its pattern comes back while the last <see cref="LinesKept"/> stand. Only on the
/// host that drives the rounds: one table, one voice. Told by the narrator as a player's line is: words only, no row, no money.
/// </summary>
/// <remarks>
/// 🔴 The fourth card of each side and the result are in the round's row from its close on (contract §7), two seconds before the
/// settlement, and go out with the 15006 at the settlement: nothing here speaks of them before the round is SETTLED and its reveal read,
/// and not before <see cref="CardsTurn"/> after that — the client is still turning them over.
/// </remarks>
internal sealed partial class LongTuGuestChatter(
    LongTuCrowd crowd,
    LongTuVirtualTable table,
    LongTuBotOptions options,
    LongTuDriver driver,
    LongTuRoundView view,
    LongTuNarrator narrator,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<LongTuGuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the table.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    /// <summary>The cards are over this long after the settlement: the client turns the last two and shows the hands (contract §4).</summary>
    public static readonly TimeSpan CardsTurn = TimeSpan.FromSeconds(3);

    /// <summary>How many of the last lines, and of their patterns, are not said again.</summary>
    public const int LinesKept = 60;

    /// <summary>The patterns kept back: fewer than the lines — some talks have ten patterns only.</summary>
    public const int PatternsKept = 24;

    /// <summary>One guest's lines are at least this far apart, but for an answer.</summary>
    public static readonly TimeSpan OneGuestEvery = TimeSpan.FromSeconds(50);

    private static readonly TimeSpan LeastGap = TimeSpan.FromMilliseconds(700);
    private const int Draws = 12;

    /// <summary>A card just turned over is worth talking about for this long.</summary>
    private static readonly TimeSpan CardIsFresh = TimeSpan.FromSeconds(5);

    /// <summary>A guest's own chips are worth calling for this long after they went down.</summary>
    private static readonly TimeSpan ChipsAreFresh = TimeSpan.FromSeconds(7);

    private readonly Random _random = new();
    private readonly Queue<string> _lines = new();
    private readonly Queue<string> _patterns = new();
    private readonly Dictionary<long, DateTimeOffset> _saidAt = [];

    // The loop only: when the next line is due, and the answer somebody's line is waiting for.
    private DateTimeOffset _nextAt;
    private (LongTuTalk Talk, long NotBy, DateTimeOffset At)? _reply;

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
            var perMinute = LiveBotKnobs.LinesPerMinute(knobs, LongTuBotOptions.DefaultChatPerMinute) * Pace(round, tableNow);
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

    /// <summary>The table's moment against its mean: quiet while the last cards turn, loud once the hands show; about 1 over a round.</summary>
    private static double Pace(LongTuRoundRecord round, DateTimeOffset now) => PhaseOf(round, now) switch
    {
        Phase.Turning => 0.6,
        Phase.Shown => 2,
        _ => 0.9,
    };

    private static Phase PhaseOf(LongTuRoundRecord round, DateTimeOffset now) => round switch
    {
        { Status: LongTuRoundStatus.Open } => Phase.Betting,
        { Status: LongTuRoundStatus.Closed } => Phase.Closed,
        { Status: LongTuRoundStatus.Settled, Reveal: not null, SettledAt: { } paid } =>
            now < paid + CardsTurn ? Phase.Turning : Phase.Shown,
        _ => Phase.Other,
    };

    private bool Speak(LongTuRoundRecord round, LongTuDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
    {
        var talkers = drawn.Guests.Where(guest => LongTuVoice.Talks(guest.PlayerId) && !SpokeLately(guest.PlayerId, now)).ToList();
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

    private bool Reply(LongTuRoundRecord round, LongTuDrawnRound drawn, DateTimeOffset tableNow, DateTimeOffset now)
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

            // The side it is on, to one that asked — while bets are taken: an answer that comes after them helps nobody.
            var topic = new LongTuTopic(talk);
            if (talk == LongTuTalk.Answer)
            {
                var down = drawn.BetsOf(guest.PlayerId).Where(bet => bet.At <= elapsed).ToList();
                if (round.Status != LongTuRoundStatus.Open || down.Count == 0)
                {
                    continue;
                }

                topic = topic with { Side = (int)CellIndex.At(down[^1].Cell).Side };
            }

            if (Say(guest, topic, now))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What this guest could say now: null when it has nothing true to say of what was drawn — another is asked.</summary>
    private LongTuTopic? TopicFor(long playerId, LongTuRoundRecord round, LongTuDrawnRound drawn, DateTimeOffset now)
    {
        var elapsed = Elapsed(round, now);
        var down = drawn.BetsOf(playerId).Where(bet => bet.At <= elapsed).ToList();
        var roll = _random.Next(100);
        switch (PhaseOf(round, now))
        {
            case Phase.Betting when roll < 46:
                // Its last chips, while they are fresh.
                return down.Count == 0 || elapsed - down[^1].At > ChipsAreFresh ? null : OfItsChips(down, round);
            case Phase.Betting when roll < 62:
                return OfTheTable(round, now);
            case Phase.Betting when roll < 76:
                return OfTheRoad(narrator.Road, _random);
            case Phase.Betting when roll < 83:
                return down.Count == 0 ? new LongTuTopic(LongTuTalk.Ask) : null;

            // Bets are over and the last card of each side is still face down: nothing of it is known here, and nothing is said of it.
            case Phase.Closed when roll < 70:
                return new LongTuTopic(LongTuTalk.LastCard, SideOf(down, round));

            case Phase.Turning when roll < 60:
                return new LongTuTopic(LongTuTalk.LastCard, SideOf(down, round));

            case Phase.Shown when roll < 92 && round.Reveal is { } reveal:
                return OfTheResult(playerId, down, drawn, round, reveal.Result);
        }

        return new LongTuTopic(LongTuTalk.Idle);
    }

    /// <summary>The chips it has just put down: the side, with the quote it took and what it staked.</summary>
    private LongTuTopic OfItsChips(IReadOnlyList<LongTuGuestBet> down, LongTuRoundRecord round)
    {
        var (turn, side) = CellIndex.At(down[^1].Cell);
        var sides = down.Select(bet => CellIndex.At(bet.Cell).Side).Distinct().Count();
        if (sides > 1 && _random.Next(100) < 40)
        {
            var other = side == BetSide.Blue ? BetSide.Red : BetSide.Blue;
            return new LongTuTopic(LongTuTalk.CallBoth, (int)side, (int)other);
        }

        var quote = round.Quotes[turn].Of(side);
        return quote >= 250 && _random.Next(100) < 45
            ? new LongTuTopic(LongTuTalk.Odds, (int)side, Odds: quote)
            : new LongTuTopic(LongTuTalk.Call, (int)side, Amount: down[^1].Amount, Odds: quote);
    }

    /// <summary>
    /// What the cards face up say (contract §6.1: every player sees them): which side is ahead and by how much, the two level, or the card
    /// about to be turned over. Null while nothing of the sort is worth saying.
    /// </summary>
    private LongTuTopic? OfTheTable(LongTuRoundRecord round, DateTimeOffset now)
    {
        if (round.TurnedBlue.Count == 0 || round.TurnedRed.Count == 0)
        {
            return null;
        }

        // Just after a card was turned over, the card itself; between the cards, the standing.
        var span = LongTuClock.Span(round);
        var since = now - round.OpensAt - (span * (LongTuClock.TurnedAt(round, now) - 1));
        if (since < CardIsFresh && round.Turned < RoundRules.Turns)
        {
            return new LongTuTopic(LongTuTalk.NextCard, (int)(_random.Next(2) == 0 ? BetSide.Blue : BetSide.Red));
        }

        var blue = Deck.ScoreOf(round.TurnedBlue);
        var red = Deck.ScoreOf(round.TurnedRed);
        return blue == red
            ? new LongTuTopic(LongTuTalk.Level)
            : new LongTuTopic(
                LongTuTalk.Lead,
                (int)(blue > red ? BetSide.Blue : BetSide.Red),
                (int)(blue > red ? BetSide.Red : BetSide.Blue),
                Math.Abs(blue - red));
    }

    /// <summary>How the round went for a guest: as the game pays its entries.</summary>
    internal static LongTuTopic? OfTheResult(
        long playerId, IReadOnlyList<LongTuGuestBet> bets, LongTuDrawnRound drawn, LongTuRoundRecord round, RoundOutcome result)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(round);
        ArgumentNullException.ThrowIfNull(bets);
        if (bets.Count == 0)
        {
            return result == RoundOutcome.Draw ? new LongTuTopic(LongTuTalk.Draw) : null;
        }

        var staked = bets.Sum(bet => bet.Amount);
        var net = drawn.ReturnOf(playerId, result) - staked;
        var biggest = bets.MaxBy(bet => bet.Amount);
        var (turn, side) = CellIndex.At(biggest.Cell);
        if (result == RoundOutcome.Draw)
        {
            return new LongTuTopic(LongTuTalk.Draw, (int)side, Amount: staked);
        }

        var won = (int)result == (int)side;
        return net <= 0
            ? new LongTuTopic(LongTuTalk.Lost, (int)side, (int)result, Amount: staked)
            : new LongTuTopic(
                net >= 3 * staked ? LongTuTalk.WonBig : LongTuTalk.Won,
                won ? (int)side : (int)result,
                Amount: net,
                Odds: round.Quotes[turn].Of(side));
    }

    /// <summary>
    /// What the paid rounds shown so far say (oldest first): a side that won each of the last three, or one that has not won for five and
    /// more. Null when they say neither.
    /// </summary>
    internal static LongTuTopic? OfTheRoad(IReadOnlyList<LongTuPast> road, Random random)
    {
        ArgumentNullException.ThrowIfNull(road);
        ArgumentNullException.ThrowIfNull(random);
        var topics = new List<LongTuTopic>();
        foreach (var side in new[] { BetSide.Blue, BetSide.Red })
        {
            var missing = 0;
            while (missing < road.Count && road[^(missing + 1)].Result != (int)side)
            {
                missing++;
            }

            // A road all without it is shorter than its absence: its number would not be true.
            if (missing >= 5 && missing < road.Count)
            {
                topics.Add(new LongTuTopic(LongTuTalk.Cold, (int)side, Count: missing));
            }
            else if (road.Count >= 3 && road.TakeLast(3).All(past => past.Result == (int)side))
            {
                topics.Add(new LongTuTopic(LongTuTalk.Hot, (int)side));
            }
        }

        return topics.Count == 0 ? null : topics[random.Next(topics.Count)];
    }

    /// <summary>The side a guest is waiting on: the one it staked most on, or one of the two when it sat the round out.</summary>
    private static int SideOf(List<LongTuGuestBet> down, LongTuRoundRecord round) =>
        down.Count > 0
            ? (int)CellIndex.At(down.MaxBy(bet => bet.Amount).Cell).Side
            : (int)(Deck.ScoreOf(round.TurnedBlue) >= Deck.ScoreOf(round.TurnedRed) ? BetSide.Blue : BetSide.Red);

    /// <summary>The guest's line, when one comes that was not said lately; and, to a question or a win, somebody's answer some seconds on.</summary>
    private bool Say(LongTuGuest guest, LongTuTopic topic, DateTimeOffset now)
    {
        if (LongTuChatComposer.Compose(topic, LongTuVoice.Of(guest.PlayerId), calendar.LocalTimeOf(now).Hour, _random) is not { } line
            || _patterns.Contains(line.Pattern))
        {
            return false;
        }

        var key = LongTuChatComposer.KeyOf(line.Text);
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
            LongTuTalk.Ask when _random.Next(100) < 70 => LongTuTalk.Answer,
            LongTuTalk.WonBig when _random.Next(100) < 50 => LongTuTalk.Cheer,
            _ => (LongTuTalk?)null,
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

    private static TimeSpan Elapsed(LongTuRoundRecord round, DateTimeOffset now) =>
        round.Status == LongTuRoundStatus.Open ? now - round.OpensAt : TimeSpan.MaxValue;

    private static void Keep(Queue<string> kept, string entry, int most)
    {
        kept.Enqueue(entry);
        while (kept.Count > most)
        {
            kept.Dequeue();
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Long Tu's virtual table: its chat skipped a look at the table")]
    private static partial void StepFailed(ILogger logger, Exception exception);

    /// <summary>The table's moment, as its players see it.</summary>
    private enum Phase
    {
        /// <summary>Bets are taken: a card a turn is face up.</summary>
        Betting,

        /// <summary>They have stopped; the last card of each side is still face down.</summary>
        Closed,

        /// <summary>The last cards are turning over.</summary>
        Turning,

        /// <summary>The hands show.</summary>
        Shown,

        /// <summary>A round being refunded, or refunded.</summary>
        Other,
    }
}
