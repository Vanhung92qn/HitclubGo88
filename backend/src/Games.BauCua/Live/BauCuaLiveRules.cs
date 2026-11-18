using Platform.Core.Live;

namespace Games.BauCua.Live;

/// <summary>
/// The rules of Bầu Cua Live (gid 323, the C5 "Bầu Cua Techplay" table; docs/THIET-KE-BAU-CUA-LIVE.md §3): six gates, one per animal; a
/// bet on an animal returns 2×/3×/4× its stake, the stake included, when the Dealer's three dice show it once/twice/three times, and
/// nothing otherwise — the family's <see cref="Paytable"/>, which the page's own rules say (its guide image: "Tiền thắng = Tiền cược
/// x2(3,4) nếu ra 1(2,3) xí ngầu"). The Dealer's "super win" multipliers are not paid (the owner's choice of 2026-11-13: the round mirror
/// does not keep them). No rake, no gates a player may not mix. Pure: the result comes from the Dealer.
/// </summary>
public sealed class BauCuaLiveRules : ILiveRules
{
    /// <summary>The client's gid of Bầu Cua Live (c5-baucua-livestream r007/C5BCLConfig.ts:43).</summary>
    public const short Id = 323;

    /// <summary>
    /// The limits the owner approved on 2026-11-13: the smallest chip the page shows (10K) at least and in whole steps of it — every bet the
    /// page can make is one (r000/C5BCLDataManager.ts:110, r005/C5BCLChipController.ts:90-101) —, 500 million a gate, as the page itself
    /// stops and says ("Cược tối đa 500M/cửa": r005/C5BCLTableManager.ts:81, r005/C5BCLNoti.ts:66), and six of those a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } = new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 3_000_000_000);

    public short GameId => Id;

    public IReadOnlyList<short> Gates { get; } = [.. BauCuaLiveAnimals.All.Select(BauCuaLiveAnimals.GateOf)];

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (BauCuaLiveAnimals.DiceOf(resultRaw) is not { } dice)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(BauCuaLiveAnimals.All.Count);
        foreach (var animal in BauCuaLiveAnimals.All)
        {
            returns[BauCuaLiveAnimals.GateOf(animal)] = Paytable.ReturnMultiple(animal, dice) * LiveSettlement.BasisPoints;
        }

        return returns;
    }

    /// <summary>The animal's name, as the page and the family's other versions say it in the history (HistoryRounds.BauCuaAnimal).</summary>
    public string GateWords(short gate) =>
        BauCuaLiveAnimals.TryAnimalOfGate(gate, out var animal) ? BauCuaLiveAnimals.WordOf(animal) : $"Cửa {gate}";

    /// <summary>
    /// The three animals in the Dealer's order, joined by a comma with no space — as the family's other versions write their result in the
    /// profile history (HistoryRounds.cs: BauCuaAsync) and as the page's bet history does (r002/C5BCLHistoryBetItemView_2.ts:130-132).
    /// A result these rules cannot read is said as it is.
    /// </summary>
    public string ResultWords(string resultRaw)
    {
        if (BauCuaLiveAnimals.DiceOf(resultRaw) is not { } dice)
        {
            return resultRaw;
        }

        return string.Join(',', BauCuaLiveAnimals.WordOf(dice.First), BauCuaLiveAnimals.WordOf(dice.Second), BauCuaLiveAnimals.WordOf(dice.Third));
    }
}
