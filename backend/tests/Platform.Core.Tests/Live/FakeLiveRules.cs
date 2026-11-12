using Platform.Core.Live;

namespace Platform.Core.Tests.Live;

/// <summary>
/// The least live game there is, for the core's tests only (docs/THIET-KE-LIVE.md §5.12): three gates — A at 1 : 0.95, B at 1 : 1,
/// a Tie at 8 : 1 that pushes A and B — and a Dealer result string of "A", "B" or "T". Not a game of the nine: those are the game
/// lanes'.
/// </summary>
internal sealed class FakeLiveRules : ILiveRules
{
    public const short A = 1;
    public const short B = 2;
    public const short Tie = 3;

    public static readonly short[] Gates3 = [A, B, Tie];

    public short GameId { get; init; } = 305;

    public IReadOnlyList<short> Gates => Gates3;

    public LiveStakeLimits Limits { get; init; } = new(LeastBet: 1_000, StakeUnit: 1_000, MostPerGate: 1_000_000, MostPerRound: 1_500_000);

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [[A, B]];

    public int RakeBp { get; init; }

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => resultRaw switch
    {
        "A" => new Dictionary<short, int> { [A] = 19_500, [B] = 0, [Tie] = 0 },
        "B" => new Dictionary<short, int> { [A] = 0, [B] = 20_000, [Tie] = 0 },
        "T" => new Dictionary<short, int> { [A] = 10_000, [B] = 10_000, [Tie] = 90_000 },
        _ => null,
    };

    public string GateWords(short gate) => gate switch { A => "A", B => "B", Tie => "Hoà", _ => "?" };

    public string ResultWords(string resultRaw) => resultRaw;
}
