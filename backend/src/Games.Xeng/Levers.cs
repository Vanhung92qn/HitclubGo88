namespace Games.Xeng;

/// <summary>
/// A result up to what money depends on: where the light stopped by PICTURE (a kind, JACKPOT, or LUCKY with the set of its
/// picks' pictures) and the score's side. Every result of a class settles every bet the same, so the admin levers weigh 2,502
/// classes instead of every cell and score (docs/THIET-KE-XENG.md §4.11).
/// </summary>
/// <param name="Stop">The stop's picture; <see cref="SymbolKind.Lucky"/> when LUCKY picked.</param>
/// <param name="Picks">LUCKY's pictures, ascending; empty otherwise.</param>
public sealed record OutcomeClass(SymbolKind Stop, IReadOnlyList<SymbolKind> Picks, ScoreSide Side)
{
    /// <summary>The class of a result.</summary>
    public static OutcomeClass Of(RoundResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new OutcomeClass(
            Ring.KindAt(result.Stop), [.. result.Picks.Select(Ring.KindAt).OrderBy(kind => (int)kind)], result.Side);
    }

    /// <summary>Every class: 17 plain stops, JACKPOT, and LUCKY with 136 pairs and 680 triples of pictures — each on three sides.</summary>
    public static IReadOnlyList<OutcomeClass> All { get; } = Enumerate();

    /// <summary>A result of this class, every free choice from <paramref name="random"/>: the cells of each picture, the picks' order, the score on the side.</summary>
    public RoundResult Realize(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var score = Side switch
        {
            ScoreSide.Small => 1 + random.NextBelow(6),
            ScoreSide.Tie => 7,
            ScoreSide.Big => 8 + random.NextBelow(6),
            _ => throw new InvalidOperationException($"No side {Side}."),
        };
        if (Stop != SymbolKind.Lucky)
        {
            return RoundResult.Of(score, [CellOf(Stop, random)]);
        }

        var order = Picks.ToList();
        var cells = new List<int> { Ring.LuckyCell };
        while (order.Count > 0)
        {
            var at = random.NextBelow(order.Count);
            cells.Add(CellOf(order[at], random));
            order.RemoveAt(at);
        }

        return RoundResult.Of(score, cells);
    }

    /// <summary>One of the cells showing <paramref name="kind"/>, each equally likely.</summary>
    public static int CellOf(SymbolKind kind, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var cells = Ring.CellsOf(kind);
        return cells.Count > 0 ? cells[random.NextBelow(cells.Count)] : throw new ArgumentOutOfRangeException(nameof(kind), kind, "No cell shows it.");
    }

    public bool Equals(OutcomeClass? other) =>
        other is not null && Stop == other.Stop && Side == other.Side && Picks.SequenceEqual(other.Picks);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Stop);
        hash.Add(Side);
        foreach (var pick in Picks)
        {
            hash.Add(pick);
        }

        return hash.ToHashCode();
    }

    private static List<OutcomeClass> Enumerate()
    {
        var kinds = Ring.OrdinaryKinds;
        var rings = new List<(SymbolKind Stop, IReadOnlyList<SymbolKind> Picks)>();
        rings.AddRange(kinds.Select(kind => (kind, (IReadOnlyList<SymbolKind>)[])));
        rings.Add((SymbolKind.Jackpot, []));
        for (var a = 0; a < kinds.Count; a++)
        {
            for (var b = a + 1; b < kinds.Count; b++)
            {
                rings.Add((SymbolKind.Lucky, [kinds[a], kinds[b]]));
                for (var c = b + 1; c < kinds.Count; c++)
                {
                    rings.Add((SymbolKind.Lucky, [kinds[a], kinds[b], kinds[c]]));
                }
            }
        }

        return [.. rings.SelectMany(ring => new[] { ScoreSide.Small, ScoreSide.Tie, ScoreSide.Big }
            .Select(side => new OutcomeClass(ring.Stop, ring.Picks, side)))];
    }
}

/// <summary>
/// Admin "auto thua" for Xeng, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2, docs/THIET-KE-XENG.md §4.11): the
/// classes that make the house keep the most over the round's bets, scored by the rules themselves. Several classes keeping
/// exactly as much are ALL returned; <see cref="Pick"/> chooses among them as a fair round would, so the board still looks like
/// the game's own (betting only Tai would otherwise show LUCKY on almost every forced round: 816 of its 833 tying classes). Pure.
/// </summary>
public static class AutoLose
{
    /// <summary>The fair draws <see cref="Pick"/> tries before choosing evenly among the classes it was given.</summary>
    public const int MostTries = 100_000;

    /// <param name="bets">The live bets at the close.</param>
    public static IReadOnlyList<OutcomeClass> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var staked = new long[Gates.Count + 1];
        long total = 0;
        foreach (var bet in bets)
        {
            if (!Gates.IsValid(bet.GateId))
            {
                throw new ArgumentException($"Bet {bet.BetId} is on gate {bet.GateId}, which does not exist.", nameof(bets));
            }

            staked[bet.GateId] = checked(staked[bet.GateId] + bet.Amount);
            total = checked(total + bet.Amount);
        }

        var best = long.MinValue;
        var worst = new List<OutcomeClass>();
        var any = new FirstChoice();
        foreach (var outcome in OutcomeClass.All)
        {
            var result = outcome.Realize(any);
            long returned = 0;
            foreach (var gate in Gates.All)
            {
                returned = checked(returned + (staked[(int)gate] * Paytable.ReturnOf(gate, result)));
            }

            var net = total - returned;
            if (net > best)
            {
                best = net;
                worst.Clear();
                worst.Add(outcome);
            }
            else if (net == best)
            {
                worst.Add(outcome);
            }
        }

        return worst;
    }

    /// <summary>
    /// A result of one of <paramref name="classes"/>, as likely as a fair round makes it: fair draws until one falls in them; after
    /// <see cref="MostTries"/> (classes a fair round almost never gives) one of them evenly, realized.
    /// </summary>
    public static RoundResult Pick(IReadOnlyList<OutcomeClass> classes, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(random);
        if (classes.Count == 0)
        {
            throw new ArgumentException("No class to pick from.", nameof(classes));
        }

        var wanted = classes.ToHashSet();
        for (var i = 0; i < MostTries; i++)
        {
            var drawn = RoundDraw.Draw(random);
            if (wanted.Contains(OutcomeClass.Of(drawn)))
            {
                return drawn;
            }
        }

        return classes[random.NextBelow(classes.Count)].Realize(random);
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle long-term lean
    /// (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). percent ≤ 0 never strikes (off), ≥ 100 always; otherwise the round is forced when
    /// roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        return percent >= 100 || roll < percent;
    }

    /// <summary>Realizes a class with its first choices: what settles is the class, not which cell of a picture.</summary>
    private sealed class FirstChoice : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}

/// <summary>
/// The admin's order for the next round (<c>xeng_result_override</c>, docs/THIET-KE-XENG.md §4.11): a score, a stop's picture,
/// LUCKY's pictures — each left out drawn fairly. Applied once, at the close.
/// </summary>
/// <param name="Score">1..13, or none to draw it.</param>
/// <param name="Stop">The stop's picture, or none to draw the ring.</param>
/// <param name="Picks">With <see cref="SymbolKind.Lucky"/> only: 2 or 3 different ordinary pictures, in the order they light; none to draw them.</param>
public sealed record ResultOrder(int? Score, SymbolKind? Stop, IReadOnlyList<SymbolKind> Picks)
{
    /// <summary>An order, or an exception naming the rule it breaks.</summary>
    public static ResultOrder Of(int? score, SymbolKind? stop, IReadOnlyList<SymbolKind>? picks)
    {
        picks ??= [];
        if (score is { } s && s is < 1 or > Paytable.HighestScore)
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, "A score is 1 to 13.");
        }

        if (stop is { } kind && !Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(stop), stop, "Not a symbol of the ring.");
        }

        if (picks.Count > 0)
        {
            if (stop != SymbolKind.Lucky)
            {
                throw new ArgumentException("Picks go with a stop on LUCKY.", nameof(picks));
            }

            if (picks.Count is < RoundResult.LeastPicks or > RoundResult.MostPicks
                || picks.Any(pick => !Enum.IsDefined(pick) || !Ring.IsOrdinary(pick))
                || picks.Distinct().Count() != picks.Count)
            {
                throw new ArgumentException("LUCKY picks 2 or 3 different pictures, never JACKPOT or LUCKY.", nameof(picks));
            }
        }

        return new ResultOrder(score, stop, [.. picks]);
    }

    /// <summary>The ordered result: what the order names, the rest drawn as a fair round draws it.</summary>
    public RoundResult Realize(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var score = Score ?? 1 + random.NextBelow(Paytable.HighestScore);
        IReadOnlyList<int> cells = Stop switch
        {
            null => RoundDraw.Cells(random),
            SymbolKind.Lucky when Picks.Count > 0 => [Ring.LuckyCell, .. Picks.Select(pick => OutcomeClass.CellOf(pick, random))],
            SymbolKind.Lucky => [Ring.LuckyCell, .. RoundDraw.Picks(random)],
            { } kind => [OutcomeClass.CellOf(kind, random)],
        };
        return RoundResult.Of(score, cells);
    }

    public bool Equals(ResultOrder? other) =>
        other is not null && Score == other.Score && Stop == other.Stop && Picks.SequenceEqual(other.Picks);

    public override int GetHashCode() => HashCode.Combine(Score, Stop, Picks.Count);
}
