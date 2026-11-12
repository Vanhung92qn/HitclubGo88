using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta live provider (owner 2026-11-11): shows Volta "Bóng Đá Ảo MD5" on the dashboard as one more live tile. It mints
/// the Volta token from the monitor's Sunwin access token and streams the provider's PUSH WebSocket
/// (<see cref="VoltaFeedWebSocket"/>, <c>wss://novoga.sb21.net?token=…</c>) — the path the real client uses, one connection,
/// server-pushed, so it never trips the REST rate-limit that blocked the account when we polled. The feed writes the match
/// (teams + the 1–0 result, public game data) to the shared store and keeps the current match for the video broker.
///
/// It idles until the monitor is logged in (no access token → no Volta token). Reconnects with a fresh token on a drop,
/// silence or age cap. Runs isolated under <see cref="LiveIngestionEngine"/> — a failure here never touches another feed.
/// </summary>
public sealed partial class VoltaLiveProvider(
    VoltaLiveOptions options, VoltaFeedClient feed, VoltaFeedWebSocket socket, IAccessTokenSource tokens,
    TimeProvider time, ILogger<VoltaLiveProvider> logger) : ILiveStreamProvider
{
    private static readonly TimeSpan TokenWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);

    public string Name => "Volta";

    public IReadOnlyList<int> GameIds { get; } = [options.GameId];

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var attempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var access = tokens.AccessToken;
            if (string.IsNullOrWhiteSpace(access))
            {
                if (!await DelayAsync(TokenWait, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                continue;
            }

            try
            {
                // Fresh setting + token each connect: the connection lives ~15 min then reconnects on a new token (sb21 may
                // rotate its socket domain too, so follow it live).
                var setting = await feed.GetSettingAsync(options.SettingUrl, options.AgentId, cancellationToken).ConfigureAwait(false);
                var token = await feed.GetVoltaTokenAsync(options.GetTokenUrl, access, cancellationToken).ConfigureAwait(false);
                var videoJs = string.IsNullOrEmpty(setting.VideoJsBase) ? options.VideoJsFallback : setting.VideoJsBase;
                if (string.IsNullOrEmpty(setting.SocketUrl))
                {
                    throw new LiveUpstreamException("Volta setting: empty socket URL.");
                }

                await socket.ServeAsync(options.GameId, setting.SocketUrl, token, videoJs, cancellationToken).ConfigureAwait(false);
                attempts = 0; // served until a drop/silence/age: reconnect at once with a fresh token.
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.CycleFailed(logger, ex);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var delay = attempts == 0
                ? BackoffBase
                : TimeSpan.FromMilliseconds(Math.Min(BackoffBase.TotalMilliseconds * Math.Pow(2, attempts), BackoffMax.TotalMilliseconds));
            attempts++;
            if (!await DelayAsync(delay, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }
    }

    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, time, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta: connect cycle failed; reconnecting with backoff")]
        public static partial void CycleFailed(ILogger logger, Exception exception);
    }
}

/// <summary>What the Volta provider needs: the tile's game id, the Sunwin agent, and the provider endpoints (defaults verified
/// live 2026-11-11). sb21.net can rotate — override from the host if the family moves.</summary>
public sealed record VoltaLiveOptions
{
    /// <summary>The dashboard tile's game id (313 = the "Volta" sportsbook variant).</summary>
    public int GameId { get; init; } = 313;

    public int AgentId { get; init; } = 32;

    public string SettingUrl { get; init; } = "https://gali.sb21.net/volta/setting";

    public string GetTokenUrl { get; init; } = "https://sport.azhkthg1.com/?command=get-token";

    /// <summary>Used only if the setting's <c>urlVideoJS</c> is missing: the player-page base to wrap clips with.</summary>
    public string VideoJsFallback { get; init; } = "https://iuvtr.sb21.net";

    public static VoltaLiveOptions Default { get; } = new();
}
