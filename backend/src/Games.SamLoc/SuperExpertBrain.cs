using System.Collections.Immutable;

namespace Games.SamLoc;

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

/// <summary>A play of the chain of chops that ends in the play on the table, and the index of the seat that played it.</summary>
public readonly record struct SeenChop(int Seat, Combination Play);

/// <summary>
/// The whole table at one moment (a sandbox feature the owner asked for: docs/TINH-NANG-CHO-PHEP.md). It is built by the game
/// host, in process, from the views the table shows a machine; none of it ever reaches a socket.
/// </summary>
/// <param name="Seats">Every seat dealt in, by ascending seat: the order of play.</param>
/// <param name="Me">The deciding seat's index in <paramref name="Seats"/>.</param>
/// <param name="OnTable">The play to beat; null when the seat leads.</param>
/// <param name="OnTableBy">The index in <paramref name="Seats"/> of who played <paramref name="OnTable"/>; null with it.</param>
/// <param name="Declarer">The index in <paramref name="Seats"/> of the seat that declared Sâm; null when none did.</param>
/// <param name="ChopChain">
/// The plays chopped before <paramref name="OnTable"/> in the chain it ends, first to last: each chopped by the next, the last by
/// <paramref name="OnTable"/> (<see cref="Chop.ChopsAChop"/>). Empty — or default — when <paramref name="OnTable"/> chopped
/// nothing. Rules that pay a chain to its last chopper (<see cref="ChainedChopPayee.LastChopper"/>) move its money when the play
/// on the table is chopped in turn.
/// </param>
public sealed record TableSight(
    ImmutableArray<SeenSeat> Seats, int Me, Combination? OnTable, int? OnTableBy, int? Declarer, ImmutableArray<SeenChop> ChopChain = default);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F). It reads every hand and
/// searches the round itself (<see cref="SightSearch"/>): where a person sits, the bots at the table play as one side against
/// the people, to the rules' own end, paid by the rules' own prices. Told to give the round, the same search looks for the line
/// that lets a person win and costs the bots least. It plays as a person does (<see cref="HumanPlay"/>,
/// docs/THIET-KE-BOT-GAME-BAI.md §4.10): what it sees only vetoes a move that would lose what the bots want of the round. It
/// declares Sâm only with a hand no person at the table can stop, and never in a round it gives away. Its budget is a count of positions.
/// </summary>
public sealed class SuperExpertBrain
{
    /// <summary>The positions a decision weighs where a person sits.</summary>
    public const int DefaultNodes = 40_000;

    /// <summary>The positions a decision weighs where only bots sit — a round staged for a person nobody is watching yet.</summary>
    public const int AloneNodes = 2_000;

    private readonly SamLocRules _rules;
    private readonly int _nodes;
    private readonly int _aloneNodes;

    /// <param name="rules">The rules of the rounds it plays: what it proposes, searches and pays by.</param>
    public SuperExpertBrain(SamLocRules rules, int nodes = DefaultNodes, int aloneNodes = AloneNodes)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(nodes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(aloneNodes, 1);
        (_rules, _nodes, _aloneNodes) = (rules, nodes, aloneNodes);
    }

    /// <summary>
    /// The move of the seat to act, <see cref="TableSight.Me"/>, as a person of <paramref name="style"/> would make it, seeing what no
    /// person sees. A round with Sâm declared has one question left, whether it goes through: the search alone answers it.
    /// </summary>
    public Move Decide(TableSight sight, RoundIntent intent, PlayStyle style, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        if (sight.Declarer is not null)
        {
            return Best(sight, intent);
        }

        var count = sight.Seats.Length;
        var next = sight.Seats[(sight.Me + 1) % count];
        var table = new OpenTable(
            sight.Seats.Where((_, at) => at != sight.Me).Select(seat => seat.Hand.Count).ToImmutableArray(),
            sight.OnTableBy is { } by ? sight.Seats[by].Hand.Count : null,
            next.Hand.Count == 1 && !next.HasPassed);
        var proposals = HumanPlay.Propose(sight.Seats[sight.Me].Hand, sight.OnTable, table, style, random, _rules);

        // Nothing to choose between; or only bots here, with nobody's money to take and nothing to keep from anybody.
        return proposals.Length == 1 || !sight.Seats.Any(seat => seat.IsPerson) ? proposals[0] : new SightSearch(sight, intent, _rules).Chosen(proposals, _nodes);
    }

    /// <summary>The best move the search finds for the seat to act, with no thought for how it looks: the strength <see cref="Decide"/> is measured against.</summary>
    public Move Best(TableSight sight, RoundIntent intent)
    {
        ArgumentNullException.ThrowIfNull(sight);
        return new SightSearch(sight, intent, _rules).Best(Budget(sight));
    }

    /// <summary>Whether <see cref="TableSight.Me"/> declares Sâm, asked once after the deal: only when nothing the others hold can stop it.</summary>
    public bool Declares(TableSight sight, RoundIntent intent)
    {
        ArgumentNullException.ThrowIfNull(sight);
        return intent == RoundIntent.Win && new SightSearch(sight with { Declarer = sight.Me }, RoundIntent.Win, _rules).DeclarationHolds(Budget(sight));
    }

    private int Budget(TableSight sight) => sight.Seats.Any(seat => seat.IsPerson) ? _nodes : _aloneNodes;
}
