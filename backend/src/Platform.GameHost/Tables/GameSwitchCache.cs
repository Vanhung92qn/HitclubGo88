using System.Collections.Concurrent;
using Platform.Infrastructure.Games;

namespace Platform.GameHost.Tables;

/// <summary>
/// The games' switches as this HOST last read them (<c>game.game_switch</c>, docs/THIET-KE-P6.md §5.16): what
/// <see cref="TableServices.GameIsOpen"/> answers from. A second or two old, and never what money is decided on — a hold
/// reads the switch again, in its own transaction.
/// </summary>
/// <remarks>
/// A game that was never read, or has no row, is CLOSED here — as a hold would find it. A read that fails changes nothing:
/// the last answer stands, and the next period reads again. The loop ends only with the host.
/// </remarks>
internal sealed class GameSwitchCache(IGameSwitches switches, IEnumerable<int> games, TimeProvider time, ILogger logger)
{
    /// <summary>How often the switches are read: an owner's idle clock is the only thing that waits for it.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    private readonly int[] _games = [.. games];
    private readonly ConcurrentDictionary<int, bool> _open = new();

    // The loop's own: reads of each game's switch that failed in a row.
    private readonly Dictionary<int, int> _failures = [];

    /// <summary>Any thread; never waits.</summary>
    public bool IsOpen(int gameId) => _open.GetValueOrDefault(gameId);

    /// <summary>
    /// Whether this game's switch has been read at least once (any thread; never waits). Before the first read a game is
    /// CLOSED to <see cref="IsOpen"/> — right for a hold, which must not serve a game it has not confirmed open, but wrong
    /// for a narrator that would then tell maintenance on a stale snapshot the moment a host starts. Such a caller gates on
    /// <c>Known(gameId) &amp;&amp; !IsOpen(gameId)</c>, so an unread game reads as open until the cache is warm.
    /// </summary>
    public bool Known(int gameId) => _open.ContainsKey(gameId);

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await ReadAsync(stop);
                await Task.Delay(Period, time, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>ONE read of every game's switch. The loop's body; tests take it by hand.</summary>
    internal async Task ReadAsync(CancellationToken stop)
    {
        foreach (var game in _games)
        {
            try
            {
                _open[game] = await switches.ReadAsync((short)game, stop) is { Open: true };
                _failures.Remove(game);
            }
            catch (Exception fault) when (fault is not OperationCanceledException || !stop.IsCancellationRequested)
            {
                // The database did not answer, or answered with an error: what the host knew stands. Said at the first,
                // second, fourth, eighth... failure in a row — a database that is away says it every two seconds.
                var failures = _failures[game] = _failures.GetValueOrDefault(game) + 1;
                if (int.IsPow2(failures))
                {
                    TableLog.SwitchNotRead(logger, game, failures, TableLog.Describe(fault));
                }
            }
        }
    }
}
