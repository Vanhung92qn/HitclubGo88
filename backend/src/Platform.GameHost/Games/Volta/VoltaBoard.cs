using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta;

/// <summary>A Volta game this host serves (one registration per version): the board reads it.</summary>
internal sealed record VoltaBoardGame(short GameId);

/// <summary>
/// One read of a Volta game on this host: the display table's newest matches and the feed's row (player page, last frame, Volta S's jackpot),
/// read once a second; and the live money's table (our round, totals, players, the mirror's results) as the desk holds it NOW — taken at
/// each <see cref="VoltaBoard.ReadOf"/>, never kept, so what a page is told of the money is never a second behind the desk.
/// </summary>
internal sealed record VoltaBoardRead(IReadOnlyList<VoltaMatchRow> Matches, VoltaFeedRow? Feed, LiveTableView? View, DateTimeOffset ReadAt)
{
    public static VoltaBoardRead Empty { get; } = new([], null, null, DateTimeOffset.MinValue);
}

/// <summary>
/// What the Volta pages of this host are told, read ONCE a second for all of them (docs/THIET-KE-VOLTA.md §B.5.8): the display table
/// (<see cref="VoltaMatchStore"/>) and the live money's table (<see cref="ILiveBetDesk.TableOf"/>, read by the core every 500 ms). A read
/// that fails keeps the last one: the pages go on showing it, and the setting puts the game in maintenance once the feed's last frame is
/// three minutes old (<see cref="IsSilent"/>).
/// </summary>
internal sealed partial class VoltaBoard(
    IEnumerable<VoltaBoardGame> games, VoltaMatchStore matches, ILiveBetDesk desk, TimeProvider time, ILogger<VoltaBoard> logger)
    : BackgroundService
{
    /// <summary>How often the board reads.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(1);

    /// <summary>The display rows read each time: enough for the statistics' and history's matches.</summary>
    public const int Rows = 60;

    /// <summary>A feed without a game frame this long puts its game in maintenance (the setting answers 418).</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromMinutes(3);

    private readonly short[] _games = [.. games.Select(game => game.GameId).Distinct()];
    private readonly Dictionary<short, VoltaBoardRead> _reads = [];
    private readonly Lock _gate = new();
    private DateTimeOffset _failedLoggedAt = DateTimeOffset.MinValue;

    /// <summary>The game's last read of the display tables (empty before the first), with the desk's table as it is now.</summary>
    public VoltaBoardRead ReadOf(short gameId)
    {
        VoltaBoardRead read;
        lock (_gate)
        {
            read = _reads.GetValueOrDefault(gameId) ?? VoltaBoardRead.Empty;
        }

        return read with { View = desk.TableOf(gameId) };
    }

    /// <summary>Whether the game's feed is silent: no frame for <see cref="Silence"/>, or never one.</summary>
    public bool IsSilent(short gameId, DateTimeOffset now) => ReadOf(gameId).Feed is not { } feed || now - feed.LastFrameAt > Silence;

    /// <summary>One read of every game now (the loop's; a test's).</summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        foreach (var game in _games)
        {
            var rows = await matches.ReadNewestAsync(game, Rows, cancellationToken).ConfigureAwait(false);
            var feed = await matches.ReadFeedAsync(game, cancellationToken).ConfigureAwait(false);
            var read = new VoltaBoardRead(rows, feed, null, time.GetUtcNow());
            lock (_gate)
            {
                _reads[game] = read;
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReadAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                var now = time.GetUtcNow();
                if (now - _failedLoggedAt >= TimeSpan.FromMinutes(1))
                {
                    _failedLoggedAt = now;
                    Log.ReadFailed(logger, ex);
                }
            }

            try
            {
                await Task.Delay(Every, time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Volta board: a read failed; the pages keep the last one")]
        public static partial void ReadFailed(ILogger logger, Exception exception);
    }
}
