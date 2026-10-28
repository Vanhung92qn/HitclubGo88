using Platform.Core.Cluster;

namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// What reaches the cc30 games and sockets from the bus:
/// <list type="bullet">
/// <item><b>player.balance</b>: every game's copy of the player's balance (<see cref="ICc30Game.Offer"/>), and each of the
///   player's sockets told <c>wallet-updated</c>.</item>
/// <item><b>login.ended</b>, <b>player.locked</b>: the sockets of those logins told to leave the game (<c>ep 0033</c>) and closed.
///   The bus is fast, never sure (docs/THIET-KE-P4.md §4.4): a socket that missed it keeps its table view, but every bet is
///   decided on the login's state in the ledger transaction (BetRefusal.SessionEnded).</item>
/// </list>
/// Apart from <see cref="Cc30Sockets"/>, which the games' narrators use: the games are this one's, never the registry's.
/// </summary>
internal sealed class Cc30Bus(Cc30Games games, Cc30Sockets sockets, IClusterBus bus) : IHostedService, IClusterSubscriber
{
    private IDisposable? _subscription;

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

    public Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken)
    {
        switch (clusterEvent)
        {
            case PlayerBalancesChanged changed:
                foreach (var game in games.All)
                {
                    game.Offer(changed.Balances);
                }

                sockets.Tell(changed.Balances);
                break;

            case LoginsEnded ended:
                sockets.EndLogins(ended.LoginIds.ToHashSet());
                break;

            case PlayerLocked locked:
                sockets.EndPlayer(locked.PlayerId);
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Nothing to read again: every balance at a table is read again at each round's end (the game's narrator).</summary>
    public Task OnResyncedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
