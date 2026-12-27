using System.Globalization;
using Microsoft.Extensions.Configuration;
using Platform.Core.Identity;
using Platform.Core.Ledger;

namespace Platform.Infrastructure.Identity;

/// <summary>Business settings of sign-up. Read once at startup: a host with a missing or invalid value dies there.</summary>
public sealed class IdentityOptions
{
    public const string SignupGrantKey = "Identity:SignupGrant";

    /// <summary>Whether a public sign-up (<c>POST /id command=register</c>) is accepted. See <see cref="RegistrationOpen"/>.</summary>
    public const string RegistrationOpenKey = "Identity:RegistrationOpen";

    /// <summary>
    /// Every coin ever issued is a debt of coin_issuance, whose balance must stay a JavaScript-safe integer: at most
    /// 2^53 - 1 coins can ever be minted. A grant near that would mint them all at the first sign-up, and every later
    /// one would fail (review round 1); at this cap, nine million sign-ups still fit.
    /// </summary>
    public const long MaxSignupGrant = 1_000_000_000;

    /// <summary>
    /// <c>Identity__TotpKey</c> in the environment — 32 bytes as 64 hex chars, from the VPS .env, never the repo. OPTIONAL, unlike the
    /// admin's: with no key the api cannot seal a player's authenticator, so the security tab answers "chưa mở" and every other part of
    /// the host runs as before. A key that is there but malformed still stops the host: a typo must not close a feature quietly.
    /// </summary>
    public const string TotpKeyConfigKey = "Identity:TotpKey";

    /// <summary>
    /// <c>Identity__CaptchaColourShare</c>: of a hundred captchas, how many are of the colour kind (<see cref="CaptchaKinds"/>). Absent
    /// means 0 — the plain kind alone. A value that is not a whole number of 0 to 100 stops the host: a typo must not change what the
    /// players are asked, quietly.
    /// </summary>
    public const string CaptchaColourShareKey = "Identity:CaptchaColourShare";

    private const int TotpKeyBytes = 32;

    private IdentityOptions(long signupGrant, bool registrationOpen, byte[]? totpKey, CaptchaKinds captchaKinds)
    {
        SignupGrant = signupGrant;
        RegistrationOpen = registrationOpen;
        TotpKey = totpKey;
        CaptchaKinds = captchaKinds;
    }

    /// <summary>
    /// Coins every new player receives at sign-up, from coin_issuance, in the sign-up transaction (owner's decision F1:
    /// 10,000,000 in the lab phase). Must be positive: a sign-up without a grant would be a ledger transaction without
    /// entries.
    /// </summary>
    public long SignupGrant { get; }

    /// <summary>
    /// Whether <c>POST /id command=register</c> creates accounts. Open unless explicitly turned off: the private sandbox
    /// closes it (deploy/compose.yml) so no one but the owner can get an account, while accounts are provisioned by the
    /// worker's create-account command, which does not go through that endpoint. Only the API's register endpoint reads it.
    /// </summary>
    public bool RegistrationOpen { get; }

    /// <summary>The key the players' authenticators are sealed with, or null when the portal has none (the feature is closed).</summary>
    public byte[]? TotpKey { get; }

    /// <summary>How often the image captcha is of the colour kind.</summary>
    public CaptchaKinds CaptchaKinds { get; }

    /// <summary>
    /// The lab gate the virtual-coin control features share (the jackpots, set-result): a feature that forges or hides the
    /// virtual table's road must never run while anybody can sign up and see it, so it runs ONLY while public sign-up is
    /// explicitly closed (<see cref="RegistrationOpenKey"/> false). Fail-closed: a missing or open value means NOT closed —
    /// the feature is off; a value that is neither true nor false stops the host. Read by the game hosts, the api, the
    /// worker and the admin host alike, so there is one answer.
    /// </summary>
    public static bool RegistrationClosed(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !RegistrationOpenFrom(configuration);
    }

    public static IdentityOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var text = configuration[SignupGrantKey];
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var grant) || grant is <= 0 or > MaxSignupGrant)
        {
            throw new InvalidOperationException(
                $"{SignupGrantKey} must be a whole number of coins between 1 and {MaxSignupGrant}; got '{text}'.");
        }

        return new IdentityOptions(grant, RegistrationOpenFrom(configuration), TotpKeyFrom(configuration), CaptchaKindsFrom(configuration));
    }

    /// <summary>The colour kind's share. Absent or empty: none of it.</summary>
    private static CaptchaKinds CaptchaKindsFrom(IConfiguration configuration)
    {
        var text = configuration[CaptchaColourShareKey];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new CaptchaKinds(0);
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var share) || share > 100)
        {
            throw new InvalidOperationException($"{CaptchaColourShareKey} must be a whole number from 0 to 100; got '{text}'.");
        }

        return new CaptchaKinds(share);
    }

    /// <summary>The sealing key, or null when the portal does not carry one. Present but unusable stops the host.</summary>
    private static byte[]? TotpKeyFrom(IConfiguration configuration)
    {
        var hex = configuration[TotpKeyConfigKey];
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        byte[] key;
        try
        {
            key = Convert.FromHexString(hex.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{TotpKeyConfigKey} must be hexadecimal, or absent to close the feature.");
        }

        return key.Length == TotpKeyBytes
            ? key
            : throw new InvalidOperationException(
                $"{TotpKeyConfigKey} must be {TotpKeyBytes} bytes ({TotpKeyBytes * 2} hex chars); got {key.Length}.");
    }

    private static bool RegistrationOpenFrom(IConfiguration configuration)
    {
        var text = configuration[RegistrationOpenKey];
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        return bool.TryParse(text, out var open)
            ? open
            : throw new InvalidOperationException($"{RegistrationOpenKey} must be true or false; got '{text}'.");
    }
}
