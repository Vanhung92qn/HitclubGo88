namespace Games.Slots.Tests;

/// <summary>
/// The jackpot of a line machine that pops at most once a spin, reckoned over the whole grid rather than line by line: the
/// machine's Evaluate pops on the first line of five jackpot symbols and pays every further such line as four of them
/// (ThanTaiClassicMachine.Evaluate). Line by line, a spin with two such lines would count two pops, so the chance of "a pop" would be the
/// average NUMBER of such lines, a little above the chance of at least one. Every cell is drawn on its own from its reel's
/// table, so only which rows of each reel hold the jackpot symbol matters: each reel has 2^rows such sets, each with its chance.
/// </summary>
internal static class PopReckoning
{
    /// <param name="lines">Each line's row on each reel; every line is played.</param>
    /// <param name="rows">The rows of a reel.</param>
    /// <param name="jackpotChance">The chance a cell of each reel holds the jackpot symbol.</param>
    /// <returns>
    /// <c>Pops</c>: the chance a spin shows at least one line of five jackpot symbols, which pops once. <c>FurtherLines</c>: how many
    /// such lines a spin shows beyond the first, on average; each pays its line as four jackpot symbols.
    /// </returns>
    public static (double Pops, double FurtherLines) Of(IReadOnlyList<IReadOnlyList<int>> lines, int rows, IReadOnlyList<double> jackpotChance)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(jackpotChance);
        var reels = jackpotChance.Count;
        var sets = 1 << rows;

        // The chance of each set of rows holding the symbol, on each reel.
        var chances = new double[reels][];
        for (var reel = 0; reel < reels; reel++)
        {
            chances[reel] = new double[sets];
            for (var set = 0; set < sets; set++)
            {
                var chance = 1.0;
                for (var row = 0; row < rows; row++)
                {
                    chance *= (set & (1 << row)) != 0 ? jackpotChance[reel] : 1 - jackpotChance[reel];
                }

                chances[reel][set] = chance;
            }
        }

        double pops = 0;
        double further = 0;
        var chosen = new int[reels];
        var grids = 1;
        for (var reel = 0; reel < reels; reel++)
        {
            grids *= sets;
        }

        for (var grid = 0; grid < grids; grid++)
        {
            var chance = 1.0;
            var rest = grid;
            for (var reel = 0; reel < reels; reel++)
            {
                chosen[reel] = rest % sets;
                rest /= sets;
                chance *= chances[reel][chosen[reel]];
            }

            var full = 0;
            foreach (var line in lines)
            {
                var all = true;
                for (var reel = 0; reel < reels && all; reel++)
                {
                    all = (chosen[reel] & (1 << line[reel])) != 0;
                }

                full += all ? 1 : 0;
            }

            if (full > 0)
            {
                pops += chance;
                further += chance * (full - 1);
            }
        }

        return (pops, further);
    }
}
