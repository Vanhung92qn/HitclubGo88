namespace Games.RongHo;

/// <summary>
/// The slot machine's five gems shown with a round (SlotGems; the client's <c>dice.d1..d5</c>): each 1..5 — black, red,
/// purple, gold, green (RHJackpot_SlotMachineItemView.ts:25-30). They decorate; the client's rules print "5 màu giống nhau
/// và trùng với cửa thắng sẽ nổ hũ" (five of one colour matching the winning gate pops the jackpot), so a round that does
/// not pop never shows five of one colour (docs/HOP-DONG-RONG-HO.md §8).
/// </summary>
public readonly record struct SlotGems
{
    public const int Colours = 5;

    public SlotGems(int first, int second, int third, int fourth, int fifth)
    {
        First = Valid(first, nameof(first));
        Second = Valid(second, nameof(second));
        Third = Valid(third, nameof(third));
        Fourth = Valid(fourth, nameof(fourth));
        Fifth = Valid(fifth, nameof(fifth));
    }

    public int First { get; }

    public int Second { get; }

    public int Third { get; }

    public int Fourth { get; }

    public int Fifth { get; }

    /// <summary>All five show one colour: the jackpot's sign.</summary>
    public bool AreAlike => First == Second && Second == Third && Third == Fourth && Fourth == Fifth;

    /// <summary>
    /// Five gems from <paramref name="source"/>, never all alike: the first four drawn freely, the fifth among the colours
    /// that differ from the first when the four are alike — so every combination but the five alike stays possible.
    /// </summary>
    public static SlotGems Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var first = source.NextBelow(Colours) + 1;
        var second = source.NextBelow(Colours) + 1;
        var third = source.NextBelow(Colours) + 1;
        var fourth = source.NextBelow(Colours) + 1;
        int fifth;
        if (first == second && second == third && third == fourth)
        {
            // One of the four other colours: skip the first's.
            fifth = source.NextBelow(Colours - 1) + 1;
            if (fifth >= first)
            {
                fifth++;
            }
        }
        else
        {
            fifth = source.NextBelow(Colours) + 1;
        }

        return new SlotGems(first, second, third, fourth, fifth);
    }

    private static int Valid(int gem, string name) =>
        gem is >= 1 and <= Colours ? gem : throw new ArgumentOutOfRangeException(name, gem, "A gem is 1 to 5.");
}
