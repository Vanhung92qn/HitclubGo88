using Platform.Core.Identity;
using Platform.Core.Ledger;

namespace Platform.Core.Cluster;

/// <summary>
/// Tells every process of the platform that something committed (docs/THIET-KE-P4.md §4.4): a login ended, a player was
/// locked. It makes receivers FAST, never CORRECT — an event can be lost (a full queue, a listener reconnecting), so every
/// receiver also reconciles on its own (the game host's sweep), and right away after <see cref="IClusterSubscriber.OnResyncedAsync"/>.
/// </summary>
public interface IClusterBus
{
    /// <summary>
    /// Called AFTER the change committed. Never blocks, never throws: when the queue is full the event is dropped (counted,
    /// logged once a while) — its receivers reconcile anyway.
    /// </summary>
    void Publish(ClusterEvent clusterEvent);

    /// <summary>
    /// Sends now and returns once the database took every event — or throws: for a caller that must know (an outbox
    /// consumer, which leaves its message pending to be retried). Order kept. A receiver may still miss an event (its
    /// listener reconnecting): it reconciles, as for <see cref="Publish"/>.
    /// </summary>
    Task PublishAsync(IReadOnlyList<ClusterEvent> events, CancellationToken cancellationToken);

    /// <summary>Events reach a handler one at a time, in the order they arrived; disposing the result stops them.</summary>
    IDisposable Subscribe(IClusterSubscriber handler);
}

public interface IClusterSubscriber
{
    Task OnEventAsync(ClusterEvent clusterEvent, CancellationToken cancellationToken);

    /// <summary>
    /// Events may have been lost — reconcile now: the listener (re)connected (what was sent meanwhile is gone), a payload
    /// could not be read, or payloads were dropped on arrival because the handlers fell behind.
    /// </summary>
    Task OnResyncedAsync(CancellationToken cancellationToken);
}

/// <summary>An event of the bus. Each kind has a wire name (<c>t</c>) that never changes once deployed.</summary>
public abstract record ClusterEvent;

/// <summary><c>login.ended</c>: these logins ended for this reason (a sign-in replacing them, a sign-out, a replayed token).</summary>
public sealed record LoginsEnded(IReadOnlyList<long> LoginIds, LoginEnd Reason) : ClusterEvent;

/// <summary><c>player.locked</c>: the player's logins all ended at once (P8's admin; tests until then).</summary>
public sealed record PlayerLocked(long PlayerId) : ClusterEvent;

/// <summary>
/// <c>player.restricted</c>: an admin set or lifted a restriction of this player other than a lock (a game ban, part B2 of
/// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.4): every host reads its restrictions again at once, and a socket of a game it is now banned
/// from closes. Lost, the host's two-second read finds it all the same.
/// </summary>
public sealed record PlayerRestricted(long PlayerId) : ClusterEvent;

/// <summary>
/// <c>player.balance</c>: a player's balances as the ledger held them after a transaction (the worker's outbox consumer,
/// docs/THIET-KE-P4.md §4.6). A receiver shows them only when newer than what it showed
/// (<see cref="PlayerBalances.IsNewerThan"/>): one arriving late, or twice, never moves a balance back.
/// </summary>
public sealed record PlayerBalancesChanged(PlayerBalances Balances) : ClusterEvent;

/// <summary><c>lobby.ticker</c>: the lobby's ticker lines (cmd 104 <c>bcm</c>) from now on (P8's admin; tests until then).</summary>
public sealed record LobbyTickerChanged(IReadOnlyList<string> Lines) : ClusterEvent;

/// <summary>
/// <c>player.inbox</c>: what a player's lobbies show on the bell and on the news tab (cmd 104 <c>ur</c>, <c>na</c>) as the
/// transaction that changed them saw them — a mail sent, read or deleted, the news read (docs/HOP-DONG-TAI-KHOAN-SANH.md
/// §3.4). Sent with <c>pg_notify</c> INSIDE that transaction: PostgreSQL delivers it at the commit, so it exists exactly when
/// the change does. <see cref="NewNews"/> false once the player has read the news: the client never turns its news mark off
/// on <c>na</c> 0, so a lobby that kept sending 1 would light it again at every push.
/// </summary>
public sealed record PlayerInboxChanged(long PlayerId, int UnreadMail, bool NewNews) : ClusterEvent;

/// <summary><c>lobby.news</c>: a news item was published — every lobby has news new to it (cmd 104 <c>na</c>). Sent as <see cref="PlayerInboxChanged"/> is.</summary>
public sealed record LobbyNewsPublished : ClusterEvent;
