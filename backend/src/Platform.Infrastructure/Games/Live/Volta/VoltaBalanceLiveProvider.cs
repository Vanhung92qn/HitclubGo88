using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.Volta;

/// <summary>
/// The Volta S live provider (owner 2026-11-16): shows Volta "S" (<c>volta_balance</c>, gid 325) on the dashboard as one more
/// live tile, beside the gid-313 Volta. It reuses the monitor's Sunwin access token to mint the SAME Volta token (same account,
/// agent 32, host), then — because this variant's setting is token-authenticated — reads its agent setting WITH that token to
/// find the home feed socket (<c>wss://novoba.sb21.net</c>), and streams it (<see cref="VoltaBalanceFeedWebSocket"/>). One push
/// connection, server-pushed, so it never trips the REST rate-limit. The feed writes the match (teams + the 1–0 result, public
/// game data) to the shared store and keeps the current match for the video broker.
///
/// It idles until the monitor is logged in (no access token → no Volta token). Reconnects with a fresh token on a drop,
/// silence or age cap. Runs isolated under <see cref="LiveIngestionEngine"/> — a failure here never touches another feed (not
/// even the gid-313 Volta it sits next to).
/// </summary>
public sealed partial class VoltaBalanceLiveProvider(
    VoltaBalanceLiveOptions options, VoltaFeedClient tokens, VoltaBalanceFeedClient feed, VoltaBalanceFeedWebSocket socket,
    IAccessTokenSource access, TimeProvider time, ILogger<VoltaBalanceLiveProvider> logger) : ILiveStreamProvider
{
    private static readonly TimeSpan TokenWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);

    public string Name => "Volta S";

    public IReadOnlyList<int> GameIds { get; } = [options.GameId];

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var attempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var accessToken = access.AccessToken;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                if (!await DelayAsync(TokenWait, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                continue;
            }

            try
            {
                // Fresh token + setting each connect: the connection lives ~15 min then reconnects on a new token (sb21 may
                // rotate its socket domain too, so follow it live). The token is minted first because this variant's setting
                // is token-authenticated (unlike gid 313's).
                var token = await tokens.GetVoltaTokenAsync(options.GetTokenUrl, accessToken, cancellationToken).ConfigureAwait(false);
                var socketUrl = await feed.GetHomeSocketAsync(options.SettingsUrl, token, cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrEmpty(socketUrl))
                {
                    throw new LiveUpstreamException("Volta-balance setting: empty socket URL.");
                }

                await socket.ServeAsync(options.GameId, socketUrl, token, options.VideoJsFallback, cancellationToken).ConfigureAwait(false);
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta S: connect cycle failed; reconnecting with backoff")]
        public static partial void CycleFailed(ILogger logger, Exception exception);
    }
}

/// <summary>What the Volta S provider needs: the tile's game id and the provider endpoints (verified live 2026-11-16). Shares
/// the token mint + video player base with gid 313; the setting URL is the token-authenticated <c>/agents/32/settings</c> on the
/// shared sb21 REST base. sb21.net can rotate — override from the host if the family moves.</summary>
public sealed record VoltaBalanceLiveOptions
{
    /// <summary>The dashboard tile's game id (325 = the "Volta S" / <c>volta_balance</c> variant).</summary>
    public int GameId { get; init; } = 325;

    public string SettingsUrl { get; init; } = "https://volui.sb21.net/volta-be-ui/agents/32/settings";

    public string GetTokenUrl { get; init; } = "https://sport.azhkthg1.com/?command=get-token";

    /// <summary>The player-page base to wrap the live clip with (shared sb21 family, same as gid 313's urlVideoJS).</summary>
    public string VideoJsFallback { get; init; } = "https://iuvtr.sb21.net";

    public static VoltaBalanceLiveOptions Default { get; } = new();
}
