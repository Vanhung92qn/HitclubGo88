using System.Globalization;
using Platform.Core.Live;

namespace Games.TaiXiu.LiveBigSmall;

/// <summary>
/// Tài Xỉu Live's gen-B version, gid 2305 (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2b): the HITCLUB dealer table's rounds, played by the gen-B
/// clients (Hitclub, Go88: lobby 10110, <c>vgmn_110</c>). Two gates, Tài and Xỉu, numbered as the family's <see cref="Side"/> (the client's
/// <c>eid</c> 1 Tài, 2 Xỉu: Go88 T606/MiniGameData.ts:72-76). What a win returns is the rules image's, which the owner made binding on
/// 2026-12-14 ("có trong ảnh thì bắt buộc theo"; docs/cong/THIET-KE-LIVE-DOI-B.md §6 question 1): assets/_atlas/TaiXiuLiveFaq.png, the same
/// bytes in both clients, says "Tỷ lệ trả thưởng khi đặt vào Tài, Xỉu là 1 ăn 1.97" and "Tỷ lệ trả thưởng đã bao gồm tiền cược" — 1.97 the
/// stake included —, and "Tài: Tổng điểm 3 viên xúc xắc &gt;= 11", "Xỉu: Tổng điểm 3 viên xúc xắc &lt;= 10" with no word of a triple: a triple
/// goes by its total, as the family's <see cref="Dice.Winner"/>. The image says nothing of a rake: none. Its jackpot (the image's "4 hình máy
/// slot trùng nhau") is step L5, not these rules. Pure: the result is the Dealer's three dice as the mirror stores them.
/// </summary>
public sealed class TaiXiuLiveBigSmallRules : ILiveRules
{
    /// <summary>The platform's gid of the version (docs/cong/README.md: 2000 + 305).</summary>
    public const short Gid = 2305;

    /// <summary>What a winning bet returns, its stake included, in basis points: the image's 1.97.</summary>
    public const int WinReturnBp = 19_700;

    /// <summary>
    /// The least bet and its unit: the smallest chip both gen-B clients offer, 1 000 (Hitclub and Go88 T095/TXController.ts:108 and :280-282,
    /// the bet chips of the Tài Xỉu controllers the live table's extends).
    /// </summary>
    public const long LeastBet = 1_000;

    /// <summary>
    /// The most one player may put on a gate, and on a round: the image sets none, so only that the largest return stays JavaScript-safe —
    /// 1.97 × this is far below 2^53 − 1 (lead of the portals, 2026-12-14: 5·10^14 for both gen-B versions).
    /// </summary>
    public const long MostStake = 500_000_000_000_000;

    private static readonly IReadOnlyList<short> AllGates = [(short)Side.Tai, (short)Side.Xiu];

    // A player holds one side of the round at most, as on Sunwin's 305 (owner, 2026-11-13; lead of the portals, 2026-12-14).
    private static readonly IReadOnlyList<IReadOnlyList<short>> Pairs = [AllGates];

    private static readonly IReadOnlyDictionary<short, int> TaiWins = new Dictionary<short, int> { [(short)Side.Tai] = WinReturnBp, [(short)Side.Xiu] = 0 };

    private static readonly IReadOnlyDictionary<short, int> XiuWins = new Dictionary<short, int> { [(short)Side.Tai] = 0, [(short)Side.Xiu] = WinReturnBp };

    public short GameId => Gid;

    public IReadOnlyList<short> Gates => AllGates;

    public LiveStakeLimits Limits { get; } = new(LeastBet, LeastBet, MostStake, MostStake);

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => Pairs;

    /// <summary>None: the image speaks of no rake on Tài Xỉu Live.</summary>
    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => TryReadDice(resultRaw) switch
    {
        null => null,
        { Winner: Side.Tai } => TaiWins,
        _ => XiuWins,
    };

    public string GateWords(short gate) => gate switch
    {
        (short)Side.Tai => "Tài",
        (short)Side.Xiu => "Xỉu",
        _ => string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}"),
    };

    /// <summary><c>"345"</c> ⇒ <c>"3-4-5(Tài)"</c>, the family's shape (HistoryRounds); anything else as stored.</summary>
    public string ResultWords(string resultRaw) => TryReadDice(resultRaw) is { } dice
        ? string.Create(CultureInfo.InvariantCulture, $"{dice.First}-{dice.Second}-{dice.Third}({(dice.Winner == Side.Tai ? "Tài" : "Xỉu")})")
        : resultRaw;

    /// <summary>
    /// The Dealer's dice as the HITCLUB feed stores them, <c>"d1d2d3"</c> (Hit/HitResultParser.cs): exactly three ASCII digits, each 1 to 6.
    /// Anything else is not a result of this game: null, never a guess.
    /// </summary>
    public static Dice? TryReadDice(string? resultRaw) =>
        resultRaw is { Length: 3 } && IsFace(resultRaw[0]) && IsFace(resultRaw[1]) && IsFace(resultRaw[2])
            ? new Dice(resultRaw[0] - '0', resultRaw[1] - '0', resultRaw[2] - '0')
            : null;

    private static bool IsFace(char c) => c is >= '1' and <= '6';
}
