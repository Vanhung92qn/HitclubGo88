using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Games.Aviator;

/// <summary>
/// What the round driver asks a version's jackpot at a take-off (docs/THIET-KE-AVIATOR.md §17): whether it runs, and what its virtual table
/// showed staked by then. A version without a jackpot gives the driver none.
/// </summary>
internal interface IAviatorJackpotClose
{
    /// <summary>The jackpot runs: its rounds' take-offs decide asks.</summary>
    bool On { get; }

    /// <summary>What was shown staked in round <paramref name="roundId"/> by its take-off; 🔴 null when that cannot be said: the take-off then decides no ask.</summary>
    JackpotClose? ShownToTheClose(long roundId);
}
