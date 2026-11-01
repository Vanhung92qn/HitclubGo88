namespace Platform.GameHost.Tables;

/// <summary>
/// The share of a game's deals its bots give away, when it follows the people at the table (docs/THIET-KE-BOT-GAME-BAI.md §4.9,
/// part F; the owner 2026-10-31: "tự động hoặc chỉnh tỉ lệ"). The admin's number is the share of a person who has neither won
/// nor lost today: it falls to nothing as the person's net for the business day climbs to <see cref="AheadStakes"/> stakes of
/// the table, it rises to two and a half times itself as the net falls to <see cref="BehindStakes"/> below, and rounds lost
/// running — the third on — each add <see cref="PerLossRunning"/> points. Pure.
/// </summary>
internal static class GiveShare
{
    /// <summary>A person this many stakes ahead on the day is given nothing.</summary>
    public const int AheadStakes = 40;

    /// <summary>A person this many stakes behind on the day is given two and a half times the admin's share.</summary>
    public const int BehindStakes = 200;

    /// <summary>What each round lost running adds, from the third on, in points.</summary>
    public const int PerLossRunning = 5;

    /// <summary>The most that rounds lost running add, in points.</summary>
    public const int MostForLosses = 30;

    /// <summary>The most the share comes to by itself: the bots never simply stop playing.</summary>
    public const int MostPercent = 90;

    private const int LossesFree = 2;

    /// <summary>The chance that the deal is one the bots give away, 0 to 100.</summary>
    public static int PercentOf(DealGive give, long stake)
    {
        ArgumentNullException.ThrowIfNull(give);
        ArgumentOutOfRangeException.ThrowIfLessThan(stake, 1);
        if (!give.Auto || give.Percent <= 0)
        {
            return give.Percent;
        }

        var stakes = give.Net / stake;
        if (stakes >= AheadStakes)
        {
            return 0;
        }

        var share = stakes >= 0
            ? give.Percent * (AheadStakes - stakes) / AheadStakes
            : give.Percent + (give.Percent * 3 * Math.Min(-stakes, BehindStakes) / (2 * BehindStakes));
        var losses = Math.Min(MostForLosses, PerLossRunning * Math.Max(0, give.LostInARow - LossesFree));
        return (int)Math.Min(MostPercent, share + losses);
    }

    /// <summary>How many rounds a player's nets, oldest first, end by losing running.</summary>
    public static int LostInARow(IReadOnlyList<long> nets)
    {
        ArgumentNullException.ThrowIfNull(nets);
        var lost = 0;
        for (var at = nets.Count - 1; at >= 0 && nets[at] < 0; at--)
        {
            lost++;
        }

        return lost;
    }
}
