namespace Games.BanCa;

/// <summary>
/// The lucky fish of Hải Thần (docs/THIET-KE-BAN-CA.md §2.8; Info_TinhNangDacBiet_x28.png: a fish in a ring of light pays its
/// multiplier times one of ×2 to ×5): the 1999 client takes the times with the fish, at its birth (gfBaseFish.js:120, 195-202), and
/// turns its wheel to them on the catch (:320-338). The world makes <see cref="WorldPlan.LuckyPercent"/> of a normal phase's plain fish
/// lucky, the times drawn uniformly in [<see cref="Least"/>, <see cref="Most"/>] (<see cref="FishSchedule"/>; never a parade's fish, a
/// guard or a boss). A hit on one catches with the odds of a fish worth that many times as much (<see cref="CatchOdds.Odds(FishKind, int, int)"/>),
/// so every hit is still worth the return. A bomb's blast spares it (the image); a laser's beam kills it only when its whole pay, the
/// times included, fits what is left of the beam's budget (<see cref="SpecialFish"/>'s spending with each fish's times).
/// </summary>
public static class LuckyFish
{
    /// <summary>The times of a fish that is not lucky.</summary>
    public const int None = 1;

    public const int Least = 2;

    public const int Most = 5;
}
