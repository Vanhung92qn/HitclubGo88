using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Identity;

/// <summary>The players' bot, open: its token (never logged) and who it is.</summary>
public sealed class OpenTelegramBot(string token, long botId, string username)
{
    public string Token { get; } = token;

    public long BotId { get; } = botId;

    public string Username { get; } = username;

    public override string ToString() => $"@{Username}";
}

/// <summary>
/// Whether phone verification is open on this host, read from identity.telegram_bot at most every <see cref="Fresh"/> (the lead's
/// bound: 15 s). Open takes all four: the admin turned the bot on, there is a token, the worker found that version's token good, and this
/// host's key opens it (docs/THIET-KE-XAC-MINH-SDT.md §4.5). A new token or the switch off is seen within <see cref="Fresh"/>, and the
/// old token is not kept past it. A token the key cannot open is logged once per version (no key, or the key changed).
/// </summary>
public sealed partial class TelegramBotGate(TelegramBotStore bots, TelegramTokenSealer sealer, TimeProvider time, ILogger<TelegramBotGate> logger)
    : IDisposable
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _reading = new(1, 1);
    private (OpenTelegramBot? Bot, DateTimeOffset ReadAt)? _last;
    private int? _warnedVersion;

    /// <summary>The bot when open, else null (closed).</summary>
    public async Task<OpenTelegramBot?> OpenAsync(CancellationToken cancellationToken)
    {
        if (_last is { } last && time.GetUtcNow() - last.ReadAt < Fresh)
        {
            return last.Bot;
        }

        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (_last is { } again && now - again.ReadAt < Fresh)
            {
                return again.Bot;
            }

            var bot = Open(await bots.ReadAsync(cancellationToken).ConfigureAwait(false));
            _last = (bot, now);
            return bot;
        }
        finally
        {
            _reading.Release();
        }
    }

    public void Dispose() => _reading.Dispose();

    private OpenTelegramBot? Open(TelegramBotState state)
    {
        if (!state.IsOpen)
        {
            return null;
        }

        if (sealer.Open(state.SealedToken!) is not { } token)
        {
            if (_warnedVersion != state.Version)
            {
                Log.KeyCannotOpen(logger, state.Version);
                _warnedVersion = state.Version;
            }

            return null;
        }

        return new OpenTelegramBot(token, state.BotId!.Value, state.Username!);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The bot token of version {Version} does not open with this host's key: phone verification is closed here")]
        public static partial void KeyCannotOpen(ILogger logger, int version);
    }
}
