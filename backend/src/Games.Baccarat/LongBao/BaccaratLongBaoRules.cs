using Platform.Core.Live;

namespace Games.Baccarat.LongBao;

/// <summary>
/// The rules of Baccarat Long Bảo (gid 328, the C5 table 77779; docs/THIET-KE-BACCARAT-LONG-BAO.md §3): nine gates, paid as the page's rules
/// image says — what a winning stake comes back as, the stake included ("1 ăn N", content_helpinfo_1.png "TRẢ THƯỞNG"): Player 2, Banker 1.95,
/// Tie 9 (a tie gives the Player and Banker stakes back), each pair 12, either pair 6, a perfect pair 25 on one hand and 200 on both, the
/// Dragon Bonus 2 on a natural win and 2/3/5/7/11/31 for a win by 4/5/6/7/8/9 points, its stake back on a natural tie. The upstream pays the
/// same (the captures of 2026-11-17 and 2026-11-18, each of these seen); its lightning ("Siêu thắng lớn") is never paid (the owner, Q2). No rake, no gates a player may not mix. The
/// owner's choices of 2026-11-18 (Q1–Q4). Pure: the round comes from the Dealer, read by <see cref="BaccaratLongBaoResult"/>.
/// </summary>
public sealed class BaccaratLongBaoRules : ILiveRules, ILiveResultDiagnosis
{
    /// <summary>The client's gid of Baccarat Long Bảo (r001/C5BCRLLB_Define.ts:100, <c>BRAND_GAME_ID</c>; base Define.ts:418).</summary>
    public const short Id = 328;

    /// <summary>
    /// The ten-thousandths a stake comes back as when its gate WINS, for the five gates the page prints from its CONFIG's
    /// <c>entries_ratio</c> ("1:" + N, r000/C5_BaccaratLiveLongBaoController.ts:310-326). The bundle's own default is Baccarat Live's (Tie 10,
    /// pairs 13: r001/C5BCRLLB_Define.ts:196-202) — wrong for this table, so the CONFIG must send these.
    /// </summary>
    public static IReadOnlyDictionary<BaccaratLongBaoGate, int> ListedReturns { get; } = new Dictionary<BaccaratLongBaoGate, int>
    {
        [BaccaratLongBaoGate.Player] = 20_000,
        [BaccaratLongBaoGate.Banker] = 19_500,
        [BaccaratLongBaoGate.Tie] = 90_000,
        [BaccaratLongBaoGate.PlayerPair] = 120_000,
        [BaccaratLongBaoGate.BankerPair] = 120_000,
    };

    /// <summary>A stake back: a tie's Player and Banker, a natural tie's Dragon Bonus.</summary>
    public const int Refund = LiveSettlement.BasisPoints;

    /// <summary>
    /// The limits the owner approved on 2026-11-18 (Q4): the page's smallest chip (10K) at least and in whole steps of it (every bet the page
    /// can make is one: r000/C5_BaccaratLiveLongBaoController.ts:220), 500 million a gate, as the page stops and says ("Bạn không thể cược quá
    /// 500M một cửa!": r000/C5_BaccaratLiveLongBaoBetButton.ts:131), and nine of those a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 4_500_000_000);

    public short GameId => Id;

    public IReadOnlyList<short> Gates { get; } = [.. BaccaratLongBaoGates.All.Select(BaccaratLongBaoGates.Stored)];

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (BaccaratLongBaoResult.TryRead(resultRaw) is not { } result)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(BaccaratLongBaoGates.All.Count);
        foreach (var gate in BaccaratLongBaoGates.All)
        {
            returns[BaccaratLongBaoGates.Stored(gate)] = ReturnOf(gate, result.Outcome);
        }

        return returns;
    }

    /// <summary>
    /// Why the Dealer's <paramref name="resultRaw"/> is no result this game pays on — its round refunded in full by the core —, or null when it
    /// is one (docs/THIET-KE-BACCARAT-LONG-BAO.md §3.5, the owner's Q3 of 2026-11-18: an admin reviews what went wrong with which round).
    /// <see cref="Returns"/> is null exactly when this is not.
    /// </summary>
    public static BaccaratLongBaoProblem? Diagnose(string resultRaw) => BaccaratLongBaoResult.Diagnose(resultRaw);

    /// <summary>
    /// <see cref="Diagnose(string)"/> as the core asks it (live-core-12, docs/HUONG-DAN-VIET-GAME-LIVE.md §2.14): when it freezes our round of a
    /// Dealer result these rules cannot read, it logs the problem's code and detail after its COMMIT — the same code, words and detail.
    /// </summary>
    LiveResultProblem? ILiveResultDiagnosis.Diagnose(string resultRaw) =>
        Diagnose(resultRaw) is { } problem ? new LiveResultProblem(problem.Code, problem.Words, problem.Detail) : null;

    /// <summary>What a stake on <paramref name="gate"/> comes back as under <paramref name="outcome"/>, in ten-thousandths; 0 when it loses.</summary>
    public static int ReturnOf(BaccaratLongBaoGate gate, BaccaratLongBaoOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        return gate switch
        {
            BaccaratLongBaoGate.Player => outcome.Winner switch
            {
                Winner.Player => ListedReturns[BaccaratLongBaoGate.Player],
                Winner.Tie => Refund,
                _ => 0,
            },
            BaccaratLongBaoGate.Banker => outcome.Winner switch
            {
                Winner.Banker => ListedReturns[BaccaratLongBaoGate.Banker],
                Winner.Tie => Refund,
                _ => 0,
            },
            BaccaratLongBaoGate.Tie => outcome.Winner == Winner.Tie ? ListedReturns[BaccaratLongBaoGate.Tie] : 0,
            BaccaratLongBaoGate.PlayerPair => outcome.PlayerPair ? ListedReturns[BaccaratLongBaoGate.PlayerPair] : 0,
            BaccaratLongBaoGate.BankerPair => outcome.BankerPair ? ListedReturns[BaccaratLongBaoGate.BankerPair] : 0,
            BaccaratLongBaoGate.EitherPair => outcome.EitherPair ? 60_000 : 0,
            BaccaratLongBaoGate.PerfectPair => outcome.PerfectPairs switch
            {
                1 => 250_000,
                2 => 2_000_000,
                _ => 0,
            },
            BaccaratLongBaoGate.PlayerDragon => DragonReturn(Winner.Player, outcome),
            BaccaratLongBaoGate.BankerDragon => DragonReturn(Winner.Banker, outcome),
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
        };
    }

    /// <summary>
    /// A side's Dragon Bonus (Long Bảo): its stake back on a natural tie; when the side wins, 2 on a natural and by its margin without one —
    /// 4 ⇒ 2, 5 ⇒ 3, 6 ⇒ 5, 7 ⇒ 7, 8 ⇒ 11, 9 ⇒ 31 (the rules image "cách biệt 4-9 điểm = 1 ăn 2-31"; each seen in the upstream's results — 8 in the
    /// capture of 2026-11-18, <c>player_dragon:dragon_8:11</c>); nothing otherwise.
    /// </summary>
    private static int DragonReturn(Winner side, BaccaratLongBaoOutcome outcome)
    {
        if (outcome.NaturalTie)
        {
            return Refund;
        }

        if (outcome.Winner != side)
        {
            return 0;
        }

        return outcome.NaturalWin ? 20_000 : outcome.Margin switch
        {
            4 => 20_000,
            5 => 30_000,
            6 => 50_000,
            7 => 70_000,
            8 => 110_000,
            9 => 310_000,
            _ => 0,
        };
    }

    /// <summary>The gate's name in the player's history; a number no gate has is said as it is.</summary>
    public string GateWords(short gate) =>
        BaccaratLongBaoGates.TryOfStored(gate, out var known) ? BaccaratLongBaoGates.Word(known) : $"Cửa {gate}";

    /// <summary>
    /// The gates the round won, joined by ", " as the family writes its results in the profile history (e.g. "Cái, Cái Long Bảo, Cái Đôi, Đôi
    /// Bất Kỳ"); a natural tie is "Hoà tự nhiên", its two Long Bảo entries — stakes back, not wins — not said; a result these rules cannot
    /// read is said as it is.
    /// </summary>
    public string ResultWords(string resultRaw) =>
        BaccaratLongBaoResult.TryRead(resultRaw) is { } result
            ? string.Join(", ", result.Entries
                .Where(entry => entry.Kind != BaccaratLongBaoResult.NaturalTieKind)
                .Select(entry => entry.Gate == BaccaratLongBaoGate.Tie && result.Outcome.NaturalTie
                    ? NaturalTieWords
                    : BaccaratLongBaoGates.Word(entry.Gate)))
            : resultRaw;

    /// <summary>A natural tie in the profile history.</summary>
    public const string NaturalTieWords = "Hoà tự nhiên";
}
