namespace Platform.GameHost.Tables;

/// <summary>What became of a message offered to the players' lane.</summary>
internal enum Delivery
{
    /// <summary>It waits for the table's loop.</summary>
    Taken = 1,

    /// <summary>The lane, or its sender's share of it, is full: the message is dropped, and its SENDER pays for it.</summary>
    Full = 2,

    /// <summary>The table is closed.</summary>
    Closed = 3,
}

/// <summary>
/// The two lanes of ONE table and their one reader (docs/THIET-KE-P6.md §5.2). The internal lane is read first, has no
/// bound and never refuses: a clock that came due, a binding that ended, the host retiring or stopping can never be shut
/// out by players' frames — the two kinds of message do not even share a type (<see cref="InternalMessage"/>,
/// <see cref="PlayerMessage"/>), so nothing can put a clock on the bounded lane by mistake.
/// </summary>
/// <remarks>
/// <para>The players' lane holds <see cref="PlayersCapacity"/> messages, and no more than <see cref="PlayerShare"/> of
/// one player. Why 256: a seat's honest traffic is capped before the lane by its player's budgets — moves 4 at once then
/// 2 a second, "ready" 3 then 1, a leave 3 then 1, a join 5 then 1 — some 19 frames at once and 5 a second; the loop
/// handles a message in microseconds, so the lane only fills while the table waits for its hold or its settlement, when
/// no move is valid anyway: at four seats that is ten seconds of everything every seat may send. Why a share: without it
/// one seat that floods (a budget that failed, a bug in the gateway) would fill the lane and the NEXT seat's move would be
/// the one dropped — a turn lost, and money with it, by somebody else's doing. With it the cost of a full lane falls on
/// the sender alone: its command is dropped and counted, its join is told "busy", its join back or its leave ends with
/// its socket closed (it reconnects). Nothing is ever dropped for the table.</para>
/// <para>Any thread posts; only the table's loop takes.</para>
/// </remarks>
internal sealed class TableMailbox
{
    public const int PlayersCapacity = 256;

    public const int PlayerShare = 32;

    private readonly Lock _lock = new();
    private readonly Queue<InternalMessage> _internal = new();
    private readonly Queue<PlayerMessage> _players = new();
    private readonly Dictionary<long, int> _shares = [];
    private TaskCompletionSource? _mail;
    private bool _closed;
    private long _taken;

    /// <summary>Messages the loop has taken so far.</summary>
    public long Taken => Interlocked.Read(ref _taken);

    /// <summary>Messages waiting now, both lanes.</summary>
    public int Depth
    {
        get
        {
            lock (_lock)
            {
                return _internal.Count + _players.Count;
            }
        }
    }

    /// <summary>The internal lane. Never refused while the table lives; false once it is closed.</summary>
    public bool Post(InternalMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        TaskCompletionSource? mail;
        lock (_lock)
        {
            if (_closed)
            {
                return false;
            }

            _internal.Enqueue(message);
            mail = _mail;
            _mail = null;
        }

        mail?.TrySetResult();
        return true;
    }

    /// <summary>The players' lane.</summary>
    public Delivery TryPost(PlayerMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        TaskCompletionSource? mail;
        lock (_lock)
        {
            if (_closed)
            {
                return Delivery.Closed;
            }

            var share = _shares.GetValueOrDefault(message.PlayerId);
            if (_players.Count >= PlayersCapacity || share >= PlayerShare)
            {
                return Delivery.Full;
            }

            _shares[message.PlayerId] = share + 1;
            _players.Enqueue(message);
            mail = _mail;
            _mail = null;
        }

        mail?.TrySetResult();
        return Delivery.Taken;
    }

    /// <summary>The loop: the next message — everything of the internal lane before anything of the players'.</summary>
    public bool TryTake(out TableMessage message)
    {
        lock (_lock)
        {
            if (_internal.TryDequeue(out var first))
            {
                _taken++;
                message = first;
                return true;
            }

            if (_players.TryDequeue(out var next))
            {
                var share = _shares[next.PlayerId] - 1;
                if (share == 0)
                {
                    _shares.Remove(next.PlayerId);
                }
                else
                {
                    _shares[next.PlayerId] = share;
                }

                _taken++;
                message = next;
                return true;
            }
        }

        message = null!;
        return false;
    }

    /// <summary>The loop: until a message waits, or the mailbox is closed.</summary>
    public Task WaitAsync(CancellationToken stop)
    {
        lock (_lock)
        {
            if (_closed || _internal.Count + _players.Count > 0)
            {
                return Task.CompletedTask;
            }

            _mail ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _mail.Task.WaitAsync(stop);
        }
    }

    /// <summary>The table is closed: nothing more is taken in. What waits already is still read, and answered.</summary>
    public void Close()
    {
        TaskCompletionSource? mail;
        lock (_lock)
        {
            _closed = true;
            mail = _mail;
            _mail = null;
        }

        mail?.TrySetResult();
    }
}
