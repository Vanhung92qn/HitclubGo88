using Microsoft.Extensions.Logging;

namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// The C5/TechPlay (StreamingTP) live provider (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3): Bầu Cua Live (323) today, more C5
/// tables as they are added to its game list. For each game it mints an agent token from the current Sunwin access token
/// (<see cref="C5AuthClient"/>) and streams it (<see cref="C5FeedClient"/>), reconnecting with a fresh token on a drop,
/// silence or age cap. Each game runs in its own loop, so one table never affects another, and the provider as a whole is
/// isolated from Sunwin by <see cref="LiveIngestionEngine"/>.
/// </summary>
public sealed partial class C5LiveProvider(
    IReadOnlyList<C5GameOptions> games, C5AuthClient auth, C5FeedClient feed, IAccessTokenSource tokens,
    TimeProvider time, ILogger<C5LiveProvider> logger) : ILiveStreamProvider
{
    private static readonly TimeSpan BackoffBase = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BackoffMax = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TokenWait = TimeSpan.FromSeconds(3);

    public string Name => "C5";

    public IReadOnlyList<int> GameIds { get; } = games.Select(g => g.GameId).ToList();

    public async Task RunAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(games.Select(game => RunGameAsync(game, cancellationToken))).ConfigureAwait(false);

    private async Task RunGameAsync(C5GameOptions game, CancellationToken cancellationToken)
    {
        var attempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var accessToken = tokens.AccessToken;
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
                var agentToken = await auth.GetAgentTokenAsync(game.GetTokenUrl, accessToken, cancellationToken).ConfigureAwait(false);
                await feed.ServeAsync(game, agentToken, cancellationToken).ConfigureAwait(false);
                attempts = 0; // served until a drop/silence/age: reconnect at once with a fresh token.
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                Log.GameFailed(logger, game.Name, game.GameId, ex);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            var delay = TimeSpan.FromMilliseconds(Math.Min(
                BackoffBase.TotalMilliseconds * Math.Pow(2, attempts), BackoffMax.TotalMilliseconds));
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "C5 provider {Provider} (game {GameId}): cycle failed; reconnecting with backoff")]
        public static partial void GameFailed(ILogger logger, string provider, int gameId, Exception exception);
    }
}
