using System.Security.Cryptography;
using System.Text;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// A short secret sealed under the hosts' TELEGRAM_BOT_KEY (<see cref="TelegramOptions.BotKey"/>): AES-256-GCM with a fresh nonce each
/// time, laid out as <c>nonce(12) || ciphertext || tag(16)</c>, and bound to its purpose by the associated data — a secret sealed for one
/// purpose never opens as another's. The players' bot's token (<see cref="TelegramTokenSealer"/>) and the operations bot's token and
/// ping URL (<c>OpsSecrets</c>) are sealed here; the layout is what the database already holds, and never changes.
/// </summary>
internal static class SealedSecrets
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static byte[] Seal(byte[] key, byte[] purpose, string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(purpose);
        ArgumentNullException.ThrowIfNull(secret);
        var plaintext = Encoding.UTF8.GetBytes(secret);
        var sealedSecret = new byte[NonceSize + plaintext.Length + TagSize];
        var nonce = sealedSecret.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, sealedSecret.AsSpan(NonceSize, plaintext.Length), sealedSecret.AsSpan(NonceSize + plaintext.Length, TagSize), purpose);
        return sealedSecret;
    }

    /// <summary>The secret, or null when it does not open under <paramref name="key"/> for <paramref name="purpose"/> (another key, another
    /// purpose, tampered or cut bytes).</summary>
    public static string? Open(byte[] key, byte[] purpose, byte[] sealedSecret)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(purpose);
        ArgumentNullException.ThrowIfNull(sealedSecret);
        if (sealedSecret.Length < NonceSize + TagSize)
        {
            return null;
        }

        var length = sealedSecret.Length - NonceSize - TagSize;
        var plaintext = new byte[length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(
                sealedSecret.AsSpan(0, NonceSize), sealedSecret.AsSpan(NonceSize, length), sealedSecret.AsSpan(NonceSize + length, TagSize), plaintext, purpose);
        }
        catch (CryptographicException)
        {
            return null;
        }

        return Encoding.UTF8.GetString(plaintext);
    }
}
