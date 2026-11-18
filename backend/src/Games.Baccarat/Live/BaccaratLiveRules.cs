using Platform.Core.Live;

namespace Games.Baccarat.Live;

/// <summary>
/// The rules of Baccarat Live (gid 324, the C5 table 77778; docs/THIET-KE-BACCARAT-LIVE.md §3): the family's five gates, paid as the page
/// shows and as the upstream pays — what a winning stake comes back as, the stake included ("Tỷ lệ thanh toán đã bao gồm tiền cược", the
/// rules image): Player 2, Banker 1.95, Tie 10, each pair 13 (the page's own ratios, r001/C5BCRL_Define.ts:198-204, sent back to it in
/// its CONFIG's <c>entries_ratio</c> from <see cref="ListedReturns"/>; the 109 and 118 frames of the live capture show the upstream
/// paying × 2, × 1.95, × 13). A tie gives the Player and Banker stakes back. No rake, no gates a player may not mix (the page forbids
/// none). The owner's choices of 2026-11-17 (Q1, Q4). Pure: the round comes from the Dealer, read by <see cref="BaccaratLiveResult"/>.
/// <para>
/// The table's jackpot is real (the owner, 2026-11-17: "3 game trước sao thì mấy game còn lại như thế" — as 305 and 306): the core pops it
/// only when the upstream says so (its 104's <c>isJackpot</c>) and shares the pool on the gates <see cref="PoppedGates"/> names, by stake.
/// The pool is the amount at the round's RESULT (<see cref="PoolSource"/> = <see cref="LiveJackpotPoolSource.ResultAmount"/>) — the
/// progressive meter frozen at the lock, not the ticking open meter (the C5 jackpot's step B1; the lead, 2026-11-17).
/// </para>
/// </summary>
public sealed class BaccaratLiveRules : ILiveRules, ILiveJackpotRules
{
    /// <summary>The client's gid of Baccarat Live (r001/C5BCRL_Define.ts:96, <c>BRAND_GAME_ID</c>).</summary>
    public const short Id = 324;

    /// <summary>The ten-thousandths a stake comes back as when its gate WINS — what the page lists, "1:" + N.</summary>
    public static IReadOnlyDictionary<Gate, int> ListedReturns { get; } = new Dictionary<Gate, int>
    {
        [Gate.Player] = 20_000,
        [Gate.Banker] = 19_500,
        [Gate.Tie] = 100_000,
        [Gate.PlayerPair] = 130_000,
        [Gate.BankerPair] = 130_000,
    };

    /// <summary>
    /// The limits the owner approved on 2026-11-17 (Q4): the page's smallest chip (10K) at least and in whole steps of it — every bet the
    /// page can make is one (r000/C5_BaccaratLiveController.ts:236) —, 500 million a gate, as the page itself stops and says ("Bạn không
    /// thể cược quá 500M một cửa!": r000/C5_BaccaratLiveBetButton.ts:78, r000/C5_BaccaratLiveController.ts:769-773), and five of those a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 2_500_000_000);

    public short GameId => Id;

    public IReadOnlyList<short> Gates { get; } = [.. BaccaratLiveGates.All.Select(BaccaratLiveGates.Stored)];

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (BaccaratLiveResult.TryRead(resultRaw) is not { } result)
        {
            return null;
        }

        var outcome = result.Outcome;
        var returns = new Dictionary<short, int>(BaccaratLiveGates.All.Count);
        foreach (var gate in BaccaratLiveGates.All)
        {
            returns[BaccaratLiveGates.Stored(gate)] = ReturnOf(gate, outcome);
        }

        return returns;
    }

    /// <summary>What a stake on <paramref name="gate"/> comes back as under <paramref name="outcome"/>, in ten-thousandths; 0 when it loses.</summary>
    public static int ReturnOf(Gate gate, OutcomeClass outcome) => gate switch
    {
        Gate.Player => outcome.Winner switch
        {
            Winner.Player => ListedReturns[Gate.Player],
            Winner.Tie => LiveSettlement.BasisPoints,
            _ => 0,
        },
        Gate.Banker => outcome.Winner switch
        {
            Winner.Banker => ListedReturns[Gate.Banker],
            Winner.Tie => LiveSettlement.BasisPoints,
            _ => 0,
        },
        Gate.Tie => outcome.Winner == Winner.Tie ? ListedReturns[Gate.Tie] : 0,
        Gate.PlayerPair => outcome.PlayerPair ? ListedReturns[Gate.PlayerPair] : 0,
        Gate.BankerPair => outcome.BankerPair ? ListedReturns[Gate.BankerPair] : 0,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>
    /// The gate the table's jackpot pops on under the Dealer's <paramref name="resultRaw"/>: the WINNING side's — Player's or Banker's —,
    /// when it opened on a king and a nine of one suit (the rules image content_helpinfo_2.png: "một bên thắng tự nhiên bằng K + 9 đồng
    /// hoa"; a tie is not one); empty otherwise; null when the string is not a Baccarat Live result. The upstream shares a pop on that gate
    /// alone, by stake (its 118 of a pop in the live capture: every winner's <c>winAmount − winJpAmount</c> is twice its Player stake).
    /// Baccarat has no slot: <paramref name="jackpotRaw"/> says nothing here and is not read.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw)
    {
        if (BaccaratLiveResult.TryRead(resultRaw) is not { } result)
        {
            return null;
        }

        return result.WinsOnKingAndNine
            ? [BaccaratLiveGates.Stored(result.Coup.Winner == Winner.Player ? Gate.Player : Gate.Banker)]
            : [];
    }

    /// <summary>The pool is the amount at the round's result (the 104's jackpotAmount, kept as jackpot_amount_at_result) — a progressive meter, not the open meter.</summary>
    public LiveJackpotPoolSource PoolSource => LiveJackpotPoolSource.ResultAmount;

    /// <summary>The gate's name in the player's history; a number no gate has is said as it is.</summary>
    public string GateWords(short gate) =>
        BaccaratLiveGates.TryOfStored(gate, out var known) ? BaccaratLiveGates.Word(known) : $"Cửa {gate}";

    /// <summary>
    /// The gates the round won, joined by ", " — as the family's other version writes its result in the profile history (Kim Tài:
    /// HistoryRounds.BaccaratAsync), e.g. "Cái, Con Đôi". A result these rules cannot read is said as it is.
    /// </summary>
    public string ResultWords(string resultRaw) =>
        BaccaratLiveResult.TryRead(resultRaw) is { } result
            ? string.Join(", ", result.WinningGates.Select(BaccaratLiveGates.Word))
            : resultRaw;
}
