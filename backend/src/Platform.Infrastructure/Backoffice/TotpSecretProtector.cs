using System.Security.Cryptography;

namespace Platform.Infrastructure.Backoffice;

/// <summary>
/// Seals a TOTP shared secret for storage and opens it to verify a code (AES-256-GCM). The key is the host's
/// configuration (<c>ADMIN_TOTP_KEY</c> for the admin's own users, <c>IDENTITY_TOTP_KEY</c> for the players'
/// authenticators), never the database: a reader of <c>backoffice.admin_user.totp_secret</c> or of
/// <c>identity.player_totp</c> alone cannot derive anyone's codes. Each seal uses a fresh random nonce; the sealed form
/// is <c>nonce(12) || ciphertext || tag(16)</c>.
/// </summary>
public sealed class TotpSecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    /// <summary>The admin host's protector, over <see cref="BackofficeOptions.TotpKey"/>.</summary>
    public TotpSecretProtector(BackofficeOptions options)
        : this((options ?? throw new ArgumentNullException(nameof(options))).TotpKey)
    {
    }

    /// <summary>A protector over a key of someone else's configuration (the api's <c>Identity:TotpKey</c>).</summary>
    public TotpSecretProtector(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _key = key;
    }

    public byte[] Seal(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        var sealed_ = new byte[NonceSize + plaintext.Length + TagSize];
        var nonce = sealed_.AsSpan(0, NonceSize);
        var ciphertext = sealed_.AsSpan(NonceSize, plaintext.Length);
        var tag = sealed_.AsSpan(NonceSize + plaintext.Length, TagSize);

        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        return sealed_;
    }

    public byte[] Open(byte[] sealedSecret)
    {
        ArgumentNullException.ThrowIfNull(sealedSecret);
        if (sealedSecret.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The sealed TOTP secret is too short.");
        }

        var nonce = sealedSecret.AsSpan(0, NonceSize);
        var ciphertext = sealedSecret.AsSpan(NonceSize, sealedSecret.Length - NonceSize - TagSize);
        var tag = sealedSecret.AsSpan(sealedSecret.Length - TagSize, TagSize);

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(_key, TagSize);
        // Throws AuthenticationTagMismatchException if the key is wrong or the bytes were tampered with.
        aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return plaintext;
    }
}
