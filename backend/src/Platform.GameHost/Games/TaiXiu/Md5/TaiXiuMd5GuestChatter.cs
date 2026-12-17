using Games.TaiXiu;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// The guests of Tài Xỉu MD5's virtual table chat in its room (Phiếu B M2, 2026-12-17; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §13), as the crowd's
/// names chat in Tài Xỉu 100's (<see cref="TaiXiuClassicCrowdChatter"/>): idle banter by a guest at the table now, at the face bots' cadence
/// (<see cref="TaiXiuClassicBotDirector.NextIdleChat"/>), and now and then a guest calls the side its chip just went down on
/// (<see cref="TaiXiuClassicBotDirector.CallChatChance"/>, once a guest a round) — correct to the table: the side the round shows it on. Under one
/// room budget, the game's bot settings' lines an hour (<see cref="LiveBotKnobs.LinesPerMinute"/>), on the host that drives the rounds only: one
/// room, one voice. A line is posted under the guest's player id like a person's (game.chat_message holds any player) through the game's own
/// chat, and told by its narrator: words only — no money moves. Chat never stops the game: a line that cannot be written is dropped.
/// </summary>
internal sealed partial class TaiXiuMd5GuestChatter(
    TaiXiuMd5Crowd crowd,
    TaiXiuMd5VirtualTable table,
    TaiXiuMd5BotOptions options,
    RoundDriver driver,
    TaiXiuRoundView view,
    TaiXiuNarrator narrator,
    ITaiXiuChat chat,
    TimeProvider time,
    ILogger<TaiXiuMd5GuestChatter> logger) : BackgroundService
{
    /// <summary>How often the chatter looks at the room: a chip's call comes within this of the chip.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private double _tokens;
    private DateTimeOffset _filledAt;

    // The loop only: when idle banter is due, and the round whose chips are being called — how far into its betting they were looked at, and the
    // guests that called already.
    private DateTimeOffset _nextIdle;
    private long _callsOf;
    private TimeSpan _calledUpTo;
    private readonly HashSet<long> _called = [];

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

    /// <summary>One look at the room at <paramref name="now"/>: the calls of the chips down since the last look, then the banter when due.</summary>
    internal async Task StepAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var knobs = crowd.Knobs;
        if (!LiveBotKnobs.Chats(knobs, options.Enabled, options.ChatEnabled) || driver.Lease is null
            || !LiveBotKnobs.Talks(knobs, () => narrator.Watching > 0) || view.Current is not { } round)
        {
            return;
        }

        var perMinute = LiveBotKnobs.LinesPerMinute(knobs, TaiXiuMd5BotOptions.DefaultChatPerMinute);
        if (round.Status == RoundStatus.Open && table.DrawnOf(round.Sid, round.OpensAt, round.ClosesAt) is { } drawn)
        {
            if (_callsOf != round.Sid)
            {
                _callsOf = round.Sid;
                _calledUpTo = TimeSpan.MinValue;
                _called.Clear();
            }

            var elapsed = view.Since(round.OpensAt);
            foreach (var bet in drawn.Plan.Bets)
            {
                if (bet.At <= _calledUpTo || bet.At > elapsed || !_called.Add(bet.PlayerId)
                    || Random.Shared.Next(100) >= TaiXiuClassicBotDirector.CallChatChance)
                {
                    continue;
                }

                await SayAsync(bet.PlayerId, bet.Side == Side.Tai ? TaiXiuChatEvent.CallTai : TaiXiuChatEvent.CallXiu, perMinute, cancellationToken)
                    .ConfigureAwait(false);
            }

            _calledUpTo = elapsed;
        }

        if (now < _nextIdle)
        {
            return;
        }

        _nextIdle = TaiXiuClassicBotDirector.NextIdleChat(now);
        var guests = crowd.GuestsAt(now);
        if (guests.Count > 0)
        {
            await SayAsync(guests[Random.Shared.Next(guests.Count)].PlayerId, TaiXiuChatEvent.Idle, perMinute, cancellationToken).ConfigureAwait(false);
        }
    }

    // A line of this guest about the event, the room budget permitting: a big name brags as a whale, any other as a regular.
    private async Task SayAsync(long playerId, TaiXiuChatEvent chatEvent, double perMinute, CancellationToken cancellationToken)
    {
        if (!TakeToken(perMinute))
        {
            return;
        }

        var slang = Random.Shared.Next(100) < BotPersonas.SlangChance(TaiXiuClassicCrowdChatter.PersonaOf(playerId));
        try
        {
            await chat.PostAsync(playerId, TaiXiuChatComposer.Compose(chatEvent, slang, Random.Shared), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.SayFailed(logger, ex, playerId);
        }
    }

    // A token bucket as the family's (TaiXiuBotChatter): so many lines a minute, a burst of at most a few seconds' worth, refilled on the clock.
    private bool TakeToken(double perMinute)
    {
        var burst = Math.Clamp(perMinute, 1, 5);
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (_filledAt == default)
            {
                _filledAt = now;
                _tokens = burst;
            }

            _tokens = Math.Min(burst, _tokens + ((now - _filledAt).TotalSeconds * perMinute / 60.0));
            _filledAt = now;
            if (_tokens >= 1.0)
            {
                _tokens -= 1.0;
                return true;
            }

            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Tài Xỉu MD5's virtual table: a chat line of guest {PlayerId} could not be written")]
        public static partial void SayFailed(ILogger logger, Exception exception, long playerId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Tài Xỉu MD5's virtual table: its chat skipped a look at the room")]
        public static partial void StepFailed(ILogger logger, Exception exception);
    }
}
