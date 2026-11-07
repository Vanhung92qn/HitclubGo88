namespace Games.Slots;

/// <summary>
/// What a trial spin (1307) shows (docs/THIET-KE-SLOT-LON.md §19, CT1, approved 2026-11-08): a trial is there to win, so every
/// trial spin wins something, one kind after another.
/// </summary>
public enum TrialKind
{
    /// <summary>The jackpot pops; the client is shown the pool's seed (Q12).</summary>
    Jackpot,

    /// <summary>Lines worth the client's big win at the least (<see cref="TrialDraw.BigWinStakes"/> line stakes), no feature.</summary>
    BigWin,

    /// <summary>The version's bonus round, nothing else.</summary>
    Bonus,

    /// <summary>Free spins with a line win, nothing else: the trial's own, held for the socket (CT1b).</summary>
    FreeSpins,

    /// <summary>Lines that pay less than a big win, no feature.</summary>
    Win,
}

/// <summary>
/// The order a player meets the kinds in at one game: each bag holds every kind the version has once, in a random order, and a
/// bag never begins with the kind the last one ended with — so no two trial spins in a row are of one kind.
/// </summary>
public sealed class TrialDeck
{
    private readonly TrialKind[] _kinds;
    private readonly Queue<TrialKind> _bag = new();
    private TrialKind? _last;

    public TrialDeck(ISlotMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        _kinds = KindsOf(machine);
    }

    /// <summary>Every kind the version can show: a bonus round only where it has one, free spins only where it has them.</summary>
    public static TrialKind[] KindsOf(ISlotMachine machine)
    {
        ArgumentNullException.ThrowIfNull(machine);
        var kinds = new List<TrialKind> { TrialKind.Jackpot, TrialKind.BigWin };
        if (machine.Bonus is not null)
        {
            kinds.Add(TrialKind.Bonus);
        }

        if (machine.HasFreeSpins)
        {
            kinds.Add(TrialKind.FreeSpins);
        }

        kinds.Add(TrialKind.Win);
        return [.. kinds];
    }

    /// <summary>The next trial spin's kind.</summary>
    public TrialKind Next(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (_bag.Count == 0)
        {
            var bag = (TrialKind[])_kinds.Clone();
            for (var i = bag.Length - 1; i > 0; i--)
            {
                var j = random.NextBelow(i + 1);
                (bag[i], bag[j]) = (bag[j], bag[i]);
            }

            if (bag.Length > 1 && bag[0] == _last)
            {
                var swap = 1 + random.NextBelow(bag.Length - 1);
                (bag[0], bag[swap]) = (bag[swap], bag[0]);
            }

            foreach (var kind in bag)
            {
                _bag.Enqueue(kind);
            }
        }

        var next = _bag.Dequeue();
        _last = next;
        return next;
    }
}

/// <summary>
/// Draws a trial spin of a kind by the version's own rules: plain draws until one is of the kind, so what the client is shown is
/// a grid the game could have dealt, read as it reads every grid. Pure: the random source is given.
/// </summary>
public static class TrialDraw
{
    /// <summary>Draws a kind may spend. A big win is the rarest kind (some one draw in a few thousand); running out is an error.</summary>
    public const int Draws = 200_000;

    /// <summary>A big win at the least, in line stakes: the client's big win screen (mX ≥ 100 × b, docs/HOP-DONG-SLOT-LON.md §4).</summary>
    public const int BigWinStakes = 100;

    /// <summary>A grid of the kind, drawn by the rules of the version for this stake and these lines.</summary>
    public static IReadOnlyList<short> Of(ISlotMachine machine, TrialKind kind, IRandomSource random, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        for (var draw = 0; draw < Draws; draw++)
        {
            var symbols = kind == TrialKind.Jackpot ? machine.DrawJackpot(random, lines) : machine.Draw(random);
            if (Is(kind, machine.Evaluate(symbols, stake, lines), stake))
            {
                return symbols;
            }
        }

        throw new InvalidOperationException($"No trial spin of game {machine.GameId} of kind {kind} in {Draws} draws.");
    }

    /// <summary>Whether an outcome is of the kind: one feature at a time, and always money on screen (a bonus round's: <see cref="BonusRound"/>).</summary>
    public static bool Is(TrialKind kind, SpinOutcome outcome, long stake)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var big = outcome.Won >= BigWinStakes * stake;
        return kind switch
        {
            TrialKind.Jackpot => outcome.Jackpot && outcome.FreeSpins == 0 && !outcome.OpensBonus,
            TrialKind.BigWin => !outcome.Jackpot && outcome.FreeSpins == 0 && !outcome.OpensBonus && big,
            TrialKind.Bonus => !outcome.Jackpot && outcome.FreeSpins == 0 && outcome.OpensBonus,
            TrialKind.FreeSpins => !outcome.Jackpot && outcome.FreeSpins > 0 && !outcome.OpensBonus && outcome.Won > 0,
            TrialKind.Win => !outcome.Jackpot && outcome.FreeSpins == 0 && !outcome.OpensBonus && outcome.Won > 0 && !big,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a trial kind."),
        };
    }

    /// <summary>The trial's bonus round: drawn by the version's rules until it pays, so that no trial spin ends on nothing.</summary>
    public static (PickBonusRound Round, long Won) BonusRound(ISlotBonus bonus, IRandomSource random, int bonusSymbols, long stake, int lineCount)
    {
        ArgumentNullException.ThrowIfNull(bonus);
        ArgumentNullException.ThrowIfNull(random);
        for (var draw = 0; draw < Draws; draw++)
        {
            var round = bonus.Draw(random, bonusSymbols);
            var won = bonus.Pays(round, stake, lineCount);
            if (won > 0)
            {
                return (round, won);
            }
        }

        throw new InvalidOperationException($"No paying trial bonus round in {Draws} draws.");
    }

    /// <summary>
    /// One of the trial's free spins: drawn as the version's own free spins are — a chain's from its state (Hải Tặc) — and always a
    /// win that awards nothing more. Returns the grid, its outcome and the chain's state after it.
    /// </summary>
    public static (IReadOnlyList<short> Symbols, SpinOutcome Outcome, ChainState After) Free(
        ISlotMachine machine, ChainState state, IRandomSource random, long stake, IReadOnlyList<int> lines)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(lines);
        for (var draw = 0; draw < Draws; draw++)
        {
            IReadOnlyList<short> symbols;
            SpinOutcome outcome;
            var after = ChainState.None;
            if (machine.Chain is { } chain)
            {
                symbols = chain.DrawFree(random, state);
                outcome = chain.EvaluateFree(symbols, stake, lines, state.Multiplier);
                after = chain.After(state, symbols);
            }
            else
            {
                symbols = machine.Draw(random);
                outcome = machine.Evaluate(symbols, stake, lines);
            }

            if (outcome.Won > 0 && !outcome.Jackpot && outcome.FreeSpins == 0 && !outcome.OpensBonus)
            {
                return (symbols, outcome, after);
            }
        }

        throw new InvalidOperationException($"No winning trial free spin of game {machine.GameId} in {Draws} draws.");
    }
}
