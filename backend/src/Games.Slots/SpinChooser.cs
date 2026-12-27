namespace Games.Slots;

/// <summary>Where a spin's symbols came from (<c>slot_spin.outcome_from</c>): what the RTP of the admin page tells apart.</summary>
public enum OutcomeSource : short
{
    Drawn = 1,
    Forced = 2,
    AutoLose = 3,
}

/// <summary>An operator's order for a player's next spin of a game: pop the jackpot, or lay these symbols (docs/TINH-NANG-CHO-PHEP.md).</summary>
/// <param name="Symbols">The symbols to lay; null to pop the jackpot.</param>
public sealed record SpinForce(IReadOnlyList<short>? Symbols);

/// <summary>What levers a spin meets, read in its transaction.</summary>
/// <param name="Force">The order this spin consumes; null when none waits.</param>
/// <param name="AutoLoseBp">The game's auto-lose, in parts of ten thousand of its spins.</param>
/// <param name="NeverPops">A spin that never pops the jackpot, whatever it draws: a bot's (owner, 2026-11-05). It takes no order.</param>
/// <param name="NeverFreeSpins">A spin that never awards free spins, whatever it draws: a bot's on a big slot, which keeps nothing
/// between its spins (docs/THIET-KE-SLOT-LON.md §19, BS3). It takes no order.</param>
public sealed record SpinLevers(SpinForce? Force, int AutoLoseBp, bool NeverPops = false, bool NeverFreeSpins = false)
{
    public static readonly SpinLevers None = new(null, 0);
}

/// <summary>A spin's symbols and where they came from.</summary>
public sealed record ChosenSpin(IReadOnlyList<short> Symbols, OutcomeSource Source);

/// <summary>Chooses a spin's symbols: an order first, then the auto-lose, then the plain draw.</summary>
public static class SpinChooser
{
    /// <summary>Draws an auto-lose may spend looking for a spin that pays nothing. Far more than any table needs; running out refuses the spin.</summary>
    public const int LosingDraws = 10_000;

    /// <param name="free">Whether the spin is spending one of the player's free spins: the draw is told, for a version whose free
    /// spins draw something of their own (<see cref="ISlotMachine.Draw(IRandomSource, bool)"/>).</param>
    public static ChosenSpin Choose(ISlotMachine machine, IRandomSource random, long stake, IReadOnlyList<int> lines, SpinLevers levers, bool free = false)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(levers);
        if ((levers.NeverPops || levers.NeverFreeSpins) && levers.Force is not null)
        {
            throw new InvalidOperationException("A bot's spin, which never pops nor awards free spins, takes no order.");
        }

        if (levers.Force is { } force)
        {
            // What an operator laid is the version's to finish: a pop is drawn here, and so is whatever the version draws beyond
            // the grid the operator laid (Mèo Tài Lộc's tumble). Either way the check below is what the spin is taken on.
            var symbols = force.Symbols is { } laid ? machine.Complete(random, laid, free) : machine.DrawJackpot(random, lines);
            if (!machine.Accepts(symbols))
            {
                throw new InvalidOperationException($"The forced symbols are not symbols of game {machine.GameId}.");
            }

            return new ChosenSpin(symbols, OutcomeSource.Forced);
        }

        if (levers.AutoLoseBp > 0 && random.NextBelow(PayRates.Scale) < levers.AutoLoseBp)
        {
            return new ChosenSpin(Losing(machine, random, stake, lines, free), OutcomeSource.AutoLose);
        }

        return new ChosenSpin(levers.NeverPops || levers.NeverFreeSpins ? Sparing(machine, random, stake, lines, levers, free) : machine.Draw(random, free), OutcomeSource.Drawn);
    }

    // The plain draw, drawn again while it would pop the jackpot, or award free spins to a spin that must not: a pop is about one
    // draw in a hundred thousand and free spins about one in a hundred, so this is the draw itself but for those outcomes.
    private static IReadOnlyList<short> Sparing(ISlotMachine machine, IRandomSource random, long stake, IReadOnlyList<int> lines, SpinLevers levers, bool free)
    {
        for (var draw = 0; draw < LosingDraws; draw++)
        {
            var symbols = machine.Draw(random, free);
            var outcome = machine.Evaluate(symbols, stake, lines);
            if (!(levers.NeverPops && outcome.Jackpot) && !(levers.NeverFreeSpins && outcome.FreeSpins > 0))
            {
                return symbols;
            }
        }

        throw new InvalidOperationException($"No spin of game {machine.GameId} that spares what its levers forbid in {LosingDraws} draws.");
    }

    private static IReadOnlyList<short> Losing(ISlotMachine machine, IRandomSource random, long stake, IReadOnlyList<int> lines, bool free)
    {
        for (var draw = 0; draw < LosingDraws; draw++)
        {
            // Nothing at all: no line, no pop, and for a big slot no free spin and no bonus round either.
            var symbols = machine.Draw(random, free);
            if (machine.Evaluate(symbols, stake, lines).IsBlank)
            {
                return symbols;
            }
        }

        throw new InvalidOperationException($"No spin of game {machine.GameId} that pays nothing in {LosingDraws} draws.");
    }
}
