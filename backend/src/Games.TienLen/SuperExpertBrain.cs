using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>One seat of a round as the super-expert sees it: all of it.</summary>
/// <param name="IsPerson">Somebody who is not one of the platform's bots sits here.</param>
public readonly record struct SeenSeat(CardSet Hand, bool HasPassed, bool IsPerson);

/// <summary>
/// The whole table at one moment (a sandbox feature the owner asked for: docs/TINH-NANG-CHO-PHEP.md). It is built by the game
/// host, in process, from the views the table shows a machine; none of it ever reaches a socket.
/// </summary>
/// <param name="Seats">Every seat dealt in, by ascending seat: the order of play.</param>
/// <param name="Me">The deciding seat's index in <paramref name="Seats"/>: the seat to act.</param>
/// <param name="OnTable">The play to beat; null when the seat leads.</param>
/// <param name="OnTableBy">The index in <paramref name="Seats"/> of who played <paramref name="OnTable"/>; null with it.</param>
public sealed record TableSight(ImmutableArray<SeenSeat> Seats, int Me, Combination? OnTable, int? OnTableBy)
{
    /// <summary>
    /// When <see cref="OnTable"/> chopped a chop, the units of the chain's earlier links: what its seat hands on, beyond its
    /// own cards, to whoever chops it where a chain is paid to its last chopper (<see cref="ChainedChopPayee.LastChopper"/>,
    /// <see cref="TienLenSettlement.TransferInUnits"/>). The price of every chop of the chain that ends in it; 0 when it is no chop.
    /// </summary>
    public int OnTableChain { get; init; }
}

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). It reads every hand and
/// searches the round itself (<see cref="SightSearch"/>): where a person sits, the bots at the table play as one side against
/// the people — a bot's money is the house's, whichever bot holds it — and to the rules' own end, paid by the rules' own
/// prices. Told to give the round, the same search looks for the line that lets a person win and costs the bots least, so
/// that what the person sees is a good player who came up short, never a bad one. It plays as a person does
/// (<see cref="HumanPlay"/>, docs/THIET-KE-BOT-GAME-BAI.md §4.10): what it sees only vetoes a move that would lose what the bots
/// want of the round. Its budget is a count of positions. Its rounds are the table's: the rules that <see cref="SightSearch"/>
/// searches, a round that ends at the first seat out and is paid in cards.
/// </summary>
public sealed class SuperExpertBrain
{
    /// <summary>The positions a decision weighs where a person sits.</summary>
    public const int DefaultNodes = 40_000;

    /// <summary>The positions a decision weighs where only bots sit — a round staged for a person nobody is watching yet.</summary>
    public const int AloneNodes = 2_000;

    private readonly TienLenRules _rules;
    private readonly int _nodes;
    private readonly int _aloneNodes;

    /// <param name="rules">The rules of the table's rounds; rules the search does not play are refused (<see cref="SightSearch"/>).</param>
    public SuperExpertBrain(TienLenRules rules, int nodes = DefaultNodes, int aloneNodes = AloneNodes)
    {
        SightSearch.Searched(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(nodes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(aloneNodes, 1);
        (_rules, _nodes, _aloneNodes) = (rules, nodes, aloneNodes);
    }

    /// <summary>Whether the brain plays rounds under <paramref name="rules"/>: those that end at the first seat out, paid in cards, where any play may lead.</summary>
    public static bool Plays(TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Prices is CardCountPrices && rules.FourPairStraightMayLead;
    }

    /// <summary>The move of the seat to act, <see cref="TableSight.Me"/>, as a person of <paramref name="style"/> would make it, seeing what no person sees.</summary>
    public Move Decide(TableSight sight, RoundIntent intent, PlayStyle style, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var others = sight.Seats.Where((_, at) => at != sight.Me).Select(seat => seat.Hand.Count).ToImmutableArray();
        var proposals = HumanPlay.Propose(sight.Seats[sight.Me].Hand, sight.OnTable, others, sight.OnTableBy is { } by ? sight.Seats[by].Hand.Count : null, style, random, _rules);

        // Nothing to choose between; or only bots here, with nobody's money to take and nothing to keep from anybody.
        return proposals.Length == 1 || !sight.Seats.Any(seat => seat.IsPerson) ? proposals[0] : new SightSearch(sight, intent, _rules).Chosen(proposals, _nodes);
    }

    /// <summary>The best move the search finds for the seat to act, with no thought for how it looks: the strength <see cref="Decide"/> is measured against.</summary>
    public Move Best(TableSight sight, RoundIntent intent)
    {
        ArgumentNullException.ThrowIfNull(sight);
        var budget = sight.Seats.Any(seat => seat.IsPerson) ? _nodes : _aloneNodes;
        return new SightSearch(sight, intent, _rules).Best(budget);
    }
}
