namespace Games.BauCua;

/// <summary>
/// The six animals on the three Bầu Cua dice. The value is the client's bet index (<c>eid</c> 0..5): the order the client
/// reads from its dice skins and labels (baucualocthu/…/BauCuaController.ts:292-294 skins, :1692-1726 the names;
/// baucua/…/BetGameEntry.ts:186-201) — 0 deer, 1 gourd, 2 rooster, 3 fish, 4 crab, 5 shrimp. The dice skin at index 0 is
/// named "huu" (hươu), the deer.
/// </summary>
public enum Animal
{
    /// <summary>Nai.</summary>
    Deer = 0,

    /// <summary>Bầu.</summary>
    Gourd = 1,

    /// <summary>Gà.</summary>
    Rooster = 2,

    /// <summary>Cá.</summary>
    Fish = 3,

    /// <summary>Cua.</summary>
    Crab = 4,

    /// <summary>Tôm.</summary>
    Shrimp = 5,
}

/// <summary>
/// The six betting gates — one per animal. A gate's id is the client's bet index (<c>eid</c>, 0..5); there are no side bets
/// in the standard bundles (the livestream bundle's bonus gates are out of scope, docs/HOP-DONG-BAU-CUA.md §5).
/// </summary>
public static class Gates
{
    public const int Count = 6;

    /// <summary>Every gate's animal, by ascending id (index = id).</summary>
    public static IReadOnlyList<Animal> All { get; } =
        [Animal.Deer, Animal.Gourd, Animal.Rooster, Animal.Fish, Animal.Crab, Animal.Shrimp];

    public static bool IsValid(int id) => id is >= 0 and <= Count - 1;

    public static Animal Of(int id) =>
        IsValid(id) ? (Animal)id : throw new ArgumentOutOfRangeException(nameof(id), id, "A gate id is 0 to 5.");

    /// <summary>The ids of every gate <paramref name="dice"/> win, ascending. A gate wins when at least one die shows its animal.</summary>
    public static IReadOnlyList<int> Winning(Dice dice)
    {
        var winning = new List<int>(Count);
        foreach (var animal in All)
        {
            if (dice.CountOf(animal) > 0)
            {
                winning.Add((int)animal);
            }
        }

        return winning;
    }
}
