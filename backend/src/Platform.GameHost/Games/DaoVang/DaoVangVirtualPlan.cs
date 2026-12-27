using Games.DaoVang;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>
/// A turn a guest is shown finishing: never a session row, never a ledger entry. Only the ones that PAID are ever shown — the list is of
/// people who took money (the lead, 2026-12-27), so a drawn turn that hits a bomb simply shows nothing.
/// </summary>
/// <param name="At">When it finished.</param>
/// <param name="Factor">What it paid in hundredths of the stake, out of the game's own <see cref="Paytable"/>.</param>
internal sealed record DaoVangGuestWin(DaoVangGuest Guest, DateTimeOffset At, long Stake, int Mines, int Gold, long Paid, long Factor);

/// <summary>
/// Draws what Đào Vàng's guests are shown doing (docs/cong/go88/HOP-DONG-DAO-VANG.md §9). The game has no round, so its turn is a MINUTE of
/// the clock: in each minute a share of the guests plays one turn. Pure — the same minute and guests give the same turns on every host and
/// after a restart, from seeds derived from the minute (<see cref="Random"/>: no money depends on them).
/// </summary>
/// <remarks>
/// 🔴 A guest's turn is dug out honestly: it picks a bomb count and how many rocks of gold it means to take, then every rock is tested against
/// the board's real odds (<c>mines ÷ rocks left</c>). A turn that hits a bomb is shown nowhere, so what the list shows is exactly the
/// distribution a real player would see — a 15-bomb board paying 15 038× turns up about once in fifteen thousand turns, not because a table
/// says so but because the digging says so.
/// </remarks>
internal static class DaoVangVirtualPlan
{
    /// <summary>The slot a turn falls in: the game has no round, so a minute is its round.</summary>
    public static readonly TimeSpan Slot = TimeSpan.FromMinutes(1);

    /// <summary>How many of the guests play a turn in a minute, per cent, without bot settings (their <c>bet_percent</c> otherwise).</summary>
    public const int PlayChance = 80;

    private const ulong TurnSalt = 0x0607_D0A0_0000_0001UL;

    /// <summary>What a guest stakes: the chips the client's board adds up to, the middle ones most often.</summary>
    private static readonly (long Stake, int Weight)[] Stakes =
    [
        (1_000, 8), (2_000, 6), (5_000, 14), (10_000, 20), (20_000, 12), (50_000, 15),
        (100_000, 12), (200_000, 6), (500_000, 4), (1_000_000, 3),
    ];

    /// <summary>How many bombs it sets: the client's board opens on one, and few people go far past a handful.</summary>
    private static readonly (int Mines, int Weight)[] Mines =
    [
        (1, 14), (2, 18), (3, 20), (4, 14), (5, 10), (6, 7), (7, 5), (8, 4), (9, 3), (10, 2), (12, 2), (15, 1),
    ];

    /// <summary>How many rocks of gold it means to take before it takes the money — its plan, not its luck.</summary>
    private static readonly (int Gold, int Weight)[] Targets =
    [
        (1, 10), (2, 16), (3, 20), (4, 16), (5, 12), (6, 9), (7, 6), (8, 4), (9, 3), (10, 2), (12, 1), (15, 1),
    ];

    /// <summary>
    /// The turns the guests are shown finishing in the minute numbered <paramref name="minute"/> (whole minutes of Unix time), oldest first.
    /// </summary>
    /// <param name="playPercent">How many of them play a turn, per cent: the bot settings' share when given, else <see cref="PlayChance"/>.</param>
    public static IReadOnlyList<DaoVangGuestWin> ForMinute(long minute, IReadOnlyList<DaoVangGuest> guests, int playPercent = PlayChance)
    {
        ArgumentNullException.ThrowIfNull(guests);
        var opens = DateTimeOffset.FromUnixTimeSeconds(minute * (long)Slot.TotalSeconds);
        var wins = new List<DaoVangGuestWin>();
        foreach (var guest in guests)
        {
            var random = new Random(Seed(minute, guest.PlayerId));
            if (random.Next(100) >= playPercent)
            {
                continue;
            }

            var stake = Pick(Stakes, random);
            var mines = Pick(Mines, random);
            var at = opens + (Slot * random.NextDouble());
            if (Dig(mines, Pick(Targets, random), random) is not { } gold)
            {
                continue;
            }

            wins.Add(new DaoVangGuestWin(guest, at, stake, mines, gold, Paytable.Paid(stake, mines, gold), Paytable.FactorOf(mines, gold)));
        }

        return [.. wins.OrderBy(win => win.At).ThenBy(win => win.Guest.PlayerId)];
    }

    /// <summary>
    /// The rocks of gold the turn actually took: <paramref name="target"/>, or null when a rock it broke was a bomb. Every rock is drawn at the
    /// board's own odds — <c>mines</c> bombs among the rocks still unbroken.
    /// </summary>
    private static int? Dig(int mines, int target, Random random)
    {
        var wanted = Math.Min(target, Board.GoldOf(mines));
        for (var broken = 0; broken < wanted; broken++)
        {
            if (random.Next(Board.Cells - broken) < mines)
            {
                return null;
            }
        }

        return wanted;
    }

    private static T Pick<T>((T Value, int Weight)[] table, Random random)
    {
        var roll = random.Next(table.Sum(entry => entry.Weight));
        foreach (var (value, weight) in table)
        {
            if (roll < weight)
            {
                return value;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("A weight table adds up to more than its weights.");
    }

    private static int Seed(long minute, long playerId) =>
        (int)(BotPresence.Mix(BotPresence.Mix((ulong)minute ^ TurnSalt) ^ (ulong)playerId) & int.MaxValue);
}
