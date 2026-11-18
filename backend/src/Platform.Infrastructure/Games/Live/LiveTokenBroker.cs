using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Infrastructure.Games.Live.C5;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// Keeps the nine live games' video tickets fresh (docs/THIET-KE-LIVE.md §6.3, C3a.2). Each ticket plays only on the OPERATOR's own
/// player page, on its current web domain (V-B: Sunwin closes 4903 elsewhere, the C5 mint answers 400 for any other site), so with
/// each ticket the broker stores that page, absolute, as the client will load it:
/// <list type="bullet">
/// <item>Tài Xỉu 305 and Xóc Đĩa 306: auth-stream with the account's CURRENT access token (the one the relogin keeps in the seed,
/// <see cref="IAccessTokenSource"/>), with their pages with and without sound, for the provider the answer names;</item>
/// <item>the seven C5 tables (<see cref="C5GameOptions.All"/>): the unauthenticated mint, for the current web domain (its
/// <c>site</c>), with the table's page on it.</item>
/// </list>
/// Every <see cref="LiveOptions.VideoOptions.CheckEvery"/> it renews the tickets that are due: none stored, two thirds of the life it
/// had left when stored gone by, or stored for another page than the one the web domain gives now (the domain rotated). A ticket's
/// expiry is its JWT's own exp (<see cref="LiveVideoTickets.ExpiryOf"/>): the upstream may hand back a ticket it already gave, so
/// one renewed early may come back with the same short life, and is then renewed again sooner. A ticket for all viewers: one per
/// game, minting a new one leaves the ones already playing alone (C3a.1). ONE process runs it, the worker. Zero bandwidth on the
/// VPS: each call is a few hundred bytes; the player loads the video straight from the CDN. No money moves here: a failed mint is
/// logged (never the ticket) and tried again at the next pass, the old ticket kept until it expires. OFF unless
/// <see cref="LiveOptions.Enabled"/> and <see cref="LiveOptions.VideoOptions.Enabled"/>.
/// </summary>
public sealed partial class LiveTokenBroker(
    IOptions<LiveOptions> options,
    LiveTokenVault vault,
    SunwinAuthClient sunwin,
    C5VideoClient c5,
    LiveConfigResolver resolver,
    IAccessTokenSource tokens,
    TimeProvider time,
    ILogger<LiveTokenBroker> logger) : BackgroundService
{
    /// <summary>The Nanocosmos provider: every C5 ticket is one (C5VideoClient), as is Sunwin's unless its answer says JStream.</summary>
    public const string Nanocosmos = "Nanocosmos";

    /// <summary>
    /// How long, from its first pass, the broker waits for the operator's config to be read before it mints on the domain written in the
    /// code (live-core-5). A restart used to mint all nine tickets at once on <see cref="LiveConfig.Default"/>'s domain — every stored
    /// ticket looked "rotated" against it — and again a minute later on the real one, the video dead in between if that domain was. The
    /// config is read at startup and, if that read fails, again one interval later (3 minutes): five minutes covers both. Meanwhile the
    /// tickets stored before the restart keep playing until they expire.
    /// </summary>
    public static readonly TimeSpan FirstConfigWait = TimeSpan.FromMinutes(5);

    private readonly LiveOptions _options = options.Value;

    // When the first pass found the config not yet read (null: not yet, or it was read in time), and whether that was logged.
    private DateTimeOffset? _waitingSince;
    private bool _toldWaiting;
    private bool _toldNotRead;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled || !_options.Video.Enabled)
        {
            Log.Disabled(logger);
            return;
        }

        using var timer = new PeriodicTimer(_options.Video.CheckEvery, time);
        do
        {
            try
            {
                await KeepAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // A pass that could not read the vault: reported, made again at the next tick; the stored tickets live on.
                Log.KeepFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    /// <summary>
    /// One pass: every due ticket renewed and stored with its page. Returns how many were stored. Nothing at all while the operator's
    /// config has not been read yet, for up to <see cref="FirstConfigWait"/> from the first such pass; then on the code's own default.
    /// </summary>
    public async Task<int> KeepAsync(CancellationToken cancellationToken)
    {
        if (!resolver.HasResolved && !WaitedForConfig())
        {
            return 0;
        }

        var config = resolver.Current;
        var stored = (await vault.ReadVideoTokensAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(t => t.GameId);
        var kept = 0;
        var due = 0;

        foreach (var gameId in _options.Sunwin.VideoGameIds)
        {
            if (stored.TryGetValue(gameId, out var held)
                && !IsDue(held, config.SunwinPageOf(gameId, held.Provider, sound: true), time.GetUtcNow()))
            {
                continue;
            }

            due++;
            var accessToken = tokens.AccessToken;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                Log.NoAccessToken(logger, gameId);
                continue;
            }

            // One game's failure does not stop the others: its video keeps the ticket it had until it expires.
            try
            {
                var ticket = await sunwin.AuthStreamAsync(accessToken, gameId, _options.Sunwin.PlatformId, cancellationToken).ConfigureAwait(false);
                var page = config.SunwinPageOf(gameId, ticket.Provider, sound: true);
                if (page is null)
                {
                    Log.NoPage(logger, gameId);
                    continue;
                }

                if (await StoreAsync(
                        gameId, ticket.Provider, ticket.StreamName, ticket.Token, page,
                        config.SunwinPageOf(gameId, ticket.Provider, sound: false), cancellationToken).ConfigureAwait(false))
                {
                    kept++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.VideoFailed(logger, gameId, ex);
            }
        }

        foreach (var game in C5GameOptions.All)
        {
            var page = config.C5PageOf(game);
            if (stored.TryGetValue(game.GameId, out var held) && !IsDue(held, page, time.GetUtcNow()))
            {
                continue;
            }

            due++;
            try
            {
                var token = await c5.GetStreamTokenAsync(game.GroupId, game.StreamName, config.WebHost, cancellationToken).ConfigureAwait(false);
                if (await StoreAsync(game.GameId, Nanocosmos, game.StreamName, token, page, null, cancellationToken).ConfigureAwait(false))
                {
                    kept++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.VideoFailed(logger, game.GameId, ex);
            }
        }

        if (due > 0)
        {
            Log.Kept(logger, kept, due);
        }

        return kept;
    }

    /// <summary>The config not read yet: whether the broker has waited <see cref="FirstConfigWait"/> for it (each turn logged once).</summary>
    private bool WaitedForConfig()
    {
        var now = time.GetUtcNow();
        _waitingSince ??= now;
        if (now - _waitingSince.Value < FirstConfigWait)
        {
            if (!_toldWaiting)
            {
                _toldWaiting = true;
                Log.WaitingForConfig(logger, FirstConfigWait);
            }

            return false;
        }

        if (!_toldNotRead)
        {
            _toldNotRead = true;
            Log.ConfigNotRead(logger, FirstConfigWait, resolver.Current.WebOrigin);
        }

        return true;
    }

    /// <summary>
    /// When a stored ticket is renewed: two thirds of the life it had left when stored. The upstream may give back an old ticket, so
    /// a short life comes back renewed sooner — never later than its expiry.
    /// </summary>
    public static DateTimeOffset RenewAtOf(DateTimeOffset obtainedAt, DateTimeOffset expiresAt) =>
        obtainedAt + ((expiresAt - obtainedAt) * 2 / 3);

    /// <summary>Due: its renewal time has come, or it plays on another page than the one the current web domain gives (rotated).</summary>
    private static bool IsDue(LiveVideoToken held, string? page, DateTimeOffset now) =>
        now >= held.RenewAt || !string.Equals(held.PlayerPage, page, StringComparison.Ordinal);

    /// <summary>Stores a ticket just minted, with its expiry read from its JWT; one that has none, or is already spent, is not stored.</summary>
    private async Task<bool> StoreAsync(
        int gameId, string provider, string streamName, string token, string page, string? pageNoSound, CancellationToken cancellationToken)
    {
        var obtainedAt = time.GetUtcNow();
        var expiresAt = LiveVideoTickets.ExpiryOf(token);
        if (expiresAt is null)
        {
            Log.NoExpiry(logger, gameId);
            return false;
        }

        if (expiresAt <= obtainedAt)
        {
            Log.Spent(logger, gameId, obtainedAt - expiresAt.Value);
            return false;
        }

        await vault.WriteVideoTokenAsync(
            new LiveVideoToken(
                gameId, provider, streamName, token, obtainedAt, RenewAtOf(obtainedAt, expiresAt.Value), expiresAt.Value, page, pageNoSound),
            cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Live video broker: disabled (Live:Enabled and Live:Video:Enabled are not both true); no ticket is kept")]
        public static partial void Disabled(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: the seed has no access token yet; no ticket for game {GameId} this pass")]
        public static partial void NoAccessToken(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live video broker: renewed {Kept} of {Due} due video ticket(s)")]
        public static partial void Kept(ILogger logger, int kept, int due);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: could not renew game {GameId}'s video ticket; keeping the old one until it expires")]
        public static partial void VideoFailed(ILogger logger, int gameId, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: game {GameId} has no player page; its ticket is not stored")]
        public static partial void NoPage(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: game {GameId}'s ticket carries no readable exp; not stored")]
        public static partial void NoExpiry(ILogger logger, int gameId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: game {GameId}'s ticket came back already expired ({Ago} ago); not stored")]
        public static partial void Spent(ILogger logger, int gameId, TimeSpan ago);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: a pass failed; trying again at the next tick")]
        public static partial void KeepFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Information, Message = "Live video broker: waiting up to {Wait} for the operator's config before minting; the stored tickets play meanwhile")]
        public static partial void WaitingForConfig(ILogger logger, TimeSpan wait);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Live video broker: the operator's config was not read within {Wait}; minting on the default web domain {Origin} until it is")]
        public static partial void ConfigNotRead(ILogger logger, TimeSpan wait, string origin);
    }
}
