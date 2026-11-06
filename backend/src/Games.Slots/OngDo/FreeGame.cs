using Games.Slots.Cc30;

namespace Games.Slots.OngDo;

/// <summary>A cell an operator's jackpot sends into the free game's ribbon: the free spin it enters at (1 for the first), and the cell.</summary>
public readonly record struct PlannedCell(int Spin, BonusCell Cell);

/// <summary>
/// An operator's jackpot in a free game (docs/THIET-KE-SLOT-CC30.md §16.2 OD6, Cách A): its words sit in cells nobody has seen yet —
/// the fresh ribbon the free game opens with, and cells still to enter — so that at one free spin they lie over these reels, whose
/// Scatters take them all at once. Nothing the player was shown ever changes.
/// </summary>
/// <param name="Tier">The jackpot: GRAND gathers four words, MAJOR three.</param>
/// <param name="Spin">The free spin it pops at, 1 for the first.</param>
/// <param name="Reels">The reels its words lie over at that spin, ascending.</param>
/// <param name="Entering">Its words not in the fresh ribbon: each enters at its spin, before <see cref="Spin"/>.</param>
public sealed record JackpotPlan(JackpotTier Tier, int Spin, IReadOnlyList<int> Reels, IReadOnlyList<PlannedCell> Entering);

/// <summary>A free game between its spins (docs/HOP-DONG-SLOT-CC30.md §18.5).</summary>
/// <param name="Roll">The free game's ribbon as its last spin left it; at the start the fresh one the paid spin sent (<c>nxbro</c>).</param>
/// <param name="Left">Free spins left (<c>fRe</c>).</param>
/// <param name="Total">Free spins won in all (<c>fta</c>): the paid spin's, and every +2 since.</param>
/// <param name="Played">Free spins played.</param>
/// <param name="WonCoins">What the free spins won so far, in coins, without a jackpot (<c>fa</c> ÷ coin).</param>
/// <param name="Plan">An operator's jackpot still to pop; null for none.</param>
public sealed record OngDoFreeGame(BonusRoll Roll, int Left, int Total, int Played, long WonCoins, JackpotPlan? Plan);

/// <summary>A free spin played: the spin, and the free game after it.</summary>
public sealed record FreeSpinPlayed(OngDoSpin Spin, OngDoFreeGame After);

/// <summary>
/// Ông Đồ's free game (IMG 2; §18.5): every reel open, a fresh ribbon of 400 to 1000 coins sliding one cell a spin, +2 spins for
/// each gold taken. Its jackpots, like the paid spins', gather in one spin: a free game keeps no words from spin to spin.
/// </summary>
public static class FreeGame
{
    /// <summary>The free spins within which an operator's jackpot pops: one of the first ten, drawn.</summary>
    public const int PlanWithin = 10;

    /// <summary>The free game a paid spin opens with these free spins: its ribbon fresh from the free tables.</summary>
    public static OngDoFreeGame Open(int spins, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spins);
        return new OngDoFreeGame(OngDoSpin.DrawRoll(free: true, random), spins, spins, 0, 0, null);
    }

    /// <summary>
    /// The free game an operator's order opens, popping <paramref name="tier"/> (OD6). Its ribbon is drawn fresh as any other; then
    /// the free spin it pops at (one of the first ten), the reels its words lie over (uniformly), which word over which reel (a
    /// shuffle), and each word's coins. A word whose cell is in the fresh ribbon replaces that cell before anyone sees it; the others
    /// enter at their spins.
    /// </summary>
    public static OngDoFreeGame OpenWith(int spins, JackpotTier tier, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spins);
        ArgumentNullException.ThrowIfNull(random);
        var roll = OngDoSpin.DrawRoll(free: true, random).Cells.ToArray();
        var at = 1 + random.NextBelow(Math.Min(spins, PlanWithin));
        var reels = Shuffled([1, 2, 3, 4, 5], random).Take(Glyphs.WordsOf(tier).Count).Order().ToArray();
        var words = Shuffled(Glyphs.WordsOf(tier), random);
        var entering = new List<PlannedCell>();
        for (var index = 0; index < reels.Length; index++)
        {
            var cell = BonusCell.Word(words[index], OngDoOdds.FreeCredits.Draw(random));

            // After `at` slides the cell over reel r is the free game's (at + r)-th: the fresh ribbon's up to 6, then the cell that
            // entered at spin (at + r − 6) — always before the spin it pops at.
            var place = at + reels[index];
            if (place < BonusRoll.Length)
            {
                roll[place] = cell;
            }
            else
            {
                entering.Add(new PlannedCell(place - (BonusRoll.Length - 1), cell));
            }
        }

        return new OngDoFreeGame(new BonusRoll(roll), spins, spins, 0, 0, new JackpotPlan(tier, at, reels, [.. entering.OrderBy(cell => cell.Spin)]));
    }

    /// <summary>
    /// A free spin as drawn: the cell entering the ribbon (the plan's, if one enters now, else drawn), then the cells — at the plan's
    /// spin its reels take a Scatter for sure.
    /// </summary>
    public static FreeSpinPlayed Spin(OngDoFreeGame game, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(random);
        if (game.Left < 1)
        {
            throw new InvalidOperationException("A free game without a spin left plays no more.");
        }

        var spin = game.Played + 1;
        var planned = game.Plan?.Entering.Where(cell => cell.Spin == spin).Select(cell => (BonusCell?)cell.Cell).FirstOrDefault();
        var entering = planned ?? OngDoSpin.DrawEntering(free: true, random);
        var forced = game.Plan is { } plan && plan.Spin == spin ? plan.Reels : null;
        return Play(game, entering, OngDoSpin.DrawCells(free: true, forced?.ToArray(), random));
    }

    /// <summary>
    /// A free spin of these cells, <paramref name="entering"/> entering the ribbon. Pure: what the recorded sessions are read with. The
    /// spin's words gather a jackpot or not by themselves: nothing a spin took counts at the next.
    /// </summary>
    public static FreeSpinPlayed Play(OngDoFreeGame game, BonusCell entering, IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.Left < 1)
        {
            throw new InvalidOperationException("A free game without a spin left plays no more.");
        }

        var spin = OngDoSpin.Read(matrix, game.Roll.Slide(entering), free: true);
        var played = game.Played + 1;
        var plan = game.Plan;
        if (plan is not null && plan.Spin == played && spin.Jackpot != plan.Tier)
        {
            throw new InvalidOperationException($"Free spin {played} was to pop {plan.Tier}; its cells gather {spin.Jackpot?.ToString() ?? "nothing"}.");
        }

        // Popped: at its spin, or earlier as drawn — the order wanted it once, so the rest of the plan goes. The cells it was still to
        // send in are drawn instead: nobody has seen them.
        if (plan is not null && spin.Jackpot == plan.Tier)
        {
            plan = null;
        }

        var after = new OngDoFreeGame(
            spin.Roll,
            checked(game.Left - 1 + spin.FreeSpinsWon),
            checked(game.Total + spin.FreeSpinsWon),
            played,
            checked(game.WonCoins + spin.WonCoins),
            plan);
        return new FreeSpinPlayed(spin, after);
    }

    // A Fisher–Yates shuffle from the last place down, each place drawn once.
    private static T[] Shuffled<T>(IReadOnlyList<T> items, IRandomSource random)
    {
        var shuffled = items.ToArray();
        for (var at = shuffled.Length - 1; at > 0; at--)
        {
            var other = random.NextBelow(at + 1);
            (shuffled[at], shuffled[other]) = (shuffled[other], shuffled[at]);
        }

        return shuffled;
    }
}
