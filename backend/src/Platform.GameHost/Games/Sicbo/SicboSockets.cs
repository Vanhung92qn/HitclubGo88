using Platform.Core.Cluster;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Sicbo;

/// <summary>
/// Every cc30 socket of this host, from its admission to its end, and what reaches them from outside:
/// <list type="bullet">
/// <item><b>The drain</b> (a participant of <see cref="SocketDrain"/>, after Sicbo's driver): from then on a socket admitted
///   is closed at once, and every open one is closed with 1012 at a moment drawn within <see cref="SocketDrain.Window"/> —
///   the clients reconnect spread out, to the other colour.</item>
/// <item><b>player.balance</b> from the bus: the table's balance of the player (<see cref="SicboRoom.Offer"/>), and each of
///   the player's sockets told <c>wallet-updated</c>.</item>
/// <item><b>login.ended</b>, <b>player.locked</b>: the sockets of those logins told to leave the game (<c>ep 0033</c>) and closed.
///   The bus is fast, never sure (docs/THIET-KE-P4.md §4.4): a socket that missed it keeps its table view, but every bet is
///   decided on the login's state in the ledger transaction (BetRefusal.SessionEnded).</item>
/// </list>
/// </summary>
internal sealed partial class SicboSockets(SicboRoom room, IClusterBus bus, TimeProvider time, ILogger<SicboSockets> logger)
    : IHostedService, IDrainParticipant, IClusterSubscriber
{
    private readonly Lock _lock = new();
    private readonly HashSet<SicboSession> _sessions = [];
    private bool _draining;
    private IDisposable? _subscription;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _sessions.Count;
            }
        }
    }

    /// <summary>A socket of this host until disposed; one that joins while the host drains is closed at once.</summary>
    public IDisposable Join(SicboSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        bool draining;
        lock (_lock)
        {
            _sessions.Add(session);
            draining = _draining;
        }

        if (draining)
        {
            session.Close(Closing.ServiceRestart);
        }

        return new Membership(this, session);
    }

    /// <summary>Subscribed HERE, before the host serves.</summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = bus.Subscribe(this);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        SicboSession[] sessions;
        lock (_lock)
        {
            _draining = true;
            sessions = [.. _sessions];
        }

        Log.Draining(logger, sessions.Length, SocketDrain.Window.TotalSeconds);
        await Task.WhenAll(sessions.Select(async session =>
        {
            // No money decision depends on it: System.Random is right here.
            await Task.Delay(SocketDrain.Window * Random.Shared.NextDouble(), time, cancellationToken);
            session.Close(Closing.ServiceRestart);
        }));
    }

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case PlayerBalancesChanged changed:
                Offer(changed.Balances);
                break;

            case LoginsEnded ended:
                var logins = ended.LoginIds.ToHashSet();
                foreach (var session in Of(s => logins.Contains(s.LoginId)))
                {
                    session.LoginEnded();
                }

                break;

            case PlayerLocked locked:
                foreach (var session in Of(s => s.PlayerId == locked.PlayerId))
                {
                    session.LoginEnded();
                }

                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: every balance at the table is read again at each round's end (<see cref="SicboNarrator"/>).</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>A player's balances, from the bus or read: the table's kept if newer, and each socket of the player told if newer for it.</summary>
    public void Offer(PlayerBalances balances)
    {
        room.Offer(balances);
        foreach (var session in Of(s => s.PlayerId == balances.PlayerId))
        {
            session.BalanceChanged(balances);
        }
    }

    private SicboSession[] Of(Func<SicboSession, bool> match)
    {
        lock (_lock)
        {
            return [.. _sessions.Where(match)];
        }
    }

    private void Leave(SicboSession session)
    {
        lock (_lock)
        {
            _sessions.Remove(session);
        }
    }

    private sealed class Membership(SicboSockets sockets, SicboSession session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                sockets.Leave(session);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Draining Sicbo: {Count} cc30 socket(s) closed with 1012 within {WindowSeconds} s")]
        public static partial void Draining(ILogger logger, int count, double windowSeconds);
    }
}
