namespace Games.BauCua.FourReels;

/// <summary>
/// The four mini-slot cells of a round of the generation-B Bầu Cua (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md §9.2): the
/// clients' rules picture says "Hũ nổ khi 4 ô mini slot ra cùng 1 linh vật" — the jackpot pops when all four show one animal, whatever
/// the dice show. A part of the round's result, as Lộc Thú's two reels are: drawn at the open by the round's cryptographic source and
/// kept on the round's row. The jackpot pops only on an operator's ask (docs/THIET-KE-HU.md model A), so a round that is not popped
/// NEVER shows four alike — the client would play a pop nobody is paid (the lead, 2026-12-14, L-B2): <see cref="Draw"/> draws again
/// until they differ. A popped round's cells are its gate's animal four times (<see cref="Popped"/>), laid at the close.
/// </summary>
public readonly record struct BauCuaFourReels
{
    /// <summary>How many cells: the client's <c>jpMS</c> has four (BauCuaController.ts:930-932, <c>listXocDiaSlotCot</c>).</summary>
    public const int Count = 4;

    public BauCuaFourReels(Animal first, Animal second, Animal third, Animal fourth)
    {
        First = Valid(first, nameof(first));
        Second = Valid(second, nameof(second));
        Third = Valid(third, nameof(third));
        Fourth = Valid(fourth, nameof(fourth));
    }

    public Animal First { get; }

    public Animal Second { get; }

    public Animal Third { get; }

    public Animal Fourth { get; }

    /// <summary>All four cells show one animal: the jackpot's pattern, never a round's that did not pop.</summary>
    public bool AllAlike => First == Second && Second == Third && Third == Fourth;

    /// <summary>The cells in order, left to right as the client stops them (cell <c>i</c> after 0.2 × <c>i</c> s).</summary>
    public IReadOnlyList<Animal> Animals => [First, Second, Third, Fourth];

    /// <summary>
    /// Four cells from <paramref name="source"/>, in order — drawn again, all four, while they show one animal (one draw in 216):
    /// only a pop lays four alike. Every outcome that is not four alike stays equally likely.
    /// </summary>
    public static BauCuaFourReels Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        while (true)
        {
            var drawn = new BauCuaFourReels(Next(source), Next(source), Next(source), Next(source));
            if (!drawn.AllAlike)
            {
                return drawn;
            }
        }
    }

    /// <summary>The cells of a round whose jackpot popped on <paramref name="animal"/>'s gate: that animal four times.</summary>
    public static BauCuaFourReels Popped(Animal animal) => new(animal, animal, animal, animal);

    private static Animal Next(IRandomSource source) => (Animal)source.NextBelow(Gates.Count);

    private static Animal Valid(Animal animal, string name) =>
        Enum.IsDefined(animal) ? animal : throw new ArgumentOutOfRangeException(name, animal, "A cell shows one of the six animals (0 to 5).");
}
