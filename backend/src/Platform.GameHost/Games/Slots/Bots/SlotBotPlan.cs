using Games.Slots;
using Platform.GameHost.Games.Bots;

namespace Platform.GameHost.Games.Slots.Bots;

/// <summary>
/// How bots spin one pool of a slot: a mini slot (docs/THIET-KE-MINI-SLOT.md §12), a big slot (docs/THIET-KE-SLOT-LON.md §19, BS1).
/// </summary>
/// <param name="Lines">Every line of the version, as a player's default spin plays them.</param>
/// <param name="PeakEvery">One bot's spin of this pool so often at the evening peak; the day's curve thins it.</param>
/// <param name="Contribution">What each bot's spin puts in the jackpot, so that the bots grow it by the plan's share of its seed a day.</param>
internal sealed record SlotBotPool(short GameId, long Stake, IReadOnlyList<int> Lines, long TotalBet, TimeSpan PeakEvery, long Contribution);

/// <summary>
/// The owner's numbers for the bots of the mini slots (approved 2026-11-05): a light hand, a few players now and then, and a
/// jackpot that grows 3% of its seed a day all the same, its share taken out of what the house keeps of the bots' bets. Each
/// pool's spins follow the day's curve of every other bot (<see cref="BotAudience.OfDay"/>), from about a quarter of the peak
/// at dawn to the whole of it at 21–22h. A bot never pops the jackpot (owner, 2026-11-05): only a player does, by the draw or
/// by an operator's order.
/// </summary>
internal static class SlotBotPlan
{
    /// <summary>The growth the bots give a jackpot, in parts of ten thousand of its seed a day: the owner's 3%.</summary>
    public const int GrowthBpPerDay = 300;

    /// <summary>
    /// A bot's spin at the peak, by the stake's place among the version's: the cheapest the most often. Three places were enough until
    /// Mèo Tài Lộc (605), whose client offers five (docs/cong/go88/HOP-DONG-SLOT-LON.md §6.5); the two new ones carry the same growth on,
    /// and no version of three stakes ever reaches them.
    /// </summary>
    private static readonly TimeSpan[] PeakEveryByStake =
        [TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(90), TimeSpan.FromSeconds(240), TimeSpan.FromSeconds(600), TimeSpan.FromSeconds(1500)];

    /// <summary>
    /// The day's curve summed over a whole day, in seconds at the peak: a pool's spins a day are this over its
    /// <see cref="SlotBotPool.PeakEvery"/>. The curve is the zone's local hour, the same every day (no daylight saving here).
    /// </summary>
    public static long PeakSecondsADay(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var midnight = new DateTimeOffset(2026, 1, 1, 0, 0, 0, zone.GetUtcOffset(new DateTime(2026, 1, 1)));
        var sum = 0.0;
        for (var minute = 0; minute < 24 * 60; minute++)
        {
            sum += BotAudience.OfDay(midnight.AddMinutes(minute + 0.5), zone) * 60;
        }

        return (long)Math.Round(sum);
    }

    /// <summary>
    /// The plan of one pool. Throws when the owner's growth would need a bot's spin to put more in the jackpot than it bets:
    /// a plan the ledger would refuse is refused before any bot spins (CLAUDE.md rule 16).
    /// </summary>
    public static SlotBotPool For(ISlotMachine machine, long stake, long seed, long peakSecondsADay)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seed);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(peakSecondsADay);
        var place = machine.Stakes.ToList().IndexOf(stake);
        if (place is < 0 || place >= PeakEveryByStake.Length)
        {
            throw new ArgumentException($"Stake {stake} is not one of game {machine.GameId}'s, or its place is past the plan's.", nameof(stake));
        }

        int[] lines = [.. Enumerable.Range(0, machine.Lines.Count)];
        var totalBet = machine.TotalBet(stake, lines) ?? throw new InvalidOperationException($"Game {machine.GameId} takes no spin of {stake} on every line.");
        var peakEvery = PeakEveryByStake[place];
        var peakEverySeconds = (long)peakEvery.TotalSeconds;

        // Whole coins (CLAUDE.md rule 8): seed × growth a day ÷ spins a day, with spins a day = peak seconds ÷ seconds a spin.
        var contribution = Divide(checked(seed * GrowthBpPerDay * peakEverySeconds), checked((long)PayRates.Scale * peakSecondsADay));
        if (contribution < 1 || contribution > totalBet)
        {
            throw new InvalidOperationException(
                $"A bot's spin of game {machine.GameId} at {stake} would put {contribution} in its jackpot of a bet of {totalBet}: the growth of {GrowthBpPerDay} a day needs spins more often.");
        }

        return new SlotBotPool(machine.GameId, stake, lines, totalBet, peakEvery, contribution);
    }

    /// <summary>A whole share, rounded half up: no fraction of a coin is ever asked for.</summary>
    private static long Divide(long numerator, long denominator) => (numerator + (denominator / 2)) / denominator;
}
