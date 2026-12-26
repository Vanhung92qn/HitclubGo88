namespace Platform.Api.Dialects.SimmsJson;

/// <summary>A ranking's row: a player or a racer of the virtual top, by its display name, and its amount.</summary>
internal readonly record struct RankedRow(long PlayerId, string DisplayName, long Amount);

/// <summary>
/// The rankings' real rows as read from the database, one read a board and period every <see cref="Keep"/> whoever asks: a popup opened by
/// many, or tapped again, reads its week once. Asks meanwhile wait for the read under way, which runs under its own deadline; one that fails
/// shows the last rows of the same period, and without any the ask fails.
/// </summary>
internal sealed class RankingReads(TimeProvider time)
{
    /// <summary>How long rows are shown before they are read again: a player that just won finds itself on the board within this.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromSeconds(10);

    /// <summary>What one read may take.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    /// <summary>Past this many boards the ones read longest ago go: past days are asked for once and never again.</summary>
    private const int MostBoards = 128;

    private readonly Lock _gate = new();
    private readonly Dictionary<(string Board, DateTimeOffset From), Entry> _entries = [];

    public async Task<IReadOnlyList<RankedRow>> ReadAsync(
        string board, DateTimeOffset from, Func<CancellationToken, Task<IReadOnlyList<RankedRow>>> read, CancellationToken cancellationToken)
    {
        Entry entry;
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (!_entries.TryGetValue((board, from), out entry!) || (entry.Rows.IsCompleted && now - entry.At >= Keep))
            {
                var last = entry is { Rows.IsCompletedSuccessfully: true } ? entry.Rows.Result : entry?.Last;
                entry = new Entry(now, Task.Run(() => RunAsync(read), CancellationToken.None), last);
                _entries[(board, from)] = entry;
                if (_entries.Count > MostBoards)
                {
                    _entries.Remove(_entries.MinBy(pair => pair.Value.At).Key);
                }
            }
        }

        try
        {
            return await entry.Rows.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception fault) when (entry.Last is not null && (fault is not OperationCanceledException || !cancellationToken.IsCancellationRequested))
        {
            return entry.Last;
        }
    }

    private static async Task<IReadOnlyList<RankedRow>> RunAsync(Func<CancellationToken, Task<IReadOnlyList<RankedRow>>> read)
    {
        using var deadline = new CancellationTokenSource(Budget);
        try
        {
            return await read(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"A ranking was not read within {Budget.TotalSeconds:0} s.");
        }
    }

    private sealed record Entry(DateTimeOffset At, Task<IReadOnlyList<RankedRow>> Rows, IReadOnlyList<RankedRow>? Last);
}
