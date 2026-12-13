namespace Platform.Core.Identity;

/// <summary>
/// The image captcha's tokens (identity.captcha, V575; docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). One kind serves the login and the
/// sign-up alike. A token answers once: the first attempt spends it, right or wrong.
/// </summary>
public interface ICaptchaStore
{
    /// <summary>A new captcha: its token, for the client, and its answer, to draw. Stored by the token's hash, for <see cref="CaptchaPolicy.Lifetime"/>.</summary>
    Task<IssuedCaptcha> IssueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Spends <paramref name="token"/> and tells whether <paramref name="typed"/> was its answer (in either case). False, and
    /// nothing written, for a token that is malformed, unknown, expired or already spent; false, the token spent, for a wrong
    /// answer.
    /// </summary>
    Task<bool> ConsumeAsync(string? token, string? typed, CancellationToken cancellationToken);
}

/// <param name="Token">For the client (<c>c.token</c>); only its hash is stored.</param>
/// <param name="Answer">In <see cref="CaptchaAlphabet"/>'s folded form; drawn by <see cref="CaptchaPainter"/>, never sent as text.</param>
public sealed record IssuedCaptcha(string Token, string Answer);

public static class CaptchaPolicy
{
    /// <summary>
    /// How long a captcha answers: the client calls it expired after 180 s (CaptchaManager <c>timeCaptchaExpired</c>), and a minute
    /// more covers a slow form.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(240);

    /// <summary>Spent and expired captchas are deleted this long after they expired (IdentityHousekeeping).</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromHours(1);
}
