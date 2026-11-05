namespace Games.SunRong;

/// <summary>
/// The jackpot slot's three gems shown with a round (Jackpot_SlotMachineCmp.ts: three columns, stopped by the result frame).
/// The client prints the rule: "Nếu 3 viên ngọc trên slot trùng nhau và trùng với màu trên bánh xe Long Nguyên khi dừng thì hũ
/// rồng sẽ nổ" (hd_sdb.png). The jackpot pops only on the admin's order (docs/THIET-KE-HU.md model A), so a round that does not
/// pop never shows three alike — of the wheel's colour or of any other, so as not to look like a pop.
/// </summary>
public readonly record struct JackpotGems
{
    /// <summary>The three-gem combinations that are not three alike: 7³ − 7.</summary>
    public const int Unalike = 336;

    public JackpotGems(Gem first, Gem second, Gem third)
    {
        First = Defined(first, nameof(first));
        Second = Defined(second, nameof(second));
        Third = Defined(third, nameof(third));
    }

    public Gem First { get; }

    public Gem Second { get; }

    public Gem Third { get; }

    /// <summary>All three show one colour: the jackpot's sign.</summary>
    public bool AreAlike => First == Second && Second == Third;

    /// <summary>The gems of a round that pops on <paramref name="gem"/>: three of its colour.</summary>
    public static JackpotGems Of(Gem gem) => new(gem, gem, gem);

    /// <summary>
    /// Three gems never alike, each of the <see cref="Unalike"/> combinations equally likely: one draw numbers them in order,
    /// the alike ones skipped.
    /// </summary>
    public static JackpotGems Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return UnalikeAt(source.NextBelow(Unalike));
    }

    /// <summary>
    /// The <paramref name="index"/>-th combination that is not three alike, counting in order of the codes: (1, 1, 2) is 0,
    /// (7, 7, 6) is 335.
    /// </summary>
    public static JackpotGems UnalikeAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Unalike);
        var seen = 0;
        foreach (var first in Gems.All)
        {
            foreach (var second in Gems.All)
            {
                foreach (var third in Gems.All)
                {
                    if (first == second && second == third)
                    {
                        continue;
                    }

                    if (seen++ == index)
                    {
                        return new JackpotGems(first, second, third);
                    }
                }
            }
        }

        throw new InvalidOperationException($"No unalike combination at {index}: the count is wrong.");
    }

    private static Gem Defined(Gem gem, string name) =>
        Enum.IsDefined(gem) ? gem : throw new ArgumentOutOfRangeException(name, gem, "An undefined gem.");
}
