using System.Globalization;
using Games.NumberGame;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.NumberGame;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>What a guest of Number Game is talking about.</summary>
internal enum NumberGameGuestTopic
{
    /// <summary>What it is about to play, while a window is open.</summary>
    Call,

    /// <summary>The ball that just came out.</summary>
    Ball,

    /// <summary>It had that ball.</summary>
    Won,

    /// <summary>It did not.</summary>
    Lost,

    /// <summary>Nothing in particular.</summary>
    Idle,
}

/// <summary>
/// Who of Number Game's guests says what, and when (the owner, 2026-12-26: "bot chat như người gõ thật"): a guest names what it is
/// about to play while a window is open, reads out the ball a moment after it comes, says it had it or missed it, and in between they
/// talk of nothing. Every line is a beat after what it speaks of, never the instant — a person types. No guest twice within
/// <see cref="GuestRests"/>, no line twice within <see cref="Remembered"/>, and no more lines a minute than the settings give.
/// <para>
/// A line is decoration: it is told to the pages on this host and kept by the core's chat (one room, game 609), never a bet and never
/// a row of the game. One caller at a time (the guests' loop).
/// </para>
/// </summary>
internal sealed class NumberGameGuestTalk(Random random)
{
    /// <summary>How long a guest that spoke says nothing more.</summary>
    public static readonly TimeSpan GuestRests = TimeSpan.FromSeconds(45);

    /// <summary>How long a line is not said again, however it is typed.</summary>
    public static readonly TimeSpan Remembered = TimeSpan.FromMinutes(10);

    /// <summary>A play is named this long before its window closes, at least.</summary>
    public static readonly TimeSpan CallsEnd = TimeSpan.FromSeconds(4);

    // A line later than this is of something long gone: it is dropped rather than said out of its moment.
    private static readonly TimeSpan TooLate = TimeSpan.FromSeconds(10);

    // The chances below are of a room of this many lines a minute, and move with it.
    private const double UsualPerMinute = 5;

    // Of the lines: plays named, idle words; what a ball brings out is the rest.
    private const double CallShare = 0.30;
    private const double IdleShare = 0.22;

    // A ball out: somebody reads it out, somebody says it had it, somebody says it missed.
    private const double ReadChance = 0.55;
    private const double WonChance = 0.35;
    private const double LostChance = 0.30;

    private static readonly string[] CallLines =
    [
        "vào {0} phát", "ôm {0} ván này", "{0} đi anh em", "theo {0} nhé", "lên {0} thôi", "{0} con này chắc ăn",
        "mình đánh {0}", "{0} nữa là đủ vốn", "ván này {0}", "cược {0} xem sao",
    ];

    private static readonly string[] BallLines =
    [
        "ra {0} rồi", "{0} à", "banh {0}", "lại {0}", "{0} đẹp đấy", "{0} {1}", "ra {0} {1} nhé", "{0} luôn",
    ];

    private static readonly string[] WonLines =
    [
        "ăn rồi", "ngon, trúng {0}", "{0} ăn đậm", "cuối cùng cũng ăn", "ăn {0} nhẹ", "trúng {0} rồi nhé", "ăn phát này đã",
    ];

    private static readonly string[] LostLines =
    [
        "trượt", "thua {0} tiếc thế", "hụt mất rồi", "lại trượt", "gần ăn", "{0} mà không ra", "thôi ván sau",
    ];

    private static readonly string[] IdleLines =
    [
        "bàn này cầu lạ ghê", "ai còn chơi không", "đợi ván sau vậy", "cầu này khó quá", "hôm nay xui thật",
        "bàn mini vui hơn", "chờ tí nào", "mạng lag quá", "vào muộn mất rồi", "ngồi xem đã",
    ];

    private readonly Dictionary<string, DateTimeOffset> _said = new(StringComparer.Ordinal);
    private readonly Dictionary<long, DateTimeOffset> _spoke = [];
    private readonly Dictionary<short, long> _seen = [];
    private readonly List<Thought> _thoughts = [];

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
    /// One look at the tables at <paramref name="now"/>: the lines to say now, no more than <paramref name="perMinute"/> allows.
    /// </summary>
    public IReadOnlyList<(CrowdName Guest, string Line)> Look(
        IReadOnlyList<NumberGameRoundState?> tables, IReadOnlyList<CrowdName> guests, double perMinute, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(guests);
        Forget(now);
        var pace = perMinute / UsualPerMinute;
        foreach (var state in tables)
        {
            if (state is not null)
            {
                Balls(state, guests, pace, now);
            }
        }

        if (Due(ref _nextCall, CallShare * perMinute, now))
        {
            Call(tables, guests, now);
        }

        if (Due(ref _nextIdle, IdleShare * perMinute, now) && Rested(guests, now) is { } idler)
        {
            Keep(new Thought(now, now + TooLate, idler, NumberGameGuestTopic.Idle, Ball: 0, Gate: string.Empty, Over: false, Odd: false));
        }

        return Say(perMinute, now);
    }

    // The balls a table has settled since this host last looked: read out, and had or missed.
    private void Balls(NumberGameRoundState state, IReadOnlyList<CrowdName> guests, double pace, DateTimeOffset now)
    {
        var table = state.Round.TableId;
        var settled = state.Segments
            .Where(segment => segment.Status == NumberGameSegmentStatus.Settled && segment.Ball is not null)
            .OrderBy(segment => segment.Segment)
            .ToList();
        if (settled.Count == 0)
        {
            return;
        }

        var newest = settled[^1];
        if (_seen.TryGetValue(table, out var last) && last == newest.Id)
        {
            return;
        }

        _seen[table] = newest.Id;
        if (last == 0)
        {
            // The first look at this table: what is on it was settled before this host came.
            return;
        }

        var ball = newest.Ball!.Value;
        var board = state.Round.Table.Board;
        var over = ball * 2 > board.Balls;
        var odd = ball % 2 == 1;
        if (random.NextDouble() < ReadChance * pace && Rested(guests, now) is { } reader)
        {
            Later(reader, NumberGameGuestTopic.Ball, ball, string.Empty);
        }

        if (random.NextDouble() < WonChance * pace && Rested(guests, now) is { } winner)
        {
            Later(winner, NumberGameGuestTopic.Won, ball, Won(ball, over, odd));
        }

        if (random.NextDouble() < LostChance * pace && Rested(guests, now) is { } loser)
        {
            Later(loser, NumberGameGuestTopic.Lost, ball, Lost(ball, over, odd, board));
        }

        void Later(CrowdName guest, NumberGameGuestTopic topic, int said, string gate)
        {
            var due = now + Between(2, 9);
            Keep(new Thought(due, due + TooLate, guest, topic, said, gate, over, odd));
        }
    }

    // A guest names what it is about to play, on a window with room left.
    private void Call(IReadOnlyList<NumberGameRoundState?> tables, IReadOnlyList<CrowdName> guests, DateTimeOffset now)
    {
        var due = now + Between(1, 3);
        var open = tables
            .Where(state => state?.Open is { } window && window.ClosesAt - due > CallsEnd)
            .Select(state => state!)
            .ToList();
        if (open.Count == 0 || Rested(guests, now) is not { } guest)
        {
            return;
        }

        var state = open[random.Next(open.Count)];
        var window = state.Open!;
        var board = state.Round.Table.Board;
        var pool = state.Pool;
        var gate = random.Next(3) switch
        {
            0 => random.Next(2) == 0 ? "Tài" : "Xỉu",
            1 => random.Next(2) == 0 ? "Chẵn" : "Lẻ",
            _ => Free(pool, board).ToString(CultureInfo.InvariantCulture),
        };
        Keep(new Thought(due, window.ClosesAt - CallsEnd, guest, NumberGameGuestTopic.Call, Ball: 0, gate, Over: false, Odd: false));
    }

    // The lines whose moment came, worded now, in words nobody used of late.
    private List<(CrowdName, string)> Say(double perMinute, DateTimeOffset now)
    {
        var said = new List<(CrowdName, string)>();
        var burst = (int)Math.Clamp(perMinute / 2, 1, 3);
        Fill(perMinute, now);
        _thoughts.RemoveAll(thought => thought.Until < now);
        for (var index = 0; index < _thoughts.Count && said.Count < burst; index++)
        {
            var thought = _thoughts[index];
            if (thought.Due > now || _tokens < 1 || !IsRested(thought.Guest.PlayerId, now))
            {
                continue;
            }

            if (Words(thought) is not { } words || _said.ContainsKey(ChatHand.KeyOf(words)))
            {
                continue;
            }

            _said[ChatHand.KeyOf(words)] = now;
            _spoke[thought.Guest.PlayerId] = now;
            _tokens -= 1;
            said.Add((thought.Guest, words));
            _thoughts.RemoveAt(index);
            index--;
        }

        return said;
    }

    private string? Words(Thought thought)
    {
        var pool = thought.Topic switch
        {
            NumberGameGuestTopic.Call => CallLines,
            NumberGameGuestTopic.Ball => BallLines,
            NumberGameGuestTopic.Won => WonLines,
            NumberGameGuestTopic.Lost => LostLines,
            _ => IdleLines,
        };
        var form = pool[random.Next(pool.Length)];
        var ball = thought.Ball.ToString(CultureInfo.InvariantCulture);
        var tail = thought.Over ? thought.Odd ? "tài lẻ" : "tài chẵn" : thought.Odd ? "xỉu lẻ" : "xỉu chẵn";
        var words = thought.Topic switch
        {
            NumberGameGuestTopic.Ball => string.Format(CultureInfo.InvariantCulture, form, ball, tail),
            NumberGameGuestTopic.Idle => form,
            _ => string.Format(CultureInfo.InvariantCulture, form, thought.Gate),
        };
        return string.IsNullOrWhiteSpace(words) ? null : words;
    }

    private void Keep(Thought thought)
    {
        // A room of guests cannot pile up more intentions than it can ever say.
        if (_thoughts.Count < 24)
        {
            _thoughts.Add(thought);
        }
    }

    private CrowdName? Rested(IReadOnlyList<CrowdName> guests, DateTimeOffset now)
    {
        if (guests.Count == 0)
        {
            return null;
        }

        for (var tries = 0; tries < 6; tries++)
        {
            var guest = guests[random.Next(guests.Count)];
            if (IsRested(guest.PlayerId, now) && _thoughts.TrueForAll(thought => thought.Guest.PlayerId != guest.PlayerId))
            {
                return guest;
            }
        }

        return null;
    }

    private bool IsRested(long playerId, DateTimeOffset now) =>
        !_spoke.TryGetValue(playerId, out var spoke) || now - spoke >= GuestRests || now < spoke;

    // A ball of the board the round has not drawn.
    private int Free(NumberGamePool pool, NumberGameBoard board)
    {
        for (var tries = 0; tries < 8; tries++)
        {
            var ball = random.Next(1, board.Balls + 1);
            if (!pool.Holds(ball))
            {
                return ball;
            }
        }

        return pool.RemainingBalls.First();
    }

    private TimeSpan Between(int least, int most) => TimeSpan.FromSeconds(least + (random.NextDouble() * (most - least)));

    private bool Due(ref DateTimeOffset? next, double perMinute, DateTimeOffset now)
    {
        if (perMinute <= 0)
        {
            next = null;
            return false;
        }

        if (next is not { } at || now < at - TimeSpan.FromMinutes(5))
        {
            next = now + Gap(perMinute);
            return false;
        }

        if (now < at)
        {
            return false;
        }

        next = now + Gap(perMinute);
        return true;
    }

    private TimeSpan Gap(double perMinute) =>
        TimeSpan.FromSeconds(-Math.Log(1 - random.NextDouble()) * 60 / perMinute);

    // The minute's lines, as a bucket that fills with time: a look that comes late does not say them all at once.
    private void Fill(double perMinute, DateTimeOffset now)
    {
        if (_filledAt is not { } filled || now < filled)
        {
            _filledAt = now;
            _tokens = 1;
            return;
        }

        _tokens = Math.Min(3, _tokens + ((now - filled).TotalMinutes * perMinute));
        _filledAt = now;
    }

    private void Forget(DateTimeOffset now)
    {
        foreach (var (key, at) in _said.Where(entry => now - entry.Value >= Remembered || now < entry.Value).ToList())
        {
            _said.Remove(key);
        }

        foreach (var (id, at) in _spoke.Where(entry => now - entry.Value >= GuestRests * 4 || now < entry.Value).ToList())
        {
            _spoke.Remove(id);
        }
    }

    private static string Won(int ball, bool over, bool odd) =>
        (ball % 3) switch { 0 => ball.ToString(CultureInfo.InvariantCulture), 1 => over ? "Tài" : "Xỉu", _ => odd ? "Lẻ" : "Chẵn" };

    private static string Lost(int ball, bool over, bool odd, NumberGameBoard board) =>
        (ball % 3) switch
        {
            0 => (ball % board.Balls) + 1 is var other and > 0 ? other.ToString(CultureInfo.InvariantCulture) : "1",
            1 => over ? "Xỉu" : "Tài",
            _ => odd ? "Chẵn" : "Lẻ",
        };

    private readonly record struct Thought(
        DateTimeOffset Due, DateTimeOffset Until, CrowdName Guest, NumberGameGuestTopic Topic, int Ball, string Gate, bool Over, bool Odd);
}
