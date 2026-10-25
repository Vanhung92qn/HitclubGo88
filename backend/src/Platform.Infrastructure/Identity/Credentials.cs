using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace Platform.Infrastructure.Identity;

/// <summary>
/// The credentials of a login. Each is a random value with a prefix naming its kind (so a log scrubber, or a person,
/// can tell them apart); only its SHA-256 is stored. A hash that fast is right here: the values carry 256 bits of
/// randomness, so there is nothing to brute-force — unlike a password.
/// </summary>
internal static class Credentials
{
    public const string AccessPrefix = "at_";
    public const string RefreshPrefix = "rt_";
    public const string SignaturePrefix = "sg_";

    /// <summary>The wsToken: a public handle of a login, not a secret (see identity.login.handle).</summary>
    public const string HandlePrefix = "ws_";

    private const int SecretBytes = 32;
    private const int SecretLength = 43;
    private const int HandleBytes = 16;
    private const int HandleLength = 22;

    /// <summary>No 0, 1, i, l, o: a code read aloud or copied from a screenshot stays unambiguous (ck_player_invite_code).</summary>
    private const string InviteAlphabet = "23456789abcdefghjkmnpqrstuvwxyz";
    private const int InviteLength = 8;

    public static string NewSecret(string prefix) => prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretBytes));

    public static string NewHandle() => HandlePrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(HandleBytes));

    public static string NewInviteCode() => new(RandomNumberGenerator.GetItems<char>(InviteAlphabet, InviteLength));

    public static byte[] Hash(string credential) => SHA256.HashData(Encoding.ASCII.GetBytes(credential));

    /// <summary>Shape check before any hashing or query: whatever else arrives is refused without touching the database.</summary>
    public static bool IsSecret(string? value, string prefix) => HasShape(value, prefix, SecretLength);

    public static bool IsHandle(string? value) => HasShape(value, HandlePrefix, HandleLength);

    /// <summary>An invite code as typed into a URL (affId): case does not matter, anything else malformed is no code.</summary>
    public static string? NormalizeInviteCode(string? value)
    {
        if (value is null || value.Length != InviteLength)
        {
            return null;
        }

        var lower = value.ToLowerInvariant();
        return lower.AsSpan().ContainsAnyExcept(InviteCharacters) ? null : lower;
    }

    private static bool HasShape(string? value, string prefix, int length) =>
        value is not null
        && value.Length == prefix.Length + length
        && value.StartsWith(prefix, StringComparison.Ordinal)
        && !value.AsSpan(prefix.Length).ContainsAnyExcept(Base64UrlAlphabet);

    private static readonly System.Buffers.SearchValues<char> InviteCharacters = System.Buffers.SearchValues.Create(InviteAlphabet);

    private static readonly System.Buffers.SearchValues<char> Base64UrlAlphabet =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");
}

/// <summary>
/// Password hashes: ASP.NET Core's <see cref="PasswordHasher{TUser}"/> (format v3: PBKDF2 with HMAC-SHA512 and a random
/// salt; the iteration count is stored in each hash, so raising it later only makes old hashes "rehash needed").
/// </summary>
public sealed class PasswordHashing
{
    private readonly PasswordHasher<PasswordHashing> _hasher = new();
    private readonly string _decoy;

    public PasswordHashing()
    {
        // Verified when a username does not exist, so that answer takes as long as a wrong password.
        _decoy = _hasher.HashPassword(this, RandomNumberGenerator.GetHexString(32));
    }

    public string Hash(string password) => _hasher.HashPassword(this, password);

    public PasswordVerificationResult Verify(string hash, string password) => _hasher.VerifyHashedPassword(this, hash, password);

    public void VerifyDecoy(string password) => _hasher.VerifyHashedPassword(this, _decoy, password);
}
