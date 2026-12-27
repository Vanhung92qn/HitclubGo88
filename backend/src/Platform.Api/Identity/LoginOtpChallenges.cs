using System.Collections.Concurrent;
using System.Threading.RateLimiting;
using Platform.Core.Identity;

namespace Platform.Api.Identity;

/// <summary>
/// The accounts whose login owes an authenticator code (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.11), and the allowance of wrong codes a
/// player has.
/// <list type="bullet">
/// <item><b>Why it exists.</b> The client answers code 271 by asking for six digits and sending the WHOLE login again — the same username
/// and password ([H] + [G] T619/PopupDangNhap.ts:562-583 takes the branch, :721-730 re-sends). On that same reply it also throws its
/// captcha image away: 271 is not among the codes :516-523 spares, so it fetches a new one and CLEARS the answer the player typed. The
/// retry therefore carries an image nobody has answered, and no captcha check could ever pass it. A challenge opened here lets the retry
/// past that check, and nothing else does.</item>
/// <item><b>Keyed by the account, not by the image.</b> The image of the retry is a different one from the image of the attempt that was
/// challenged, so there is nothing of the first call to recognise but the name it signed in with. The password is proved again on the
/// retry, as on any login: the challenge decides only whether an image is demanded.</item>
/// <item><b>One image is still one password guess.</b> A challenge is opened only after a password is proved RIGHT, and closed again on
/// any refusal that is not "the code": a wrong password on a retry ends it, and the next attempt is back to answering an image. The
/// price of that, weighed and taken: someone who knows the name can close a player's challenge within its four minutes by sending a
/// code with a wrong password, and the player answers one more image. The other way round — keeping it open — would make a challenge a
/// licence to guess passwords with no image at all, so the strict side it is (CLAUDE.md §3 rule 16).</item>
/// <item><b>In memory on purpose.</b> A challenge lives as long as the image that opened it (four minutes) and says nothing a database
/// must outlive: a portal that restarts mid-login sends the player back to a fresh image, which the popup handles.</item>
/// <item><b>The guess allowance is the player's.</b> Six digits with a window of three steps is a small space to shoot at once the
/// password is known, so wrong codes are counted per player over a window, as wrong passwords are (<c>SignInThrottle</c>).</item>
/// </list>
/// </summary>
internal sealed class LoginOtpChallenges(TimeProvider time) : IDisposable
{
    /// <summary>Wrong codes one account may send within <see cref="Window"/> before every sign-in of it is refused for the rest of it.</summary>
    public const int WrongCodesAllowed = 10;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A challenge stands only while the image that opened it could still have been answered — <see cref="CaptchaPolicy.Lifetime"/>
    /// itself, which is what the player has to fetch six digits. Longer would let a name skip the captcha on nothing but an old attempt.
    /// </summary>
    public static TimeSpan Lifetime => CaptchaPolicy.Lifetime;

    /// <summary>Challenges kept before the expired ones are swept. One player signs in here; this is a ceiling, not a working size.</summary>
    private const int SweepAt = 1024;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _open = new(StringComparer.OrdinalIgnoreCase);

    private readonly PartitionedRateLimiter<long> _wrongCodes = PartitionedRateLimiter.Create<long, long>(playerId =>
        RateLimitPartition.GetFixedWindowLimiter(
            playerId,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = WrongCodesAllowed, Window = Window, QueueLimit = 0 }));

    /// <summary>Remembers that this account's login owes a code — or that it owes another one, after a wrong code.</summary>
    public void Open(string? username)
    {
        if (string.IsNullOrEmpty(username))
        {
            return;
        }

        if (_open.Count >= SweepAt)
        {
            Sweep();
        }

        _open[username] = time.GetUtcNow() + Lifetime;
    }

    /// <summary>
    /// Whether this account's login still owes a code — the one case where a sign-in is let through with no image answered. Reads only:
    /// a challenge ends when the login opens, when it is refused for anything else, or when its time runs out.
    /// </summary>
    public bool Stands(string? username) =>
        !string.IsNullOrEmpty(username)
        && _open.TryGetValue(username, out var expires)
        && expires > time.GetUtcNow();

    /// <summary>The login opened, or was refused for good: this account owes nothing any more.</summary>
    public void Close(string? username)
    {
        if (!string.IsNullOrEmpty(username))
        {
            _open.TryRemove(username, out _);
        }
    }

    /// <summary>
    /// Takes one of the player's wrong-code allowance; false once it is spent, and then every sign-in of that account is refused for the
    /// rest of the window — the same shape as the wrong-password throttle. Asked BEFORE the code is checked, so a flood is counted even
    /// when each guess is wrong.
    /// </summary>
    public async Task<bool> TryGuessAsync(long playerId, CancellationToken cancellationToken)
    {
        using var lease = await _wrongCodes.AcquireAsync(playerId, 1, cancellationToken).ConfigureAwait(false);
        return lease.IsAcquired;
    }

    public void Dispose() => _wrongCodes.Dispose();

    private void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (name, expires) in _open)
        {
            if (expires <= now)
            {
                _open.TryRemove(name, out _);
            }
        }
    }
}
