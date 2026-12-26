namespace Games.BauCua.Bonus;

/// <summary>
/// Bầu Cua Bonus, the generation-B portals' Bầu Cua with bonus cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md): its canonical code
/// (docs/cong/README.md §5), its rounds' game_id on the family's tables (V710). The client numbers it 97.
/// </summary>
public static class BauCuaBonusGame
{
    public const short GameId = 3012;

    /// <summary>
    /// The table its rounds are drawn from (contract §2, table B): two cells a round, on different animals. The client gives no table, only the
    /// shape of a cell: 1 to 3 dice and a whole "x"; it lights every cell it is told (BauCuaBonusController.ts:371-401) and has a louder sound
    /// above ×20. This one shows all of that, and returns 97 in 100 on every gate (the owner's figure, A16), counted over every draw and roll.
    /// </summary>
    public static BonusTable Table { get; } = new(2,
    [
        new(1, 2, 100),
        new(2, 3, 400), new(2, 4, 100), new(2, 5, 50), new(2, 8, 20),
        new(3, 10, 100), new(3, 20, 100), new(3, 50, 80), new(3, 100, 50),
    ]);
}
