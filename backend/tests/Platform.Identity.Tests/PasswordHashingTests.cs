using System.Buffers.Binary;
using Platform.Infrastructure.Identity;
using PasswordVerificationResult = Microsoft.AspNetCore.Identity.PasswordVerificationResult;

namespace Platform.Identity.Tests;

/// <summary>Password hashes are slow on purpose and salted: format v3, PBKDF2-HMAC-SHA512, at least 100,000 iterations.</summary>
public sealed class PasswordHashingTests
{
    [Fact]
    public void A_hash_is_format_v3_pbkdf2_sha512_with_at_least_100000_iterations_and_a_random_salt()
    {
        var hashing = new PasswordHashing();

        var first = Convert.FromBase64String(hashing.Hash("secret123"));
        var second = Convert.FromBase64String(hashing.Hash("secret123"));

        // ASP.NET Core Identity v3 layout: 0x01 | prf (uint32 BE) | iterations (uint32 BE) | salt length | salt | subkey.
        Assert.Equal(0x01, first[0]);
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(first.AsSpan(1)));   // KeyDerivationPrf.HMACSHA512
        Assert.True(BinaryPrimitives.ReadUInt32BigEndian(first.AsSpan(5)) >= 100_000);
        Assert.NotEqual(first, second);
        Assert.Equal(PasswordVerificationResult.Success, hashing.Verify(Convert.ToBase64String(first), "secret123"));
        Assert.Equal(PasswordVerificationResult.Failed, hashing.Verify(Convert.ToBase64String(first), "secret124"));
    }
}
