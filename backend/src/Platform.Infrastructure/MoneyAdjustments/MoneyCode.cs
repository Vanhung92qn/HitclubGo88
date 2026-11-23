namespace Platform.Infrastructure.MoneyAdjustments;

/// <summary>
/// A money order's transaction code — "mã giao dịch" — as the player and the admin see it: six characters such as <c>5JH4XR</c>, never
/// the order's id (docs/THIET-KE-NAP-RUT.md §9). The owner, 2026-11-23: "#1, #2, #3" tells a player how many orders there were; each order
/// shows a code of its own that counts nothing. The admin page still shows the id beside it.
/// <para>
/// The code is the id put through a fixed permutation of 30 bits — a four-round Feistel network on two 15-bit halves — written in 32
/// symbols without 0, 1, I and O. A permutation: one id one code and one code one id, so two orders never share a code, a code reads back
/// to its id (<see cref="TryRead"/>), and nothing is stored. It only hides the count from a player's eye — it guards nothing (an order is
/// read only through its own player's session or the admin's), and its round keys sit in the source on purpose.
/// </para>
/// <para>
/// 🔴 The mapping is a contract: the codes already shown — in the client's histories, in mails — must keep naming the same orders. Never
/// change <see cref="Alphabet"/>, the rounds or their keys (MoneyCodeTests pins known codes).
/// </para>
/// </summary>
public static class MoneyCode
{
    /// <summary>The 32 symbols, in their order of value: the digits 2–9, then A–Z without I and O.</summary>
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>The characters of a code.</summary>
    public const int Length = 6;

    /// <summary>The largest id a code is written for: 2^30 − 1, over a billion orders.</summary>
    public const long MostId = (1L << Bits) - 1;

    private const int Bits = Length * 5;

    private const int HalfBits = Bits / 2;

    private const int HalfMask = (1 << HalfBits) - 1;

    // The four rounds' keys: any fixed numbers serve (these are the first words of SHA-256's initial hash values).
    private static readonly uint[] Keys = [0x6A09E667u, 0xBB67AE85u, 0x3C6EF372u, 0xA54FF53Au];

    /// <summary>The code of order <paramref name="id"/>: a pure function that throws for nothing but an id no order can have.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An id below 1 or above <see cref="MostId"/>.</exception>
    public static string Of(long id)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(id, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(id, MostId);
        return string.Create(Length, Permute((int)id), static (code, value) =>
        {
            for (var i = Length - 1; i >= 0; i--)
            {
                code[i] = Alphabet[value & 31];
                value >>= 5;
            }
        });
    }

    /// <summary>
    /// The order a code names. False for anything not a code: another length, a symbol off the <see cref="Alphabet"/> (0, 1, I, O among
    /// them). Case does not matter; spaces around it are ignored.
    /// </summary>
    public static bool TryRead(string? code, out long id)
    {
        id = 0;
        var text = code?.Trim();
        if (text is null || text.Length != Length)
        {
            return false;
        }

        var value = 0;
        foreach (var symbol in text)
        {
            var digit = Alphabet.IndexOf(char.ToUpperInvariant(symbol), StringComparison.Ordinal);
            if (digit < 0)
            {
                return false;
            }

            value = (value << 5) | digit;
        }

        // The one value no order has: the code of 0.
        var read = Unpermute(value);
        if (read == 0)
        {
            return false;
        }

        id = read;
        return true;
    }

    // The network: each round swaps the halves, mixing the right one into the left.
    private static int Permute(int value)
    {
        var left = value >> HalfBits;
        var right = value & HalfMask;
        foreach (var key in Keys)
        {
            (left, right) = (right, left ^ Round(right, key));
        }

        return (left << HalfBits) | right;
    }

    // The rounds backwards.
    private static int Unpermute(int value)
    {
        var left = value >> HalfBits;
        var right = value & HalfMask;
        for (var round = Keys.Length - 1; round >= 0; round--)
        {
            (left, right) = (right ^ Round(left, Keys[round]), left);
        }

        return (left << HalfBits) | right;
    }

    // A round's function: a half mixed with the round's key, back to 15 bits. Any function keeps the network a permutation.
    private static int Round(int half, uint key)
    {
        var mixed = unchecked(((uint)half * 0x9E3779B1u) + key);
        mixed ^= mixed >> 15;
        mixed = unchecked(mixed * 0x85EBCA6Bu);
        mixed ^= mixed >> 13;
        return (int)(mixed & HalfMask);
    }
}
