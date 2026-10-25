using System.Globalization;
using Microsoft.Extensions.Configuration;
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

    private IdentityOptions(long signupGrant, bool registrationOpen)
    {
        SignupGrant = signupGrant;
        RegistrationOpen = registrationOpen;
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

        return new IdentityOptions(grant, RegistrationOpenFrom(configuration));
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
