using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Platform.Infrastructure.Giftcodes;

/// <summary>
/// The amount one player receives from one code (docs/THIET-KE-GIFTCODE.md §4). A fixed campaign pays its one amount; a random one pays
/// a multiple of <see cref="Step"/> between its least and its most, drawn uniformly — and DETERMINISTICALLY: HMAC-SHA256 under the
/// campaign's secret (32 bytes of the cryptographic RNG, made when the campaign is) over the code's and the player's ids. So the same
/// player and the same code always draw the same amount: a request sent again after an answer that never came states the same intent
/// under the same ledger key and replays what was done (CLAUDE.md rules 3, 10), and nobody without the secret can tell the amount in
/// advance (rule 15). Rejection sampling keeps every amount equally likely.
/// </summary>
public static class GiftcodeAmount
{
    /// <summary>The step of a random amount: its least, its most and every amount drawn are multiples of it.</summary>
    public const long Step = 1_000;

    /// <summary>The bytes of a campaign's secret.</summary>
    public const int SecretBytes = 32;

    /// <summary>A new campaign secret, from the cryptographic RNG.</summary>
    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(SecretBytes);

    /// <summary>The amount of <paramref name="codeId"/> for <paramref name="playerId"/>: <paramref name="least"/> when it is the most.</summary>
    /// <exception cref="ArgumentException">A secret of another size, or a random range that is not one of steps.</exception>
    public static long Of(long least, long most, ReadOnlySpan<byte> secret, long codeId, long playerId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(least, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(most, least);
        if (least == most)
        {
            return least;
        }

        if (secret.Length != SecretBytes)
        {
            throw new ArgumentException("A campaign's secret is 32 bytes.", nameof(secret));
        }

        if (least % Step != 0 || most % Step != 0)
        {
            throw new ArgumentException("A random amount ranges over multiples of 1.000.", nameof(least));
        }

        var count = (ulong)((most - least) / Step) + 1;
        // 2^64 mod count: values below it would favour the low amounts, so they are drawn again.
        var floor = ((ulong.MaxValue % count) + 1) % count;
        Span<byte> message = stackalloc byte[24];
        Span<byte> hash = stackalloc byte[32];
        BinaryPrimitives.WriteInt64BigEndian(message, codeId);
        BinaryPrimitives.WriteInt64BigEndian(message[8..], playerId);
        for (ulong round = 0; ; round++)
        {
            BinaryPrimitives.WriteUInt64BigEndian(message[16..], round);
            HMACSHA256.HashData(secret, message, hash);
            var value = BinaryPrimitives.ReadUInt64BigEndian(hash);
            if (value >= floor)
            {
                return least + ((long)(value % count) * Step);
            }
        }
    }
}
