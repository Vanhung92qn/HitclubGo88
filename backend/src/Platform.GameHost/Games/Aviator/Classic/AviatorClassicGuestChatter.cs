using Games.Aviator.Classic;
using Platform.Core.Time;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>
/// The guests of Classic's virtual table chat in its room (docs/cong/go88/HOP-DONG-AVIATOR.md §5.8): of the bet just put down, the rate they
/// left at, the bird they left too early, the one that fell with their bet, and of nothing at all — on the host that drives the rounds
/// only: one room, one voice. A line is posted under the guest's player id like a person's (game.chat_message holds any player) through the
/// game's own chat, and told by its narrator, whose snapshot shows a new zone the last ones: words only, no money moves. Chat never stops
/// the game: a line that cannot be written is dropped.
/// </summary>
internal sealed partial class AviatorClassicGuestChatter(
    AviatorClassicCrowd crowd,
    AviatorClassicVirtualTable table,
    AviatorClassicJackpot jackpot,
    AviatorClassicNarrator narrator,
    [FromKeyedServices(ClassicRules.GameId)] AviatorDriver driver,
    [FromKeyedServices(ClassicRules.GameId)] ITaiXiuChat chat,
    BusinessCalendar calendar,
    TimeProvider time,
    ILogger<AviatorClassicGuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the room.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    /// <summary>The lines a minute without bot settings (a test's configuration); the settings' row says otherwise (V990: 900 an hour).</summary>
    public const int DefaultPerMinute = 15;

    private readonly AviatorClassicGuestTalk _talk = new(Random.Shared);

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
                await StepAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                Log.StepFailed(logger, ex);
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

    private async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var knobs = crowd.Knobs;
        if (!LiveBotKnobs.Chats(knobs, crowd.Enabled, crowd.Enabled) || driver.Lease is null
            || !LiveBotKnobs.Talks(knobs, () => narrator.Watching > 0) || narrator.Seen is not { } seen)
        {
            return;
        }

        var room = new AviatorClassicRoom(
            seen,
            crowd.GuestsAt(now),
            bet => table.TargetOf(seen.Round.Id, bet.Id),
            jackpot.On,
            TimeZoneInfo.ConvertTime(now, calendar.TimeZone).Hour < 5);
        foreach (var (playerId, line) in _talk.Look(room, LiveBotKnobs.LinesPerMinute(knobs, DefaultPerMinute), now))
        {
            try
            {
                await chat.PostAsync(playerId, line, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.SayFailed(logger, ex, playerId);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Aviator Classic's virtual table: a chat line of guest {PlayerId} could not be written")]
        public static partial void SayFailed(ILogger logger, Exception exception, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Aviator Classic's virtual table: its chat skipped a look at the room")]
        public static partial void StepFailed(ILogger logger, Exception exception);
    }
}

/// <summary>The room as the guests see it at one look.</summary>
/// <param name="Seen">What the players have been told.</param>
/// <param name="Guests">The guests at the table now.</param>
/// <param name="TargetOf">The rate a guest's bet means to leave at; null when it is not known.</param>
/// <param name="Jackpot">Whether the game shows its jackpot.</param>
/// <param name="LateNight">Whether it is late where the players are.</param>
internal sealed record AviatorClassicRoom(
    AviatorClassicSeen Seen,
    IReadOnlyList<AviatorClassicGuest> Guests,
    Func<AviatorBetRow, int?> TargetOf,
    bool Jackpot,
    bool LateNight);

/// <summary>
/// Who of Classic's guests says what, and when: of what the players have been told alone (<see cref="AviatorClassicSeen"/>), a moment after
/// it as a person types, no guest twice within <see cref="GuestRests"/>, no line twice within <see cref="AviatorClassicChatMemory.Kept"/>,
/// and no more lines a minute than it is given. One caller at a time.
/// </summary>
internal sealed class AviatorClassicGuestTalk(Random random)
{
    /// <summary>How long a guest that spoke says nothing more.</summary>
    public static readonly TimeSpan GuestRests = TimeSpan.FromSeconds(40);

    /// <summary>The bird is worth a word from here on.</summary>
    public const int HighRate = 300;

    // A line that is late by more than this is of something long gone.
    private static readonly TimeSpan TooLate = TimeSpan.FromSeconds(5);

    // The chances below are of a look at this many lines a minute, and move with it.
    private const double UsualPerMinute = 15;
    private const double BetChance = 0.10;
    private const double OutChance = 0.12;
    private const double HighChance = 0.06;

    private readonly AviatorClassicChatMemory _memory = new();
    private readonly Dictionary<long, DateTimeOffset> _spoke = [];
    private readonly List<Thought> _thoughts = [];

    // What of the round was looked at: the guests' bets by id, those that left, its end.
    private readonly HashSet<long> _bets = [];
    private readonly HashSet<long> _left = [];
    private long _roundId;
    private bool _ended;

    private DateTimeOffset _nextIdle;
    private DateTimeOffset _filledAt;
    private double _tokens;

    /// <summary>One look at the room at <paramref name="now"/>: the lines to say now, none more than <paramref name="perMinute"/> allows.</summary>
    public IReadOnlyList<(long PlayerId, string Line)> Look(AviatorClassicRoom room, double perMinute, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (_filledAt == default)
        {
            // What the chat holds was said by somebody: not again at once after a deploy.
            foreach (var line in room.Seen.Chat)
            {
                _memory.Take(line.Body, line.WrittenAt);
            }

            _nextIdle = now;
        }

        foreach (var rested in _spoke.Where(spoke => now - spoke.Value >= GuestRests).Select(spoke => spoke.Key).ToList())
        {
            _spoke.Remove(rested);
        }

        Think(room, perMinute / UsualPerMinute, now);
        if (now >= _nextIdle)
        {
            _nextIdle = now + TimeSpan.FromSeconds(240 / perMinute * (0.5 + random.NextDouble()));
            if (room.Guests.Count > 0)
            {
                Keep(room.Guests[random.Next(room.Guests.Count)].PlayerId, AviatorClassicTalk.Idle, default, now, TimeSpan.Zero);
            }
        }

        var burst = Math.Clamp(perMinute, 1, 5);
        _tokens = _filledAt == default ? burst : Math.Min(burst, _tokens + ((now - _filledAt).TotalSeconds * perMinute / 60));
        _filledAt = now;
        var said = new List<(long, string)>();
        foreach (var thought in _thoughts.Where(thought => thought.Due <= now).OrderBy(thought => thought.Due).ToList())
        {
            _thoughts.Remove(thought);
            if (_tokens >= 1 && now - thought.Due <= TooLate && Worded(thought, room, now) is { } line)
            {
                _tokens--;
                said.Add((thought.PlayerId, line));
            }
        }

        return said;
    }

    // What happened since the last look, and who has a word about it.
    private void Think(AviatorClassicRoom room, double pace, DateTimeOffset now)
    {
        var (round, rate, bets, _) = room.Seen;
        if (round.Id != _roundId)
        {
            _roundId = round.Id;
            _bets.Clear();
            _left.Clear();
            _ended = false;
        }

        var guests = bets.Where(bet => bet.Id < 0).ToList();
        var placed = guests.Where(bet => _bets.Add(bet.Id)).ToList();
        var left = guests.Where(bet => bet.Status == AviatorBetStatus.CashedOut && _left.Add(bet.Id)).ToList();
        if (round.Status == AviatorRoundStatus.Open && placed.Count > 0 && random.NextDouble() < BetChance * pace)
        {
            var bet = Bigger(placed);
            Keep(bet.PlayerId, AviatorClassicTalk.Bet, new AviatorClassicTold(bet.Stake, Aim(room.TargetOf(bet) ?? 200)), now, Typing());
        }

        if (left.Count > 0 && random.NextDouble() < OutChance * pace)
        {
            var bet = Bigger(left);
            Keep(bet.PlayerId, AviatorClassicTalk.Out, new AviatorClassicTold(bet.Stake, bet.CashRate!.Value, bet.Won!.Value), now, Typing());
        }

        if (rate >= HighRate && _left.Count > 0 && random.NextDouble() < HighChance * pace)
        {
            var gone = guests.Where(bet => bet.Status == AviatorBetStatus.CashedOut).ToList();
            Keep(gone[random.Next(gone.Count)].PlayerId, AviatorClassicTalk.High, default, now, Typing());
        }

        if (round.Status == AviatorRoundStatus.Settled && !_ended)
        {
            _ended = true;
            End(room, guests, (int)Math.Round(pace * random.Next(1, 4)), now);
        }
    }

    // The bird is down: those it took with it, those that left it just in time — or, of a round that popped, its jackpot.
    private void End(AviatorClassicRoom room, List<AviatorBetRow> guests, int speakers, DateTimeOffset now)
    {
        var crash = room.Seen.Round.CrashRate!.Value;
        if (room.Jackpot && room.Seen.Round.Jackpot)
        {
            foreach (var bet in Some(guests, speakers + 2))
            {
                Keep(bet.PlayerId, AviatorClassicTalk.Popped, default, now, TimeSpan.FromSeconds(1) + Typing());
            }

            return;
        }

        var saved = guests.Where(bet => bet.Status == AviatorBetStatus.CashedOut && bet.CashRate * 115L >= crash * 100L).ToList();
        var savedSpeak = saved.Count > 0 && speakers > 1 && random.Next(2) == 0 ? 1 : 0;
        foreach (var bet in Some(saved, savedSpeak))
        {
            Keep(bet.PlayerId, AviatorClassicTalk.Saved, new AviatorClassicTold(bet.Stake, bet.CashRate!.Value, bet.Won!.Value), now, Typing());
        }

        foreach (var bet in Some([.. guests.Where(bet => bet.Status == AviatorBetStatus.Lost)], speakers - savedSpeak))
        {
            Keep(bet.PlayerId, AviatorClassicTalk.Lost, new AviatorClassicTold(bet.Stake, crash), now, Typing());
        }
    }

    // A thought of a guest that has rested, to be said when it is typed.
    private void Keep(long playerId, AviatorClassicTalk talk, AviatorClassicTold told, DateTimeOffset now, TimeSpan typing)
    {
        if (_spoke.TryAdd(playerId, now + typing))
        {
            _thoughts.Add(new Thought(now + typing, playerId, talk, told));
        }
    }

    // The thought in words nobody used of late; null when there are none, or when the bird it was of is no longer up.
    private string? Worded(Thought thought, AviatorClassicRoom room, DateTimeOffset now)
    {
        var told = thought.Told;
        if (thought.Talk == AviatorClassicTalk.High)
        {
            if (room.Seen.Rate is not { } rate)
            {
                return null;
            }

            told = told with { Rate = rate };
        }

        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (AviatorClassicChatLines.Say(thought.Talk, told, thought.PlayerId, room.Jackpot, room.LateNight, random) is { } line && _memory.Take(line, now))
            {
                return line;
            }
        }

        return null;
    }

    private TimeSpan Typing() => TimeSpan.FromMilliseconds(random.Next(1_000, 4_000));

    // Of two drawn, the one with more on it: more to say.
    private AviatorBetRow Bigger(List<AviatorBetRow> bets)
    {
        var (one, other) = (bets[random.Next(bets.Count)], bets[random.Next(bets.Count)]);
        return one.Stake >= other.Stake ? one : other;
    }

    private List<AviatorBetRow> Some(List<AviatorBetRow> bets, int count) =>
        [.. bets.OrderBy(_ => random.Next()).DistinctBy(bet => bet.PlayerId).Take(Math.Max(0, count))];

    /// <summary>A target as a person says it, up to the next round number: 1.37 is "1.4", 2.1 is "2.5", 11.8 is "12".</summary>
    internal static int Aim(int target)
    {
        var step = target switch { < 200 => 10, < 1_000 => 50, < 10_000 => 100, _ => 1_000 };
        return (target + step - 1) / step * step;
    }

    private sealed record Thought(DateTimeOffset Due, long PlayerId, AviatorClassicTalk Talk, AviatorClassicTold Told);
}
