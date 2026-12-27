using Games.Slots.Cc30;

namespace Games.Slots.AnKheTraVang;

/// <summary>
/// The three free games the player chooses between once three Scatters land (9998_Info_2.png, "Đảo Vàng": three birds, each
/// offering so many spins at a multiplier drawn from its own band). The client draws the three buttons from its own art and sends
/// the one pressed (FreeSpinOptionCutscene9998b.js, <c>triggerFreeSpinOption</c>); the server answers how many spins it gave and
/// what one wild counts for (TutorialData9998b.json, <c>freeSpinOptionResult</c>: {"freeSpin": 12, "multiplier": 8} for the red
/// bird). How the multiplier is drawn inside the band is the server's: docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md §5.
/// </summary>
public static class AnKheTraVangFreeOptions
{
    /// <summary>The white bird: 37 free spins at ×2 to ×4 (Config9998b.js:95 FREE_OPTIONS.WHITE).</summary>
    public const int White = 1;

    /// <summary>The yellow bird: 20 free spins at ×4 to ×6.</summary>
    public const int Yellow = 2;

    /// <summary>The red bird: 12 free spins at ×6 to ×8.</summary>
    public const int Red = 3;

    /// <summary>The lowest multiplier any option can draw.</summary>
    public const int LeastMultiplier = 2;

    /// <summary>The options, in the order the client's three buttons stand.</summary>
    public static readonly IReadOnlyList<int> All = [White, Yellow, Red];

    /// <summary>How many free spins an option gives, and the multipliers it may draw; null for an option the game does not offer.</summary>
    public static (int Spins, IReadOnlyList<int> Multipliers)? Of(int option) => option switch
    {
        White => (37, new[] { 2, 3, 4 }),
        Yellow => (20, new[] { 4, 5, 6 }),
        Red => (12, new[] { 6, 7, 8 }),
        _ => null,
    };

    /// <summary>
    /// What the option gives: its spins, and one multiplier of its band drawn evenly. Evenly, and these bands, are what make the
    /// three worth the same within a few parts in a hundred, so the return does not turn on which bird the player presses
    /// (docs/cong/go88/THIET-KE-SLOT-AN-KHE-TRA-VANG.md §5).
    /// </summary>
    public static (int Spins, int Multiplier)? Draw(int option, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (Of(option) is not var (spins, multipliers))
        {
            return null;
        }

        return (spins, multipliers[random.NextBelow(multipliers.Count)]);
    }
}

/// <summary>
/// The mini game "Chim Thần Nhả Ngọc" (9998_Info_1.png): twelve coins hold three of each jackpot, and the player opens them one
/// at a time until three of one jackpot are out — that jackpot is won. The client knows only what has been opened, in the order it
/// was opened (TutorialData9998b.json, <c>miniGameMatrix</c> fills from its first slot however the player clicks) and fills the
/// rest itself with what is left (TableMiniGame9998b.js:75-112, which hard-codes three of each). So the coins are dealt as they
/// are opened, which is the same thing as shuffling twelve: drawing from what is left, without replacement.
/// </summary>
public static class AnKheTraVangMiniGame
{
    /// <summary>The coins on the board.</summary>
    public const int Coins = 12;

    /// <summary>How many of each jackpot the board holds.</summary>
    public const int OfEachTier = 3;

    /// <summary>How many of one jackpot win it.</summary>
    public const int ForJackpot = 3;

    /// <summary>The most coins a player opens: eight can come out two a jackpot, and the ninth must finish one.</summary>
    public const int MostPicks = ((ForJackpot - 1) * 4) + 1;

    /// <summary>The jackpot three of whose coins are out; null while none is.</summary>
    public static JackpotTier? Won(IReadOnlyList<short> picks)
    {
        ArgumentNullException.ThrowIfNull(picks);
        foreach (var tier in JackpotTiers.All)
        {
            if (Opened(picks, tier) >= ForJackpot)
            {
                return tier;
            }
        }

        return null;
    }

    /// <summary>How many of the jackpot's coins are out.</summary>
    public static int Opened(IReadOnlyList<short> picks, JackpotTier tier)
    {
        ArgumentNullException.ThrowIfNull(picks);
        var count = 0;
        foreach (var pick in picks)
        {
            if (pick == (short)tier)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// The coin the next pick turns over: one of those left, drawn evenly, so every jackpot is as likely as any other to be the
    /// one three of which come out first.
    /// </summary>
    /// <param name="picks">What is already out, in the order it came out.</param>
    /// <param name="forced">An operator's jackpot: its coins come out first, until it is won. Null for the plain draw.</param>
    public static short Next(IReadOnlyList<short> picks, IRandomSource random, JackpotTier? forced = null)
    {
        ArgumentNullException.ThrowIfNull(picks);
        ArgumentNullException.ThrowIfNull(random);
        if (picks.Count >= Coins || Won(picks) is not null)
        {
            throw new InvalidOperationException("The board is finished: no coin is left to turn over.");
        }

        if (forced is { } tier && Opened(picks, tier) < OfEachTier)
        {
            return (short)tier;
        }

        var left = 0;
        foreach (var candidate in JackpotTiers.All)
        {
            left += OfEachTier - Opened(picks, candidate);
        }

        var draw = random.NextBelow(left);
        foreach (var candidate in JackpotTiers.All)
        {
            draw -= OfEachTier - Opened(picks, candidate);
            if (draw < 0)
            {
                return (short)candidate;
            }
        }

        throw new InvalidOperationException("The board is finished: no coin is left to turn over.");
    }
}
