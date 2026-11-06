namespace Platform.GameHost.Games.Cc30;

/// <summary>
/// The access tokens one cc30 socket answers to: the one it opened with, renewed while its login lives
/// (<c>IIdentityService.IssueAccessTokenAsync</c>), and the one before the newest while the client switches — no other. A
/// renewal at most once every <see cref="RenewEvery"/> (owner 2026-10-13, "Gia hạn như live"; server-b6's conditions).
/// The client never asks for one: its 300 s <c>exTkn</c> timer (game-network.ts:876-890) is defined but nothing starts it —
/// in the shipped code its name is only in the string table, its index only at its definition. So the host renews at the
/// join and at a glt (the session), and on its own every <see cref="RenewalPeriod"/> while the socket is at the table and
/// its player acted within <see cref="ActivityWindow"/> (<see cref="RenewWhileSeatedAsync"/>): at most six tokens an hour,
/// one more at a join or a glt. Thread-safe.
/// </summary>
internal sealed class Cc30Tokens(string token, TimeProvider time)
{
    /// <summary>The least time between two renewals of a socket's token.</summary>
    public static readonly TimeSpan RenewEvery = TimeSpan.FromMinutes(4);

    /// <summary>
    /// How often the host renews the token of a socket at the table on its own: the lobby's token lasts 15 minutes, so the
    /// client's always has five left — for its popups' calls and the URL it reconnects with.
    /// </summary>
    public static readonly TimeSpan RenewalPeriod = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The host renews on its own only while the socket's player acted this recently (server-b6, 2026-10-13): a seat left
    /// open is not kept alive. Past it, a popup's call is refused 401 — the client shows the popup empty
    /// (serviceRest.getWithHeader calls back with the answer, then with nothing) — and a reconnect is refused once the
    /// token ran out; acting again (a bet, a chat line) renews at the next period.
    /// </summary>
    public static readonly TimeSpan ActivityWindow = TimeSpan.FromMinutes(30);

    private readonly Lock _lock = new();
    private string _current = token;
    private string? _previous;
    private string? _pinned;
    private long _renewedAt;
    private long _actedAt;

    /// <summary>The newest token.</summary>
    public string Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>The newest token, or the one before it: what a request of this socket may name.</summary>
    public bool Accepts(string? token)
    {
        lock (_lock)
        {
            return token is not null && (token == _current || token == _previous || token == _pinned);
        }
    }

    /// <summary>A renewal may start: none started within <see cref="RenewEvery"/>. Once started it counts, issued or not.</summary>
    public bool TryStartRenewal()
    {
        lock (_lock)
        {
            if (_renewedAt != 0 && time.GetElapsedTime(_renewedAt) < RenewEvery)
            {
                return false;
            }

            _renewedAt = time.GetTimestamp();
            return true;
        }
    }

    /// <summary>The renewal issued <paramref name="renewed"/>: the newest from now on, the one it replaces still taken.</summary>
    public void Renewed(string renewed)
    {
        ArgumentException.ThrowIfNullOrEmpty(renewed);
        lock (_lock)
        {
            _previous = _current;
            _current = renewed;
        }
    }

    /// <summary>
    /// <paramref name="token"/> — one this socket answers to now — is answered for the socket's life (<see cref="Cc30Session.PinToken"/>):
    /// the first pinned stays. A token is pinned only on a request already checked against the socket's own.
    /// </summary>
    public void Pin(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        lock (_lock)
        {
            if (_pinned is null && (token == _current || token == _previous))
            {
                _pinned = token;
            }
        }
    }

    /// <summary>The player acted: a request of its client came in under its token — never a transport ping, never a push of ours.</summary>
    public void Acted()
    {
        lock (_lock)
        {
            _actedAt = time.GetTimestamp();
        }
    }

    /// <summary>
    /// Every <see cref="RenewalPeriod"/> until <paramref name="stop"/>: a renewal through <paramref name="renew"/> while
    /// <paramref name="seated"/> says the socket is at the table and its player acted within <see cref="ActivityWindow"/>.
    /// <paramref name="renew"/> handles its own failures, and says false once the login is gone: no renewal after that. Ends
    /// quietly when <paramref name="stop"/> is cancelled.
    /// </summary>
    public async Task RenewWhileSeatedAsync(Func<bool> seated, Func<CancellationToken, Task<bool>> renew, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(seated);
        ArgumentNullException.ThrowIfNull(renew);
        using var timer = new PeriodicTimer(RenewalPeriod, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                if (seated() && ActedWithinTheWindow() && !await renew(stop))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
    }

    private bool ActedWithinTheWindow()
    {
        lock (_lock)
        {
            return _actedAt != 0 && time.GetElapsedTime(_actedAt) <= ActivityWindow;
        }
    }
}
