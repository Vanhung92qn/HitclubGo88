using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Platform.Core.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// Password guessing per account (docs/HOP-DONG-DANG-NHAP.md): an account takes at most
/// <see cref="LoginPolicy.FailedSignInsAllowed"/> sign-in attempts that did not give its password within
/// <see cref="LoginPolicy.ThrottleWindow"/> of the first; past them it is refused, even with the right password, until that
/// window ends. Guessing across accounts is the HTTP rate limiter's job (per address).
/// <list type="bullet">
/// <item>An attempt is counted when it begins — before its password is verified — and forgotten when the password was
///   right: attempts sent together are counted together. Asked first and told only after the database and the hash, 120
///   guesses sent at once were all verified (review P4.6 round 4).</item>
/// <item>Only accounts are counted. A name no account has gives nothing to guess, and whether a name is taken is public
///   (the sign-up form asks it), so the store fills only as fast as real accounts are attempted.</item>
/// <item>Bounded: with <see cref="Capacity"/> accounts in their window, an attempt on one more is refused — a brake that
///   cannot count closes (CLAUDE.md rule 16). A full cache once dropped the new window and counted nothing (review P4.6
///   round 4).</item>
/// </list>
/// Kept in this process: one API process today; a second one would need a shared store.
/// </summary>
public sealed class SignInThrottle(TimeProvider time)
{
    /// <summary>
    /// Accounts in their window, at most — reached only by attempts on as many real accounts within one window, a password
    /// hash each. Measured there (review P4.6 round 5): some 60 MB held, 90 MB while the dictionary last grows; while full,
    /// the pass looking for ended windows holds the lock some 50 ms, once a second.
    /// </summary>
    public const int Capacity = 1_000_000;

    // While full, the windows that ended are looked for at most this often: each look is a pass over all of them.
    private static readonly TimeSpan PurgeWhenFullEvery = TimeSpan.FromSeconds(1);

    private readonly Lock _gate = new();

    // In place: an account's window is a value of the dictionary, with no object of its own.
    private readonly Dictionary<long, Window> _windows = [];
    private DateTimeOffset _purged;

    /// <summary>
    /// Counts an attempt to sign in to <paramref name="playerId"/>, before its password is verified. False — refused, its
    /// password not to be verified — when the account's window has had its attempts, or when no room is left to count it.
    /// </summary>
    public bool TryBegin(long playerId)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            ref var window = ref CollectionsMarshal.GetValueRefOrNullRef(_windows, playerId);
            if (Unsafe.IsNullRef(ref window))
            {
                if (!HasRoom(now))
                {
                    return false;
                }

                _windows.Add(playerId, new Window(now));
                return true;
            }

            if (window.HasEnded(now))
            {
                window = new Window(now);
                return true;
            }

            if (window.Attempts >= LoginPolicy.FailedSignInsAllowed)
            {
                return false;
            }

            window.Attempts++;
            return true;
        }
    }

    /// <summary>The password was right: the account's attempts are forgotten.</summary>
    public void Succeeded(long playerId)
    {
        lock (_gate)
        {
            _windows.Remove(playerId);
        }
    }

    /// <summary>
    /// Under the lock, for an account not counted yet: whether one more fits. The windows that ended are forgotten on the
    /// way — once a window's length, or once a second while the store is full.
    /// </summary>
    private bool HasRoom(DateTimeOffset now)
    {
        var full = _windows.Count >= Capacity;
        if (now - _purged >= (full ? PurgeWhenFullEvery : LoginPolicy.ThrottleWindow))
        {
            _purged = now;
            foreach (var (playerId, window) in _windows)
            {
                if (window.HasEnded(now))
                {
                    _windows.Remove(playerId);
                }
            }
        }

        return _windows.Count < Capacity;
    }

    /// <summary>An account's window: when its first attempt came, and how many have come since.</summary>
    private struct Window(DateTimeOffset start)
    {
        public readonly DateTimeOffset Start = start;

        public int Attempts = 1;

        public readonly bool HasEnded(DateTimeOffset now) => now - Start >= LoginPolicy.ThrottleWindow;
    }
}
