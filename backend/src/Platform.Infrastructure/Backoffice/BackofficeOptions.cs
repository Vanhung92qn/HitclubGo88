using Microsoft.Extensions.Configuration;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// What the admin host needs at startup. Read NOW, not lazily: a host without a valid TOTP sealing key must die at
/// startup, not when the first admin logs in.
/// </summary>
public sealed class BackofficeOptions
{
    /// <summary><c>Admin__TotpKey</c> in the environment — 32 bytes as 64 hex chars, from the VPS .env, never the repo.</summary>
    public const string TotpKeyConfigKey = "Admin:TotpKey";

    private const int KeyBytes = 32;

    public required byte[] TotpKey { get; init; }

    public static BackofficeOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var hex = configuration[TotpKeyConfigKey];
        if (string.IsNullOrWhiteSpace(hex))
        {
            throw new InvalidOperationException($"{TotpKeyConfigKey} is not configured; the admin cannot seal TOTP secrets.");
        }

        byte[] key;
        try
        {
            key = Convert.FromHexString(hex.Trim());
        }
        catch (FormatException)
        {
            throw new InvalidOperationException($"{TotpKeyConfigKey} must be hexadecimal.");
        }

        if (key.Length != KeyBytes)
        {
            throw new InvalidOperationException($"{TotpKeyConfigKey} must be {KeyBytes} bytes ({KeyBytes * 2} hex chars); got {key.Length}.");
        }

        return new BackofficeOptions { TotpKey = key };
    }
}
