using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// Everything a round's plan bets in a room of the virtual table (<see cref="XocDiaVirtualTable.Planned"/>): its seated guests'
/// clicks, its crowd's money by gate, the guests who stand, and every guest's name.
/// </summary>
internal sealed record XocDiaPlannedBets(
    IReadOnlyList<PlacedBet> Guests,
    IReadOnlyDictionary<int, long> Crowd,
    IReadOnlyList<XocDiaGuest> Standing,
    IReadOnlyDictionary<long, string> Names)
{
    public static readonly XocDiaPlannedBets None = new([], new Dictionary<int, long>(), [], new Dictionary<long, string>());
}

/// <summary>
/// Who a jackpot room's round shares a pop to on each gate, and what the virtual table staked in it (docs/THIET-KE-HU.md
/// model A — LAB ONLY; the shares go to names, never to a wallet): the seated guests by their clicks on the gate, and the
/// crowd's money on it under up to <see cref="CrowdNamesAGate"/> of the guests who stand — the hidden players the client
/// flies the crowd's chips from — each by a weight drawn from the round, the gate and its id, in whole thousands (the
/// smallest chip). Pure: the same plan gives the same names on every host.
/// </summary>
internal static class XocDiaJackpotNames
{
    /// <summary>The most standing guests one gate's crowd money is put under.</summary>
    public const int CrowdNamesAGate = 20;

    /// <summary>The crowd's money is put under names in whole thousands: the client's smallest chip.</summary>
    public const long Unit = 1_000;

    /// <summary>What <paramref name="planned"/> staked, and on each of the room's <paramref name="gates"/> its names, under the version's <paramref name="salt"/>.</summary>
    public static JackpotClose Of(long roundId, ulong salt, XocDiaPlannedBets planned, int gates)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(gates);
        var staked = planned.Guests.Sum(click => click.Amount) + planned.Crowd.Values.Sum();
        var byGate = new Dictionary<int, IReadOnlyList<JackpotStake>>(gates);
        for (var gate = 0; gate < gates; gate++)
        {
            List<JackpotStake> names =
            [
                .. planned.Guests
                    .Where(click => click.GateId == gate && planned.Names.ContainsKey(click.PlayerId))
                    .GroupBy(click => click.PlayerId)
                    .Select(guest => new JackpotStake(guest.Key, planned.Names[guest.Key], guest.Sum(click => click.Amount))),
            ];
            if (planned.Crowd.TryGetValue(gate, out var money) && money > 0)
            {
                names.AddRange(Spread(roundId, salt, gate, money, planned.Standing));
            }

            byGate[gate] = names;
        }

        return new JackpotClose(staked, byGate);
    }

    // The crowd's money on `gate` under the standing guests the round and the gate pick: one unit each first, the rest by
    // their weights (1 to 5), floored to units, and what is left — less than the names' count of units, and the coins below
    // a unit — to the first. Nobody standing: nobody is named for it.
    private static IEnumerable<JackpotStake> Spread(long roundId, ulong salt, int gate, long money, IReadOnlyList<XocDiaGuest> standing)
    {
        var round = BotPresence.Mix(BotPresence.Mix((ulong)roundId ^ salt) ^ (ulong)(gate + 1));
        var units = money / Unit;
        var count = (int)Math.Min(Math.Min(standing.Count, CrowdNamesAGate), Math.Max(1, units));
        var picked = standing.OrderBy(guest => BotPresence.Mix(round ^ (ulong)guest.PlayerId)).ThenBy(guest => guest.PlayerId).Take(count).ToList();
        if (picked.Count == 0)
        {
            yield break;
        }

        var weights = picked.Select(guest => 1 + ((BotPresence.Mix(round ^ ~(ulong)guest.PlayerId) % 4_000) / 1_000.0)).ToList();
        var spare = Math.Max(0, units - picked.Count);
        var total = weights.Sum();
        var amounts = weights.Select(weight => (units >= picked.Count ? Unit : 0) + ((long)Math.Floor(spare * weight / total) * Unit)).ToList();
        amounts[0] += money - amounts.Sum();
        for (var k = 0; k < picked.Count; k++)
        {
            if (amounts[k] > 0)
            {
                yield return new JackpotStake(picked[k].PlayerId, picked[k].DisplayName, amounts[k]);
            }
        }
    }
}
