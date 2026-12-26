namespace Games.Plinko;

/// <summary>
/// The "Thử Vận May" meter: the percentage that buys a try at the mini game, kept for each player AND each bet level (the
/// client holds one per bet level, <c>bs[{b,cP,tP}]</c>, PlinkoController.ts:714-731).
/// <para>
/// Its rule is the one the client prints (<c>faqThuVanMay.png</c>): "% càng cao, cơ hội vào Mini Game càng lớn. Sau khi thử, %
/// tích luỹ sẽ trở về 0." — the try wins with exactly the percentage shown, and the meter goes back to zero either way. So a
/// point is worth the same whenever it is spent, and waiting buys nothing.
/// </para>
/// </summary>
public static class Meter
{
    /// <summary>A full meter, in points: the number the client falls back on when a level sends none (PlinkoMiniGameData.ts:33).</summary>
    public const int Total = 35_000;

    /// <summary>The chance in parts of ten thousand that a ball of a paid spin strikes a bonus peg and carries points.</summary>
    public const int HitBp = 1_250;

    /// <summary>What a ball that strikes a bonus peg adds. A spin's balls each have the same chance, so the meter fills with turnover.</summary>
    public const int PointsPerHit = 134;

    /// <summary>The meter after <paramref name="points"/> more, never past a full one: points past full would be worth nothing.</summary>
    public static int Add(int current, int points) => Math.Clamp(checked(current + points), 0, Total);

    /// <summary>
    /// Whether a try at <paramref name="current"/> points wins. The chance is the meter's own fraction, to the point: a meter of
    /// <paramref name="current"/> out of <see cref="Total"/> wins exactly that often.
    /// </summary>
    public static bool Try(IRandomSource random, int current)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (current is < 0 or > Total)
        {
            throw new ArgumentOutOfRangeException(nameof(current), current, $"A Plinko meter holds 0 to {Total} points.");
        }

        return random.NextBelow(Total) < current;
    }

    /// <summary>Whether the client would let the button be pressed at all: it wants one per cent (PlinkoController.ts:574).</summary>
    public static bool CanTry(int current) => current * 100 >= Total;
}
