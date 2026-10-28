using System.Security.Cryptography;

namespace Games.LoDe;

/// <summary>One number of a sheet: its prize, its place within that prize (from 0), and its digits.</summary>
public readonly record struct SheetPosition(Prize Prize, int Index, string Number);

/// <summary>
/// The numbers of one draw, prize by prize, in the order of its <see cref="SheetLayout"/>. Every number has exactly its
/// prize's digits, leading zeros kept ("05" is not "5"): a sheet that does not fit its layout cannot exist, so a misread
/// source page or a corrupt row fails here instead of settling (CLAUDE.md rule 20). Two sheets are equal when they have
/// the same layout and every number is the same — how two independent sources are checked against each other.
/// </summary>
public sealed class PrizeSheet : IEquatable<PrizeSheet>
{
    private readonly SheetPosition[] _positions;

    /// <param name="numbers">Every number of the sheet in layout order: the special prize first, the lowest prize last.</param>
    public PrizeSheet(SheetLayout layout, IReadOnlyList<string> numbers)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(numbers);
        if (numbers.Count != layout.Positions)
        {
            throw new ArgumentException($"A {layout} sheet has {layout.Positions} numbers, not {numbers.Count}.", nameof(numbers));
        }

        var positions = new SheetPosition[numbers.Count];
        var at = 0;
        foreach (var tier in layout.Tiers)
        {
            for (var index = 0; index < tier.Count; index++, at++)
            {
                var number = numbers[at];
                if (!IsDigits(number, tier.Digits))
                {
                    throw new ArgumentException(
                        $"{tier.Prize} prize #{index + 1} of a {layout} sheet has {tier.Digits} digits, not \"{number}\".",
                        nameof(numbers));
                }

                positions[at] = new SheetPosition(tier.Prize, index, number);
            }
        }

        Layout = layout;
        _positions = positions;
    }

    public SheetLayout Layout { get; }

    /// <summary>Every number with its prize, in layout order.</summary>
    public IReadOnlyList<SheetPosition> Positions => _positions;

    /// <summary>Every number in layout order: how a sheet is stored.</summary>
    public IReadOnlyList<string> Numbers => [.. _positions.Select(position => position.Number)];

    /// <summary>The special prize ("giải đặc biệt").</summary>
    public string Special => _positions[0].Number;

    /// <summary>The numbers of <paramref name="prize"/>, in draw order; empty when the layout has no such prize.</summary>
    public IReadOnlyList<string> NumbersOf(Prize prize) =>
        [.. _positions.Where(position => position.Prize == prize).Select(position => position.Number)];

    /// <summary>
    /// A sheet from <paramref name="source"/>: every digit of every number on its own, 0 to 9, each equally likely — the
    /// state lottery's machines draw a digit per sphere, so a number is uniform over its digits and every number is
    /// independent of the others. Lô Đề Nhanh's draws (gid 303) come from here; Lô Đề's (gid 302) are the state's own.
    /// </summary>
    public static PrizeSheet Draw(SheetLayout layout, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(source);
        var numbers = new List<string>(layout.Positions);
        var digits = new char[layout.Tiers.Max(tier => tier.Digits)];
        foreach (var tier in layout.Tiers)
        {
            for (var index = 0; index < tier.Count; index++)
            {
                for (var digit = 0; digit < tier.Digits; digit++)
                {
                    digits[digit] = (char)('0' + source.NextBelow(10));
                }

                numbers.Add(new string(digits, 0, tier.Digits));
            }
        }

        return new PrizeSheet(layout, numbers);
    }

    public bool Equals(PrizeSheet? other) =>
        other is not null
        && ReferenceEquals(Layout, other.Layout)
        && _positions.Select(position => position.Number).SequenceEqual(other._positions.Select(position => position.Number), StringComparer.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as PrizeSheet);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Layout.Name, StringComparer.Ordinal);
        foreach (var position in _positions)
        {
            hash.Add(position.Number, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => $"{Layout}: {string.Join(' ', _positions.Select(position => position.Number))}";

    private static bool IsDigits(string? number, int length) =>
        number is not null && number.Length == length && number.All(char.IsAsciiDigit);
}

/// <summary>Where every random choice of a draw comes from: injected, so the rules hold no randomness of their own and
/// tests can script the draws.</summary>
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
