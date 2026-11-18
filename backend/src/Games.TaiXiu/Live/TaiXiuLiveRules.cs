using System.Collections.Frozen;
using System.Globalization;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.TaiXiu.Live;

/// <summary>
/// Tài Xỉu Live's rules, gid 305 (docs/THIET-KE-TAI-XIU-LIVE.md §3): the Dealer's three dice decide Tài or Xỉu by their total, as the family's
/// <see cref="Dice"/> does, and Chẵn or Lẻ by its parity; a winning gate returns its stake and 0.98 of it — the upstream's odds, rate 0.98 on
/// all four gates of every captured 1950 / 1955 / 1956. A triple is no exception: the client's rules image pops the jackpot of 1-1-1 "on the
/// two gates Xỉu and Lẻ", the gates its total wins (owner, 2026-11-13). A player holds at most one of Tài and Xỉu, and one of Chẵn and Lẻ, in a
/// round (owner, 2026-11-13). Pure: the result is the Dealer's, read as the mirror stores it.
/// </summary>
public sealed class TaiXiuLiveRules : ILiveRules, ILiveJackpotRules
{
    /// <summary>The client's gid of Tài Xỉu Live.</summary>
    public const short Gid = 305;

    /// <summary>What a winning bet returns, its stake included, in basis points: 1 + 0.98.</summary>
    public const int WinReturnBp = 19_800;

    /// <summary>The least bet and its unit: the smallest chip the client offers (TaiXiuLiveStreamController.ts:253).</summary>
    public const long LeastBet = 1_000;

    private static readonly IReadOnlyList<short> AllGates = [Gate(TaiXiuLiveGate.Tai), Gate(TaiXiuLiveGate.Xiu), Gate(TaiXiuLiveGate.Even), Gate(TaiXiuLiveGate.Odd)];

    private static readonly IReadOnlyList<IReadOnlyList<short>> Pairs =
    [
        [Gate(TaiXiuLiveGate.Tai), Gate(TaiXiuLiveGate.Xiu)],
        [Gate(TaiXiuLiveGate.Even), Gate(TaiXiuLiveGate.Odd)],
    ];

    // The four outcomes a readable result can have, made once and never written: (Tài?, even?) → each gate's return.
    private static readonly FrozenDictionary<short, int> TaiEven = ReturnsOf(tai: true, even: true);
    private static readonly FrozenDictionary<short, int> TaiOdd = ReturnsOf(tai: true, even: false);
    private static readonly FrozenDictionary<short, int> XiuEven = ReturnsOf(tai: false, even: true);
    private static readonly FrozenDictionary<short, int> XiuOdd = ReturnsOf(tai: false, even: false);

    public short GameId => Gid;

    public IReadOnlyList<short> Gates => AllGates;

    /// <summary>No ceiling but the balance (owner, Q-TXL2 = A): the most per gate and per round are the JavaScript-safe most.</summary>
    public LiveStakeLimits Limits { get; } = new(LeastBet, LeastBet, MoneyLimits.MaxAbsoluteAmount, MoneyLimits.MaxAbsoluteAmount);

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => Pairs;

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (TryReadDice(resultRaw) is not { } dice)
        {
            return null;
        }

        var tai = dice.Winner == Side.Tai;
        var even = dice.Total % 2 == 0;
        return (tai, even) switch
        {
            (true, true) => TaiEven,
            (true, false) => TaiOdd,
            (false, true) => XiuEven,
            (false, false) => XiuOdd,
        };
    }

    /// <summary>
    /// The gates Sunwin's jackpot pops on in a round (live-core-4, HUONG-DAN-VIET-GAME-LIVE.md §2.11): the mini slot's X-X with the table's
    /// X-X-X ⇒ the Tài-or-Xỉu and the Chẵn-or-Lẻ the triple's total wins (<see cref="TaiXiuLiveJackpot.PoppingGates"/>); empty for any other
    /// pair of readable strings; null when either is not Tài Xỉu Live's — three faces, and two faces with a comma — so nothing is shared on a guess.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw) =>
        TryReadDice(resultRaw) is null || TaiXiuLiveJackpot.TryReadSlot(jackpotRaw) is null ? null : TaiXiuLiveJackpot.PoppingGates(resultRaw, jackpotRaw);

    public string GateWords(short gate) => gate switch
    {
        (short)TaiXiuLiveGate.Tai => "Tài",
        (short)TaiXiuLiveGate.Xiu => "Xỉu",
        (short)TaiXiuLiveGate.Even => "Chẵn",
        (short)TaiXiuLiveGate.Odd => "Lẻ",
        _ => string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}"),
    };

    /// <summary><c>"345"</c> ⇒ <c>"3-4-5(Tài, Chẵn)"</c>, the family's shape (HistoryRounds: <c>3-4-5(Tài)</c>); anything else as stored.</summary>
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
    /// The Dealer's dice as <c>game.live_round.result_raw</c> holds them: exactly three ASCII digits, each 1 to 6 (<c>"345"</c>;
    /// docs/THIET-KE-LIVE.md §4.3). Anything else is not a result of this game: null, never a guess — no trimming, no other digits.
    /// </summary>
    public static Dice? TryReadDice(string? resultRaw)
    {
        if (resultRaw is not { Length: 3 } || !IsFace(resultRaw[0]) || !IsFace(resultRaw[1]) || !IsFace(resultRaw[2]))
        {
            return null;
        }

        return new Dice(resultRaw[0] - '0', resultRaw[1] - '0', resultRaw[2] - '0');
    }

    /// <summary>A die's face as one character: an ASCII digit 1 to 6, and nothing else (not <c>'0'</c>, not a full-width digit).</summary>
    internal static bool IsFace(char c) => c is >= '1' and <= '6';

    private static short Gate(TaiXiuLiveGate gate) => (short)gate;

    private static FrozenDictionary<short, int> ReturnsOf(bool tai, bool even) => new Dictionary<short, int>
    {
        [Gate(TaiXiuLiveGate.Tai)] = tai ? WinReturnBp : 0,
        [Gate(TaiXiuLiveGate.Xiu)] = tai ? 0 : WinReturnBp,
        [Gate(TaiXiuLiveGate.Even)] = even ? WinReturnBp : 0,
        [Gate(TaiXiuLiveGate.Odd)] = even ? 0 : WinReturnBp,
    }.ToFrozenDictionary();
}
