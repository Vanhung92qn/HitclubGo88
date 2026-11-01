using System.Security.Cryptography;

namespace Games.TrenDuoi;

/// <summary>A source of uniform whole numbers, injected so that the rules stay pure and tests can script them.</summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by
/// rejection, so every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// One card by the client's code, 0..51 = (rank − 1) · 4 + suit (MauBinh_CardLib.ts:49-52). Its <see cref="Value"/> is what
/// a guess compares: 2 the lowest, 14 the ace, the highest (TrenDuoiGameView.ts:318-321). The suit decides nothing.
/// An undefined card cannot exist.
/// </summary>
public readonly record struct Card
{
    /// <summary>The cards of the deck each draw is made from (the rules image: "bộ bài 52 lá").</summary>
    public const int Kinds = 52;

    public const int LowestValue = 2;

    public const int AceValue = 14;

    public Card(int code)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(code);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(code, Kinds);
        Code = code;
    }

    /// <summary>The number the client reads: <c>iid</c>, <c>items</c>, <c>itemId</c>.</summary>
    public int Code { get; }

    /// <summary>2 (the lowest) … 13 (the king), 14 (the ace).</summary>
    public int Value => Code / 4 == 0 ? AceValue : (Code / 4) + 1;

    public bool IsAce => Value == AceValue;

    /// <summary>One card of the 52, each equally likely: a draw is made from the whole deck every time, whatever came before.</summary>
    public static Card Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Card(source.NextBelow(Kinds));
    }

    /// <summary>A card of <paramref name="value"/> (2..14), its suit one of the four.</summary>
    public static Card OfValue(int value, int suit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, LowestValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, AceValue);
        ArgumentOutOfRangeException.ThrowIfNegative(suit);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(suit, 4);
        return new Card(((value == AceValue ? 0 : value - 1) * 4) + suit);
    }

    public override string ToString() => Code.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
