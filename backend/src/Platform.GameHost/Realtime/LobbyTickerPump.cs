using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The lobby ticker, built per host (News &amp; Mail lane, "Notify"; docs/HOP-DONG-TAI-KHOAN-SANH.md §3.5): at startup and every
/// <see cref="LobbyTickerOptions.Period"/>, the maintenance windows beginning within two hours or running (V561,
/// docs/THIET-KE-VONG-DOI-DU-LIEU.md §23) and then the admin's enabled lines are read (game.lobby_notify_line, V483), rendered with the
/// site's domain (<see cref="LobbyTickerLines"/>) and, when they differ from what the host shows, set on the <see cref="TickerBoard"/> and
/// pushed to every lobby (cmd 104). No lease, bus or second table: every host reads the same rows. A lobby that logs in meanwhile is sent
/// the current lines by its LogIn. The existing <c>lobby.ticker</c> bus path is left in place, unused.
/// </summary>
internal sealed partial class LobbyTickerPump(
    TickerBoard board,
    LobbyDirectory lobbies,
    LobbyTickerStore store,
    LobbyTickerOptions options,
    TimeProvider time,
    ILogger<LobbyTickerPump> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Domain is null)
        {
            Log.NoDomain(logger, LobbyTickerLines.DomainToken);
        }

        // At startup: build at once, so a lobby logging in right away has the lines.
        await TickAsync(stoppingToken).ConfigureAwait(false);

        using var timer = new PeriodicTimer(options.Period, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await TickAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    /// <summary>One read: the lines set and pushed when they changed — true then. Internal for the host-real test.</summary>
    internal async Task<bool> TickAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The schedule first: a window to come is what a player must not miss; the ten lines at the most keep it.
            var maintenance = await store.ReadMaintenanceLinesAsync(cancellationToken).ConfigureAwait(false);
            var admin = await store.ReadLinesAsync(cancellationToken).ConfigureAwait(false);
            var lines = LobbyTickerLines.Build([.. maintenance, .. admin], options.Domain);

            // Push only when the set changed (each change is a cmd 104 to every lobby).
            if (lines.SequenceEqual(board.Lines, StringComparer.Ordinal))
            {
                return false;
            }

            board.Set(lines);
            lobbies.TickerChanged();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Display, not a brake (CLAUDE.md rule 16 is for brakes): a read that failed keeps the current lines.
            Log.TickFailed(logger, ex);
            return false;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lobby ticker: the read failed; the lines stay as they are")]
        public static partial void TickFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Lobby ticker: Platform:PublicOrigin is not set; a line naming {Token} is not shown")]
        public static partial void NoDomain(ILogger logger, string token);
    }
}
