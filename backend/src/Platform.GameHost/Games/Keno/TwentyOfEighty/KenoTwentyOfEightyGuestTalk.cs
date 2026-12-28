using Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Games.Live.Chat;

namespace Platform.GameHost.Games.Keno.TwentyOfEighty;

/// <summary>
/// Who of Keno's guests says what, and when: a guest names the gate its ticket is on while bets are taken, says how it did once the balls
/// have fallen, another reads the total out, one sees a half run, and in between they talk of nothing — each a moment after what it speaks
/// of, as a person types. No guest twice within <see cref="GuestRests"/> but of its own ticket, no line twice within
/// <see cref="Remembered"/> however it is typed, and no more lines a minute than it is given. One caller at a time (the guests' loop).
/// </summary>
/// <remarks>
/// 🔴 A round's balls are in its row from its close on, three seconds before the settlement tells them (contract §3.4): nothing here reads
/// them before the round is SETTLED, nor speaks of them before <see cref="BallsFall"/> after that, when the page has shown them.
/// </remarks>
internal sealed class KenoTwentyOfEightyGuestTalk(Random random)
{
    /// <summary>How long a guest that spoke says nothing more, but of its own ticket.</summary>
    public static readonly TimeSpan GuestRests = TimeSpan.FromSeconds(45);

    /// <summary>How long a line is not said again.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(10);

    /// <summary>The page has shown the twenty balls this long after the settlement: it waits two seconds, then lets them run two (TKU:494).</summary>
    public static readonly TimeSpan BallsFall = TimeSpan.FromSeconds(5);

    // A line that is late by more than this is of something long gone.
    private static readonly TimeSpan TooLate = TimeSpan.FromSeconds(10);

    // The chances below are of a room of this many lines a minute, and move with it.
    private const double UsualPerMinute = 4;

    // Of the lines, the gates named and the idle words; what a result brings out is the rest.
    private const double CallShare = 0.35;
    private const double IdleShare = 0.25;

    // Once the balls have fallen: a guest with a ticket says how it did, one reads the total out, one sees a half run.
    private const double WonChance = 0.45;
    private const double LostChance = 0.2;
    private const double ResultChance = 0.5;
    private const double RunChance = 0.5;

    /// <summary>The least rounds a half has come in a row to be called a run.</summary>
    public const int LeastRun = 3;

    private const int RoundsKept = 12;

    private readonly Dictionary<string, DateTimeOffset> _said = new(StringComparer.Ordinal);
    private readonly Dictionary<long, DateTimeOffset> _spoke = [];
    private readonly List<Thought> _thoughts = [];

    // The outcomes settled since this host looked first, oldest first.
    private readonly List<TwentyOfEightyOutcome> _road = [];
    private bool _looked;
    private long? _settledId;
    private DateTimeOffset? _nextCall;
    private DateTimeOffset? _nextIdle;
    private DateTimeOffset? _filledAt;
    private double _tokens;

    /// <summary>These lines were said: none is said again for a while (what the room holds after a deploy).</summary>
    public void Remember(IEnumerable<LivestreamChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines.Where(line => !string.IsNullOrEmpty(line.Text)))
        {
            _said[ChatHand.KeyOf(line.Text!)] = line.At;
        }
    }

    /// <summary>
    /// One look at the table at <paramref name="now"/>: the lines to say now, no more than <paramref name="perMinute"/> allows.
    /// </summary>
    /// <param name="round">The table's newest round; null before its first.</param>
    /// <param name="tickets">The guests' tickets told so far of that round (<see cref="KenoTwentyOfEightyGuestBets.Told"/>).</param>
    public IReadOnlyList<(CrowdName Guest, string Line)> Look(
        KenoTwentyOfEightyRoundRecord? round, IReadOnlyList<KenoTwentyOfEightyGuestBet> tickets, IReadOnlyList<CrowdName> guests,
        double perMinute, bool lateNight, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(guests);
        Forget(now);
        if (round is { Status: KenoTwentyOfEightyRoundStatus.Settled, Balls: { } balls } && round.Id != _settledId)
        {
            _settledId = round.Id;
            Settled(TwentyOfEightyOutcome.Of(balls), tickets, guests, perMinute / UsualPerMinute, now);
        }

        _looked = true;
        if (Due(ref _nextCall, CallShare * perMinute, now) && round is { Status: KenoTwentyOfEightyRoundStatus.Open } open)
        {
            Call(open, tickets, now);
        }

        if (Due(ref _nextIdle, IdleShare * perMinute, now) && round is not null && Rested(guests) is { } idler)
        {
            Keep(new Thought(now, now + TooLate, idler, KenoTwentyOfEightyTopic.Idle, new KenoTwentyOfEightyTold()));
        }

        return Say(guests, perMinute, lateNight, now);
    }

    // A round is settled: its outcome joins the road, and those it concerns speak once the balls have fallen.
    private void Settled(
        TwentyOfEightyOutcome outcome, IReadOnlyList<KenoTwentyOfEightyGuestBet> tickets, IReadOnlyList<CrowdName> guests, double pace,
        DateTimeOffset now)
    {
        _road.Add(outcome);
        if (_road.Count > RoundsKept)
        {
            _road.RemoveAt(0);
        }

        if (!_looked)
        {
            // It was on the page before this host came: old news.
            return;
        }

        foreach (var ticket in tickets)
        {
            var won = outcome.Wins(ticket.Type);
            if (random.NextDouble() < (won ? WonChance : LostChance) * pace)
            {
                Later(ticket.Guest, won ? KenoTwentyOfEightyTopic.Won : KenoTwentyOfEightyTopic.Lost,
                    new KenoTwentyOfEightyTold(ticket.Type, ticket.Amount, outcome));
            }
        }

        if (random.NextDouble() < ResultChance * pace && Rested(guests) is { } reader)
        {
            Later(reader, KenoTwentyOfEightyTopic.Result, new KenoTwentyOfEightyTold(Outcome: outcome));
        }

        if (RunOf(_road) is { } run && random.NextDouble() < RunChance * pace && Rested(guests) is { } watcher)
        {
            Later(watcher, KenoTwentyOfEightyTopic.Run, new KenoTwentyOfEightyTold(run.Type, Count: run.Count));
        }

        void Later(CrowdName guest, KenoTwentyOfEightyTopic topic, KenoTwentyOfEightyTold told)
        {
            var due = now + BallsFall + Between(1, 12);
            Keep(new Thought(due, due + TooLate, guest, topic, told));
        }
    }

    /// <summary>
    /// The half that came in each of the newest rounds, the longest, and how many of them; null under <see cref="LeastRun"/> — and when the
    /// run fills all that this host has seen, for it may be longer than that.
    /// </summary>
    internal static (TwentyOfEightyBetType Type, int Count)? RunOf(IReadOnlyList<TwentyOfEightyOutcome> road)
    {
        ArgumentNullException.ThrowIfNull(road);
        if (road.Count == 0)
        {
            return null;
        }

        Func<TwentyOfEightyOutcome, TwentyOfEightyBetType>[] halves = [outcome => outcome.BigSmall, outcome => outcome.EvenOdd];
        var best = halves
            .Select(half => (Type: half(road[^1]), Count: road.Reverse().TakeWhile(outcome => half(outcome) == half(road[^1])).Count()))
            .MaxBy(run => run.Count);
        return best.Count >= LeastRun && best.Count < road.Count ? best : null;
    }

    // A guest names the gate of a ticket the board has just shown.
    private void Call(KenoTwentyOfEightyRoundRecord open, IReadOnlyList<KenoTwentyOfEightyGuestBet> tickets, DateTimeOffset now)
    {
        var due = now + Between(1, 3);
        var fresh = tickets.Where(ticket => now - ticket.At < TimeSpan.FromSeconds(10) && !_spoke.ContainsKey(ticket.Guest.PlayerId)).ToList();
        if (fresh.Count > 0 && due < open.ClosesAt)
        {
            var ticket = fresh[random.Next(fresh.Count)];
            Keep(new Thought(due, open.ClosesAt, ticket.Guest, KenoTwentyOfEightyTopic.Call, new KenoTwentyOfEightyTold(ticket.Type, ticket.Amount)));
        }
    }

    // The lines whose moment came, each worded now: in words nobody used of late.
    private List<(CrowdName, string)> Say(IReadOnlyList<CrowdName> guests, double perMinute, bool lateNight, DateTimeOffset now)
    {
        var burst = Math.Clamp(perMinute, 1, 3);
        _tokens = _filledAt is { } filledAt ? Math.Min(burst, _tokens + (Math.Max(0, (now - filledAt).TotalSeconds) * perMinute / 60)) : burst;
        _filledAt = now;
        var said = new List<(CrowdName, string)>();
        foreach (var thought in _thoughts.Where(thought => thought.Due <= now).OrderBy(thought => thought.Due).ToList())
        {
            _thoughts.Remove(thought);
            // A guest that left the room since is somewhere else by now.
            if (_tokens < 1 || now > thought.Until || guests.All(guest => guest.PlayerId != thought.Guest.PlayerId)
                || Worded(thought, lateNight, now) is not { } line)
            {
                continue;
            }

            _tokens--;
            said.Add((thought.Guest, line));
        }

        return said;
    }

    private string? Worded(Thought thought, bool lateNight, DateTimeOffset now)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (KenoTwentyOfEightyGuestLines.Say(thought.Topic, thought.Told, thought.Guest.PlayerId, lateNight, random) is { } line
                && _said.TryAdd(ChatHand.KeyOf(line), now))
            {
                return line;
            }
        }

        return null;
    }

    private void Keep(Thought thought)
    {
        _spoke[thought.Guest.PlayerId] = thought.Due;
        _thoughts.Add(thought);
    }

    private CrowdName? Rested(IReadOnlyList<CrowdName> guests)
    {
        for (var attempt = 0; attempt < 6 && guests.Count > 0; attempt++)
        {
            if (guests[random.Next(guests.Count)] is var guest && !_spoke.ContainsKey(guest.PlayerId))
            {
                return guest;
            }
        }

        return null;
    }

    // Whether something that comes perMinute times a minute, unevenly, comes now; when it comes next.
    private bool Due(ref DateTimeOffset? next, double perMinute, DateTimeOffset now)
    {
        var came = next is { } at && now >= at;
        if (came || next is null)
        {
            next = now + TimeSpan.FromMinutes((0.3 + (1.4 * random.NextDouble())) / Math.Max(perMinute, 0.05));
        }

        return came;
    }

    private void Forget(DateTimeOffset now)
    {
        Drop(_said, Remembered);
        Drop(_spoke, GuestRests);

        void Drop<TKey>(Dictionary<TKey, DateTimeOffset> kept, TimeSpan most)
            where TKey : notnull
        {
            foreach (var key in kept.Where(entry => now - entry.Value >= most).Select(entry => entry.Key).ToList())
            {
                kept.Remove(key);
            }
        }
    }

    private TimeSpan Between(int least, int most) => TimeSpan.FromSeconds(least + ((most - least) * random.NextDouble()));

    /// <summary>A line to say from <see cref="Due"/> until <see cref="Until"/>.</summary>
    private sealed record Thought(DateTimeOffset Due, DateTimeOffset Until, CrowdName Guest, KenoTwentyOfEightyTopic Topic, KenoTwentyOfEightyTold Told);
}
