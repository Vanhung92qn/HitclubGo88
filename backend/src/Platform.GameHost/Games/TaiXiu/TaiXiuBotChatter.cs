using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// Makes the bots talk (P7a.3). It holds a ROOM-WIDE token bucket — <see cref="TaiXiuBotOptions.ChatPerMinute"/> lines a
/// minute, independent of how many bots there are, so 200 or 800 bots chat the same — and posts a composed line AS a bot
/// through the very <see cref="ITaiXiuChat"/> the narrator tells humans' lines by, so a bot line is persisted, broadcast and
/// fair-shared exactly like a player's. The director decides WHO says WHAT (correct to the bot); the chatter only gates the
/// rate and never lets a chat failure disturb the betting that called it.
/// </summary>
internal sealed partial class TaiXiuBotChatter(
    ITaiXiuChat chat, TaiXiuBotOptions options, TimeProvider time, ILogger<TaiXiuBotChatter> logger)
{
    private readonly object _gate = new();
    private double _tokens;
    private DateTimeOffset _filledAt;

    public bool Enabled => options.ChatEnabled;

    /// <summary>Posts a line of this bot about <paramref name="chatEvent"/> if the room budget allows; says whether it spoke.</summary>
    public async Task<bool> TrySayAsync(long playerId, TaiXiuChatEvent chatEvent, bool allowSlang, CancellationToken cancellationToken)
    {
        if (!options.ChatEnabled || !TakeToken())
        {
            return false;
        }

        var line = TaiXiuChatComposer.Compose(chatEvent, allowSlang, Random.Shared);
        try
        {
            await chat.PostAsync(playerId, line, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Chat is decoration: a line that could not be written must never disturb the betting that asked for it.
            Log.SayFailed(logger, ex, playerId);
            return false;
        }
    }

    // A token bucket: ChatPerMinute lines a minute, a burst of at most a few seconds' worth, refilled on the clock. Shared
    // by every caller (the per-round tasks), so it is taken under a lock.
    private bool TakeToken()
    {
        var perMinute = options.ChatPerMinute;
        if (perMinute <= 0)
        {
            return false;
        }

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
        [LoggerMessage(Level = LogLevel.Debug, Message = "Tài Xỉu bots: chat line of bot {PlayerId} could not be written")]
        public static partial void SayFailed(ILogger logger, Exception exception, long playerId);
    }
}
