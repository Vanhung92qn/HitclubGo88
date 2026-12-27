using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Platform.Core.Identity;

namespace Platform.Api.Identity;

/// <summary>
/// The logins that owe an authenticator code (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.11), and the allowance of wrong codes a player has.
/// <list type="bullet">
/// <item><b>Why it exists.</b> The client answers code 271 by asking for six digits and sending the WHOLE login again — the same username,
/// the same password, and the SAME captcha token and answer: it never asks for a new image on that path ([H] T619/PopupDangNhap.ts:562-583
/// takes the branch, :721-730 re-sends, requestLogin2:449-461 puts back the token and the typed answer). That image was already spent on
/// the first attempt, so the retry would be told the captcha is wrong. A challenge opened here lets the retry past the captcha — one image,
/// one password guess, as before, plus the codes for the account it already proved the password of.</item>
/// <item><b>In memory on purpose.</b> A challenge lives as long as the image (four minutes) and says nothing a database must outlive: a
/// portal that restarts mid-login sends the player back to a fresh captcha, which the popup handles. Keyed by the SHA-256 of the token, so
/// a dump of this process holds no captcha credential in the clear.</item>
/// <item><b>The guess allowance is the player's, not the image's.</b> Six digits with a window of three steps is a small space to shoot at
/// once the password is known, so wrong codes are counted per player over a window, as wrong passwords are (<c>SignInThrottle</c>).</item>
/// </list>
/// </summary>
internal sealed class LoginOtpChallenges(TimeProvider time) : IDisposable
{
    /// <summary>Wrong codes one account may send within <see cref="Window"/> before every sign-in of it is refused for the rest of it.</summary>
    public const int WrongCodesAllowed = 10;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>
    /// A challenge stands only while its captcha could still be answered — <see cref="CaptchaPolicy.Lifetime"/> itself, which is what the
    /// player has to fetch six digits. Longer would keep an image alive past its own row.
    /// </summary>
    public static TimeSpan Lifetime => CaptchaPolicy.Lifetime;

    /// <summary>Challenges kept before the expired ones are swept. One player signs in here; this is a ceiling, not a working size.</summary>
    private const int SweepAt = 1024;

    private readonly ConcurrentDictionary<string, Challenge> _open = new(StringComparer.Ordinal);

    private readonly PartitionedRateLimiter<long> _wrongCodes = PartitionedRateLimiter.Create<long, long>(playerId =>
        RateLimitPartition.GetFixedWindowLimiter(
            playerId,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = WrongCodesAllowed, Window = Window, QueueLimit = 0 }));

    /// <summary>Remembers that the login this image carried owes a code — or that it owes another one, after a wrong code.</summary>
    public void Open(string? captchaToken, string username)
    {
        if (string.IsNullOrEmpty(captchaToken) || string.IsNullOrEmpty(username))
        {
            return;
        }

        if (_open.Count >= SweepAt)
        {
            Sweep();
        }

        _open[Key(captchaToken)] = new Challenge(username, time.GetUtcNow() + Lifetime);
    }

    /// <summary>
    /// Whether this image still carries an open challenge for this account — the one case where a spent captcha is let through. Reads
    /// only: the image is spent when the challenge is opened, and closed when the login finally opens.
    /// </summary>
    public bool Stands(string? captchaToken, string? username) =>
        !string.IsNullOrEmpty(captchaToken)
        && !string.IsNullOrEmpty(username)
        && _open.TryGetValue(Key(captchaToken), out var challenge)
        && challenge.Expires > time.GetUtcNow()
        && string.Equals(challenge.Username, username, StringComparison.Ordinal);

    /// <summary>The login opened (or was refused for good): this image carries nothing any more.</summary>
    public void Close(string? captchaToken)
    {
        if (!string.IsNullOrEmpty(captchaToken))
        {
            _open.TryRemove(Key(captchaToken), out _);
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

    /// <summary>The token's SHA-256, hex: the key, never the token itself.</summary>
    private static string Key(string captchaToken) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(captchaToken)));

    private void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (key, challenge) in _open)
        {
            if (challenge.Expires <= now)
            {
                _open.TryRemove(key, out _);
            }
        }
    }

    private sealed record Challenge(string Username, DateTimeOffset Expires);
}
