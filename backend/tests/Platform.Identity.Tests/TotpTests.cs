using System.Security.Cryptography;
using System.Text;
using Platform.Infrastructure.Backoffice;

namespace Platform.Identity.Tests;

/// <summary>
/// The hand-rolled RFC 6238 TOTP and the AES-GCM sealing of its secret. The codes are checked against the RFC's own
/// test vectors (Appendix B, SHA-1), so an authenticator app and this server agree.
/// </summary>
public sealed class TotpTests
{
    // RFC 6238 Appendix B seed: the ASCII "12345678901234567890" (20 bytes).
    private static readonly byte[] Seed = Encoding.ASCII.GetBytes("12345678901234567890");

    [Theory]
    // The RFC's 8-digit vectors, truncated to the 6 this server uses (the low 6 digits): counter = floor(T / 30s).
    [InlineData(1L, "287082")]           // T = 59
    [InlineData(37037036L, "081804")]    // T = 1111111109
    [InlineData(37037037L, "050471")]    // T = 1111111111
    [InlineData(41152263L, "005924")]    // T = 1234567890
    [InlineData(66666666L, "279037")]    // T = 2000000000
    public void Codes_match_the_RFC_6238_vectors(long counter, string expected)
    {
        Assert.Equal(expected, Totp.Code(Seed, counter));
    }

    [Fact]
    public void Verify_accepts_the_current_code_and_one_step_of_skew()
    {
        var secret = Totp.NewSecret();
        var now = DateTimeOffset.UnixEpoch.AddSeconds(1_700_000_000);
        var step = TimeSpan.FromSeconds(30);
        var counterNow = (long)Math.Floor((now - DateTimeOffset.UnixEpoch) / step);

        Assert.True(Totp.Verify(secret, Totp.Code(secret, counterNow), now));
        Assert.True(Totp.Verify(secret, Totp.Code(secret, counterNow - 1), now));   // the previous step (clock skew)
        Assert.True(Totp.Verify(secret, Totp.Code(secret, counterNow + 1), now));   // the next step
        Assert.False(Totp.Verify(secret, Totp.Code(secret, counterNow - 2), now));  // two steps away: too far
        Assert.False(Totp.Verify(secret, "000000", now.AddSeconds(31)));            // a wrong code
        Assert.False(Totp.Verify(secret, null, now));
        Assert.False(Totp.Verify(secret, "12345", now));                            // not six digits
    }

    [Fact]
    public void OtpAuthUri_names_the_issuer_and_the_6_digit_30_second_parameters()
    {
        var uri = Totp.OtpAuthUri("Platform Admin", "rootadmin", Seed);

        Assert.StartsWith("otpauth://totp/Platform%20Admin:rootadmin?", uri, StringComparison.Ordinal);
        Assert.Contains("secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", uri, StringComparison.Ordinal); // base32 of the seed
        Assert.Contains("issuer=Platform%20Admin", uri, StringComparison.Ordinal);
        Assert.Contains("algorithm=SHA1", uri, StringComparison.Ordinal);
        Assert.Contains("digits=6", uri, StringComparison.Ordinal);
        Assert.Contains("period=30", uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Sealed_secret_opens_back_to_the_original_and_each_seal_differs()
    {
        var protector = new TotpSecretProtector(new BackofficeOptions { TotpKey = RandomNumberGenerator.GetBytes(32) });
        var secret = Totp.NewSecret();

        var sealed1 = protector.Seal(secret);
        var sealed2 = protector.Seal(secret);

        Assert.Equal(secret, protector.Open(sealed1));
        Assert.NotEqual(sealed1, sealed2);                 // a fresh random nonce each time
        Assert.Equal(12 + secret.Length + 16, sealed1.Length);
    }

    [Fact]
    public void A_secret_sealed_with_another_key_cannot_be_opened()
    {
        var secret = Totp.NewSecret();
        var sealedSecret = new TotpSecretProtector(new BackofficeOptions { TotpKey = RandomNumberGenerator.GetBytes(32) }).Seal(secret);

        var other = new TotpSecretProtector(new BackofficeOptions { TotpKey = RandomNumberGenerator.GetBytes(32) });
        Assert.Throws<AuthenticationTagMismatchException>(() => other.Open(sealedSecret));
    }

    [Fact]
    public void A_tampered_sealed_secret_cannot_be_opened()
    {
        var protector = new TotpSecretProtector(new BackofficeOptions { TotpKey = RandomNumberGenerator.GetBytes(32) });
        var sealedSecret = protector.Seal(Totp.NewSecret());
        sealedSecret[^1] ^= 0xff;   // flip a bit of the tag

        Assert.Throws<AuthenticationTagMismatchException>(() => protector.Open(sealedSecret));
    }
}
