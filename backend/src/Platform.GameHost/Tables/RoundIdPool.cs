using System.Threading.Channels;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The round ids a host has drawn ahead of need (docs/THIET-KE-P6.md §5.6): an id is known BEFORE its hold — it is the
/// hold's idempotency key and its reference — and it comes from the database's sequence, never from a counter of the
/// process (a counter is back at 1 after a restart, and a new round's key would then be an old round's).
/// </summary>
/// <remarks>
/// A deal TAKES an id and never waits for one: a table that finds the pool empty tells its owner "busy" — the database is
/// away, and the hold would have failed anyway. Ids lost with a process, and the id of a hold that was refused, are gaps.
/// </remarks>
internal sealed class RoundIdPool(ITableMoney money, RetryJitter jitter, TimeProvider time, ILogger logger)
{
    /// <summary>Ids drawn at a time.</summary>
    public const int Block = 64;

    /// <summary>The loop draws the next block once fewer than this many are left.</summary>
    public const int LowWater = Block / 2;

    /// <summary>The pause before a draw the database did not answer is tried again.</summary>
    public static readonly TimeSpan RetryPause = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly Queue<RoundIdBlock> _blocks = new();
    private long _next;
    private int _leftInFirst;
    private int _left;

    // One signal waits at most: the pool fell below its low-water mark.
    private readonly Channel<bool> _low = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Ids left now.</summary>
    public int Left => Volatile.Read(ref _left);

    /// <summary>An id nobody else gets, or false when none is left. Any thread; never waits.</summary>
    public bool TryTake(out long roundId)
    {
        bool low;
        lock (_lock)
        {
            if (_leftInFirst == 0 && _blocks.TryDequeue(out var block))
            {
                _next = block.First;
                _leftInFirst = block.Count;
            }

            if (_leftInFirst == 0)
            {
                roundId = 0;
                low = true;
            }
            else
            {
                roundId = _next++;
                _leftInFirst--;
                low = --_left < LowWater;
            }
        }

        if (low)
        {
            _low.Writer.TryWrite(true);
        }

        return roundId != 0;
    }

    /// <summary>The pool's loop: draws a block whenever the pool is low, for as long as the host runs. Ends at <paramref name="stop"/>.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                while (Left < LowWater)
                {
                    if (await money.DrawRoundIdsAsync(Block, stop) is StoreAnswer<RoundIdBlock>.Done { Value: { Count: > 0 } block })
                    {
                        Add(block);
                    }
                    else
                    {
                        stop.ThrowIfCancellationRequested();
                        TableLog.RoundIdsNotDrawn(logger, Left);
                        await Task.Delay(jitter.Spread(RetryPause), time, stop);
                    }
                }

                await _low.Reader.WaitToReadAsync(stop);
                _low.Reader.TryRead(out _);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
        catch (Exception fault)
        {
            // Whatever ended the loop, the pool will not fill again: say so once, where an operator reads, and let the
            // fault go on to whoever supervises this loop (the host, step P6.6).
            TableLog.RoundIdsStopped(logger, TableLog.Describe(fault));
            throw;
        }
    }

    private void Add(RoundIdBlock block)
    {
        lock (_lock)
        {
            _blocks.Enqueue(block);
            _left += block.Count;
        }
    }
}
