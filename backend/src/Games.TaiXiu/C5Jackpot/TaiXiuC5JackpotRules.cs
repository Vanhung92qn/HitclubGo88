using System.Collections.Frozen;
using System.Globalization;
using Platform.Core.Live;

namespace Games.TaiXiu.C5Jackpot;

/// <summary>
/// Tài Xỉu Jackpot's rules, gid 327 — the C5 table 77782 (docs/THIET-KE-TAI-XIU-JACKPOT.md §3): the Dealer's three dice decide Tài or Xỉu by
/// their total, as the family's <see cref="Dice"/> does, and Chẵn or Lẻ by its parity; a winning gate returns 1.95 times its stake, the stake
/// included — the "1:1.95" the page prints on all four gates (scene c5_taixiujackpot, Lbl_TyleCuoc), "Tỷ lệ thanh toán đã bao gồm tiền cược"
/// in its rules image, and the upstream's own 118 (winAmount − winJpAmount = 1.95 × betAmount). A triple is no exception: neither the page nor
/// its rules image has one. A player may hold both sides of a pair in a round, as the page lets them (the owner, 2026-11-16). No rake. Its
/// jackpot pops on the gates <see cref="TaiXiuC5JackpotSlot"/> names, when the upstream says it popped (the core's word, live-core-8):
/// <see cref="PoppedGates"/> and <see cref="PoolSource"/> are <see cref="ILiveJackpotRules"/>'s. The pool is the amount at the round's RESULT
/// (<see cref="LiveJackpotPoolSource.ResultAmount"/>) — the progressive meter frozen at the lock, not the ticking open meter — shared among
/// those on the popped gates by stake (the C5 jackpot's step B1; the lead, 2026-11-17). Pure: the result is the Dealer's, read as the mirror stores it.
/// </summary>
public sealed class TaiXiuC5JackpotRules : ILiveRules, ILiveJackpotRules
{
    /// <summary>The client's gid of Tài Xỉu Jackpot (r003/C5TXJP_Define.ts:130).</summary>
    public const short Gid = 327;

    /// <summary>What a winning bet returns, its stake included, in basis points: 1.95.</summary>
    public const int WinReturnBp = 19_500;

    /// <summary>The least bet and its unit: the smallest chip the page offers, every other a multiple of it (r003/C5TXJP_Define.ts:73-84).</summary>
    public const long LeastBet = 10_000;

    /// <summary>The most on one gate: the page stops at it and says "Bạn không thể cược quá 500M một cửa" (r003/C5TXJP_Define.ts:106, 184).</summary>
    public const long MostPerGate = 500_000_000;

    /// <summary>The limits the owner approved on 2026-11-16: the least chip, in its steps, 500M a gate, four of those a round.</summary>
    public static LiveStakeLimits StakeLimits { get; } = new(LeastBet, LeastBet, MostPerGate, 4 * MostPerGate);

    private static readonly IReadOnlyList<short> AllGates =
        [Gate(TaiXiuC5JackpotGate.Tai), Gate(TaiXiuC5JackpotGate.Xiu), Gate(TaiXiuC5JackpotGate.Even), Gate(TaiXiuC5JackpotGate.Odd)];

    // The four outcomes a readable result can have, made once and never written: (Tài?, even?) → each gate's return.
    private static readonly FrozenDictionary<short, int> TaiEven = ReturnsOf(tai: true, even: true);
    private static readonly FrozenDictionary<short, int> TaiOdd = ReturnsOf(tai: true, even: false);
    private static readonly FrozenDictionary<short, int> XiuEven = ReturnsOf(tai: false, even: true);
    private static readonly FrozenDictionary<short, int> XiuOdd = ReturnsOf(tai: false, even: false);

    public short GameId => Gid;

    public IReadOnlyList<short> Gates => AllGates;

    public LiveStakeLimits Limits => StakeLimits;

    /// <summary>None: the page lets a player bet both sides of a pair (the owner, Q3 = B).</summary>
    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (TryReadDice(resultRaw) is not { } dice)
        {
            return null;
        }

        return (dice.Winner == Side.Tai, dice.Total % 2 == 0) switch
        {
            (true, true) => TaiEven,
            (true, false) => TaiOdd,
            (false, true) => XiuEven,
            (false, false) => XiuOdd,
        };
    }

    /// <summary>
    /// The gates the jackpot pops on in a round (HUONG-DAN-VIET-GAME-LIVE.md §2.11): the slot's 1-1 with the table's 1-1-1 ⇒ Xỉu and Lẻ, 6-6 with
    /// 6-6-6 ⇒ Tài and Chẵn (<see cref="TaiXiuC5JackpotSlot.PoppingGates"/>); empty for any other pair of readable strings; null when either is
    /// not this game's — three faces with commas, and two faces with a comma — so nothing is shared on a guess.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw) =>
        TryReadDice(resultRaw) is null || TaiXiuC5JackpotSlot.TryRead(jackpotRaw) is null ? null : TaiXiuC5JackpotSlot.PoppingGates(resultRaw, jackpotRaw);

    /// <summary>The pool is the amount at the round's result (the 104's jackpotAmount, kept as jackpot_amount_at_result) — a progressive meter, not the open meter.</summary>
    public LiveJackpotPoolSource PoolSource => LiveJackpotPoolSource.ResultAmount;

    public string GateWords(short gate) => gate switch
    {
        (short)TaiXiuC5JackpotGate.Tai => "Tài",
        (short)TaiXiuC5JackpotGate.Xiu => "Xỉu",
        (short)TaiXiuC5JackpotGate.Even => "Chẵn",
        (short)TaiXiuC5JackpotGate.Odd => "Lẻ",
        _ => string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}"),
    };

    /// <summary><c>"1,1,3"</c> ⇒ <c>"1-1-3(Xỉu, Lẻ)"</c>, the family's shape (HistoryRounds: <c>3-4-5(Tài)</c>); anything else as stored.</summary>
    public string ResultWords(string resultRaw)
    {
        if (TryReadDice(resultRaw) is not { } dice)
        {
            return resultRaw;
        }

        var side = dice.Winner == Side.Tai ? "Tài" : "Xỉu";
        var parity = dice.Total % 2 == 0 ? "Chẵn" : "Lẻ";
        return string.Create(CultureInfo.InvariantCulture, $"{dice.First}-{dice.Second}-{dice.Third}({side}, {parity})");
    }

    /// <summary>
    /// The Dealer's dice as <c>game.live_round.result_raw</c> holds them for this table: exactly a face, a comma, a face, a comma and a face, each
    /// an ASCII digit 1 to 6 (<c>"1,1,3"</c>; docs/THIET-KE-LIVE.md §4.3 — 6 392 of 6 392 prod rounds, 2026-11-16). Anything else is not a result
    /// of this game: null, never a guess — no trimming, no spaces, no other separator.
    /// </summary>
    public static Dice? TryReadDice(string? resultRaw)
    {
        if (resultRaw is not { Length: 5 } || resultRaw[1] != ',' || resultRaw[3] != ','
            || !IsFace(resultRaw[0]) || !IsFace(resultRaw[2]) || !IsFace(resultRaw[4]))
        {
            return null;
        }

        return new Dice(resultRaw[0] - '0', resultRaw[2] - '0', resultRaw[4] - '0');
    }

    /// <summary>A die's face as one character: an ASCII digit 1 to 6, and nothing else (not <c>'0'</c>, not a full-width digit).</summary>
    internal static bool IsFace(char c) => c is >= '1' and <= '6';

    internal static short Gate(TaiXiuC5JackpotGate gate) => (short)gate;

    private static FrozenDictionary<short, int> ReturnsOf(bool tai, bool even) => new Dictionary<short, int>
    {
        [Gate(TaiXiuC5JackpotGate.Tai)] = tai ? WinReturnBp : 0,
        [Gate(TaiXiuC5JackpotGate.Xiu)] = tai ? 0 : WinReturnBp,
        [Gate(TaiXiuC5JackpotGate.Even)] = even ? WinReturnBp : 0,
        [Gate(TaiXiuC5JackpotGate.Odd)] = even ? 0 : WinReturnBp,
    }.ToFrozenDictionary();
}
