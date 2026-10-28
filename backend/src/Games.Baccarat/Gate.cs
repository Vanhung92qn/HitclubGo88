namespace Games.Baccarat;

/// <summary>
/// The five gates, numbered as the client sends them in <c>bettingDetails[].type</c> and names their boxes
/// (Config3971.ts BET_IDS and MAP_BET_BOX, docs/HOP-DONG-BACCARAT.md §10).
/// </summary>
public enum Gate
{
    /// <summary>"Con".</summary>
    Player = 1,

    /// <summary>"Cái".</summary>
    Banker = 2,

    /// <summary>"Hoà".</summary>
    Tie = 3,

    /// <summary>"Con đôi": the Player's first two cards are a pair.</summary>
    PlayerPair = 4,

    /// <summary>"Cái đôi".</summary>
    BankerPair = 5,
}

public static class Gates
{
    public const int Count = 5;

    /// <summary>Every gate, by id.</summary>
    public static IReadOnlyList<Gate> All { get; } = [Gate.Player, Gate.Banker, Gate.Tie, Gate.PlayerPair, Gate.BankerPair];

    public static bool IsValid(int gateId) => gateId is >= 1 and <= Count;

    public static Gate Of(int gateId) =>
        IsValid(gateId) ? (Gate)gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate id is 1 to 5.");

    /// <summary>
    /// The gates a coup of <paramref name="outcome"/> wins, ascending — the client's <c>gwr</c>: the winner's gate (Tie on a
    /// tie) and each pair gate whose pair is there. A tie does NOT list Player and Banker: their stakes come back, but they
    /// did not win (the client keeps their chips on a tie by itself, FinishState3971_v2.ts:103).
    /// </summary>
    public static IReadOnlyList<int> Winning(OutcomeClass outcome)
    {
        List<int> winning = [(int)outcome.Winner];
        if (outcome.PlayerPair)
        {
            winning.Add((int)Gate.PlayerPair);
        }

        if (outcome.BankerPair)
        {
            winning.Add((int)Gate.BankerPair);
        }

        return winning;
    }
}

/// <summary>
/// Everything a round's money depends on: who wins, and whether each hand opened on a pair. Twelve classes; every coup is in
/// exactly one, and what any bet gets back is a function of the class alone — so the house's take over a set of bets can be
/// scored on twelve classes instead of on the coups (the admin levers, docs/THIET-KE-BACCARAT.md §4.11).
/// </summary>
public readonly record struct OutcomeClass(Winner Winner, bool PlayerPair, bool BankerPair)
{
    /// <summary>All twelve classes.</summary>
    public static IReadOnlyList<OutcomeClass> All { get; } =
    [
        .. from winner in new[] { Winner.Player, Winner.Banker, Winner.Tie }
           from playerPair in new[] { false, true }
           from bankerPair in new[] { false, true }
           select new OutcomeClass(winner, playerPair, bankerPair),
    ];

    public static OutcomeClass Of(Coup coup)
    {
        ArgumentNullException.ThrowIfNull(coup);
        return new OutcomeClass(coup.Winner, coup.PlayerPair, coup.BankerPair);
    }
}
