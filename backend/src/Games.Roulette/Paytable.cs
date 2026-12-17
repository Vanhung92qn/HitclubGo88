namespace Games.Roulette;

/// <summary>
/// What a gate pays. The client holds no table of its own: it reads <c>gg</c> from the server and prints "1:" + N
/// (HelpItem3959.ts:34-36). N is the WIN, the stake not included — unlike Sicbo's and Baccarat's "1 ăn N": the table prints 1:2
/// on its twelve-number columns (the rules image), and the rules popup's own example is 35 (PopupHelp3959.prefab). The owner's
/// table (2026-11-01, docs/lich-su/THIET-KE-ROULETTE.md §10.Q1): the European one. Every gate returns exactly 36/37 of what it takes.
/// </summary>
public static class Paytable
{
    /// <summary>The N the client prints as "1:N".</summary>
    public static int Odds(GateGroup group) => group switch
    {
        GateGroup.Straight => 35,
        GateGroup.Split => 17,
        GateGroup.Street => 11,
        GateGroup.Corner => 8,
        GateGroup.Line => 5,
        GateGroup.Column or GateGroup.Dozen => 2,
        GateGroup.RedBlack or GateGroup.OddEven or GateGroup.LowHigh => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "Unknown group."),
    };

    /// <summary>What a winning stake comes back as, in stakes: N + 1, the stake included.</summary>
    public static int ReturnMultiple(GateGroup group) => Odds(group) + 1;
}
