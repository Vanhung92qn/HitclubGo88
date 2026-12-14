using System.Globalization;
using Platform.Core.Live;

namespace Games.XocDia.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live's gen-B version, gid 2306 (docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2b): the HITCLUB dealer table's rounds, played by the gen-B
/// clients (Hitclub, Go88: lobby 10109, <c>vgmn_109</c>) on seven gates (<see cref="XocDiaLiveSevenGate"/>). Who wins is the family's condition
/// (<see cref="XocDia.Gates.Wins"/>). What a win returns is the rules image's, which the owner made binding on 2026-12-14 ("có trong ảnh thì bắt buộc
/// theo"; §6 question 1): assets/_atlas/XDLiveFaq.png, the same bytes in both clients, frame <c>noiDungTraThuong</c> — "Tỷ lệ trả thưởng đã bao
/// gồm tiền cược", the table "LẺ 1:2 · CHẴN 1:2 · 4 đỏ 1:16 · 4 trắng 1:16 · 1 trắng, 3 đỏ 1:4 · 3 trắng, 1 đỏ 1:4 · 2 đỏ, 2 trắng 1:2.65",
/// and "Công ty sẽ thu phế trên cửa thắng và phần lớn phế được trích vào hũ". The image gives neither the rake's size nor what it is taken on:
/// the client's popup shows 2 beside that line (<c>pheXDLive</c>, Go88 T774/PopupHelpXDLive.ts:19-23, default "2" at
/// T606/GameConfigManager.ts:290), and the lead of the portals ruled on 2026-12-14: 2 % of the WIN part, the image's table being what a win
/// pays before it (<see cref="RakeBp"/>). A winning 1 000 on Chẵn is thus paid 2 000 and raked 20 into the house's rake account, the player
/// credited 1 980; on 2 Đỏ 2 Trắng 2 650 − 33 = 2 617; on 3-1 4 000 − 60 = 3 940; on 4 of a colour 16 000 − 300 = 15 700. Its jackpot (part of
/// that rake, by the image) is step L5, not these rules.
/// <para>
/// The result is the number of RED faces <c>"0"</c>..<c>"4"</c> as the HITCLUB feed stores the round's <c>d1</c> (Hit/HitResultParser.cs) —
/// whether <c>d1</c> counts red or white faces is measurement 1 of §7, still open: until it is made, the game's switch stays closed. Pure.
/// </para>
/// </summary>
public sealed class XocDiaLiveSevenGatesRules : ILiveRules
{
    /// <summary>The platform's gid of the version (docs/cong/README.md: 2000 + 306).</summary>
    public const short Gid = 2306;

    /// <summary>What a winning Chẵn or Lẻ pays, the stake included, before the rake: the image's 1:2.</summary>
    public const int EvenOddReturnBp = 20_000;

    /// <summary>What a winning 2 Đỏ 2 Trắng pays, the stake included, before the rake: the image's 1:2.65.</summary>
    public const int DoublePairReturnBp = 26_500;

    /// <summary>What a winning 3 Đỏ - 1 Trắng or 1 Đỏ - 3 Trắng pays, the stake included, before the rake: the image's 1:4.</summary>
    public const int ThreeOneReturnBp = 40_000;

    /// <summary>What a winning 4 Đỏ or 4 Trắng pays, the stake included, before the rake: the image's 1:16.</summary>
    public const int FourReturnBp = 160_000;

    /// <summary>The rake on a winning bet's win part: 2 % (lead of the portals, 2026-12-14; the client's <c>pheXDLive</c> "2").</summary>
    public const int RakeOnWinBp = 200;

    /// <summary>
    /// The least bet and its unit: the smallest chip both gen-B clients offer, 1 000 (Hitclub T775 and Go88 T774/XDLiveController.ts:211;
    /// Hitclub T770 and Go88 T769/XDLiveControllerV2.ts:223-224).
    /// </summary>
    public const long LeastBet = 1_000;

    /// <summary>
    /// The most one player may put on a gate, and on a round: the image sets none, so only that the largest return stays JavaScript-safe —
    /// 16 × this is below 2^53 − 1 (lead of the portals, 2026-12-14: 5·10^14 for both gen-B versions).
    /// </summary>
    public const long MostStake = 500_000_000_000_000;

    /// <summary>The most red faces: all four coins.</summary>
    public const int MostReds = 4;

    /// <summary>Every gate, by stored number.</summary>
    public static IReadOnlyList<XocDiaLiveSevenGate> AllGates { get; } =
    [
        XocDiaLiveSevenGate.Even, XocDiaLiveSevenGate.Odd, XocDiaLiveSevenGate.FourRed, XocDiaLiveSevenGate.FourWhite,
        XocDiaLiveSevenGate.ThreeRed, XocDiaLiveSevenGate.ThreeWhite, XocDiaLiveSevenGate.DoublePair,
    ];

    private static readonly IReadOnlyList<short> GateNumbers = [.. AllGates.Select(gate => (short)gate)];

    public short GameId => Gid;

    public IReadOnlyList<short> Gates => GateNumbers;

    public LiveStakeLimits Limits { get; } = new(LeastBet, LeastBet, MostStake, MostStake);

    /// <summary>None: a player may bet both Chẵn and Lẻ in a round, as on Sunwin's 306 (owner, 2026-12-03; lead of the portals, 2026-12-14).</summary>
    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    /// <inheritdoc cref="RakeOnWinBp"/>
    public int RakeBp => RakeOnWinBp;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (!TryReadReds(resultRaw, out var reds))
        {
            return null;
        }

        var returns = new Dictionary<short, int>(AllGates.Count);
        foreach (var gate in AllGates)
        {
            returns[(short)gate] = Wins(gate, reds) ? WinningReturnBp(gate) : 0;
        }

        return returns;
    }

    /// <summary>The gate as the clients' jackpot history names it (Hitclub T775 and Go88 T774/TableCellLSHXocDiaLive.ts:95-111).</summary>
    public string GateWords(short gate) => gate switch
    {
        (short)XocDiaLiveSevenGate.Even => "Chẵn",
        (short)XocDiaLiveSevenGate.Odd => "Lẻ",
        (short)XocDiaLiveSevenGate.FourRed => "4 Đỏ",
        (short)XocDiaLiveSevenGate.FourWhite => "4 Trắng",
        (short)XocDiaLiveSevenGate.ThreeRed => "3 Đỏ - 1 Trắng",
        (short)XocDiaLiveSevenGate.ThreeWhite => "1 Đỏ - 3 Trắng",
        (short)XocDiaLiveSevenGate.DoublePair => "2 Đỏ - 2 Trắng",
        _ => string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}"),
    };

    /// <summary>The result as Chẵn or Lẻ and the faces, in the gates' words: <c>"3"</c> ⇒ <c>"Lẻ/3 Đỏ - 1 Trắng"</c>; anything else as stored.</summary>
    public string ResultWords(string resultRaw)
    {
        if (!TryReadReds(resultRaw, out var reds))
        {
            return resultRaw;
        }

        var faces = reds switch
        {
            0 => XocDiaLiveSevenGate.FourWhite,
            1 => XocDiaLiveSevenGate.ThreeWhite,
            2 => XocDiaLiveSevenGate.DoublePair,
            3 => XocDiaLiveSevenGate.ThreeRed,
            _ => XocDiaLiveSevenGate.FourRed,
        };
        return GateWords((short)(reds % 2 == 0 ? XocDiaLiveSevenGate.Even : XocDiaLiveSevenGate.Odd)) + "/" + GateWords((short)faces);
    }

    /// <summary>
    /// Whether <paramref name="gate"/> wins on <paramref name="reds"/> red faces (0 to 4): the family's condition, which reads white faces,
    /// 4 − <paramref name="reds"/>.
    /// </summary>
    public static bool Wins(XocDiaLiveSevenGate gate, int reds)
    {
        if (reds is < 0 or > MostReds)
        {
            throw new ArgumentOutOfRangeException(nameof(reds), reds, "A red-face count is 0 to 4.");
        }

        return XocDia.Gates.Wins(FamilyGate(gate), XocDia.Gates.MaxWhiteCount - reds);
    }

    /// <summary>What <paramref name="gate"/> pays when it wins, the stake included, before the rake, in basis points.</summary>
    public static int WinningReturnBp(XocDiaLiveSevenGate gate) => gate switch
    {
        XocDiaLiveSevenGate.Even or XocDiaLiveSevenGate.Odd => EvenOddReturnBp,
        XocDiaLiveSevenGate.DoublePair => DoublePairReturnBp,
        XocDiaLiveSevenGate.ThreeRed or XocDiaLiveSevenGate.ThreeWhite => ThreeOneReturnBp,
        XocDiaLiveSevenGate.FourRed or XocDiaLiveSevenGate.FourWhite => FourReturnBp,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live gen B."),
    };

    /// <summary>
    /// The red faces of a result: exactly one character <c>'0'</c>..<c>'4'</c> — no space, no sign, no other digit. Anything else is not a
    /// result of this game, and is never guessed at.
    /// </summary>
    public static bool TryReadReds(string? resultRaw, out int reds)
    {
        if (resultRaw is { Length: 1 } && resultRaw[0] is >= '0' and <= '4')
        {
            reds = resultRaw[0] - '0';
            return true;
        }

        reds = 0;
        return false;
    }

    private static Gate FamilyGate(XocDiaLiveSevenGate gate) => gate switch
    {
        XocDiaLiveSevenGate.Even => Gate.Even,
        XocDiaLiveSevenGate.Odd => Gate.Odd,
        XocDiaLiveSevenGate.FourRed => Gate.FourRed,
        XocDiaLiveSevenGate.FourWhite => Gate.FourWhite,
        XocDiaLiveSevenGate.ThreeRed => Gate.ThreeRed,
        XocDiaLiveSevenGate.ThreeWhite => Gate.ThreeWhite,
        XocDiaLiveSevenGate.DoublePair => Gate.DoublePair,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live gen B."),
    };
}
