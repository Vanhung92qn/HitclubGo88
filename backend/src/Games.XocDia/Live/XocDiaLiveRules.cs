using Platform.Core.Live;

namespace Games.XocDia.Live;

/// <summary>
/// Xóc Đĩa Live's rules on the live core (gid 306; docs/THIET-KE-XOC-DIA-LIVE.md §3): six gates, the Dealer's result the number of red
/// faces <c>"0"</c>..<c>"4"</c> as <c>game.live_round.result_raw</c> stores it (the upstream's own pairs: "3" with "ODD,RED_X3", "2" with
/// "EVEN" — docs/HOP-DONG-XOC-DIA-LIVE.md §4.1). Who wins is the family's condition (<see cref="XocDiaLiveGates.Wins"/>); what a winning
/// gate returns is this version's own table (<see cref="EvenOddReturnBp"/>…), not the family's <see cref="Paytable"/>. Its jackpot (Sunwin's
/// mini slot, shared on our table by the core: docs/THIET-KE-LIVE.md §5.14) pops by <see cref="XocDiaLiveJackpotRule"/>. Pure.
/// </summary>
public sealed class XocDiaLiveRules : ILiveRules, ILiveJackpotRules
{
    /// <summary>The client's gid (Define.ts <c>XOCDIA_LIVESTREAM: 306</c>).</summary>
    public const short LiveGameId = 306;

    /// <summary>
    /// What a winning Chẵn or Lẻ returns, the stake included: the upstream's odds 0.98 to 1 (its <c>odds</c> of 1950/1955/1956, the same in
    /// every frame captured — docs/HOP-DONG-XOC-DIA-LIVE.md §4.2), i.e. 1.98 — the owner's choice of 2026-11-13.
    /// </summary>
    public const int EvenOddReturnBp = 19_800;

    /// <summary>What a winning 3 Đỏ or 3 Trắng returns, the stake included: the upstream's 2.91 to 1, i.e. 3.91.</summary>
    public const int ThreeOneReturnBp = 39_100;

    /// <summary>What a winning 4 Đỏ or 4 Trắng returns, the stake included: the upstream's 14.4 to 1, i.e. 15.4.</summary>
    public const int FourReturnBp = 154_000;

    /// <summary>
    /// The most one player may put on a gate, and on a round: no practical ceiling, as the family's (the owner set none), only that every
    /// return stays within the JavaScript-safe range — 15.4 × this is below 2^53 − 1 (owner's choice of 2026-11-13).
    /// </summary>
    public const long MostStake = 500_000_000_000_000;

    private static readonly IReadOnlyList<short> GateNumbers = [.. XocDiaLiveGates.All.Select(gate => (short)gate)];

    public short GameId => LiveGameId;

    public IReadOnlyList<short> Gates => GateNumbers;

    /// <summary>
    /// The ONE gate four equal faces of the mini slot pop when that gate WINS the round, as Sunwin pops (prod, 2026-11-13: rounds 2586621 and
    /// 2586636); none when the faces differ or their gate loses; null when the result is not one of this game's or the slot's string is not four
    /// faces 1–6.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw)
    {
        if (!TryReadReds(resultRaw, out var reds) || !XocDiaLiveJackpotRule.IsReadable(jackpotRaw))
        {
            return null;
        }

        return XocDiaLiveJackpotRule.PoppedGate(jackpotRaw, reds) is { } gate ? [(short)gate] : [];
    }

    /// <summary>The least bet is the smallest chip, and every chip (and every chip × 2 of "X2") is a whole number of 1 000 (XocDiaLiveStreamController.ts:251).</summary>
    public LiveStakeLimits Limits { get; } = new(LeastBet: 1_000, StakeUnit: 1_000, MostPerGate: MostStake, MostPerRound: MostStake);

    /// <summary>A player may not bet both Chẵn and Lẻ in one round (the owner's choice of 2026-11-13).</summary>
    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [[(short)XocDiaLiveGate.Even, (short)XocDiaLiveGate.Odd]];

    /// <summary>No rake (the owner's choice of 2026-11-12 for every live game).</summary>
    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (!TryReadReds(resultRaw, out var reds))
        {
            return null;
        }

        var returns = new Dictionary<short, int>(XocDiaLiveGates.All.Count);
        foreach (var gate in XocDiaLiveGates.All)
        {
            returns[(short)gate] = XocDiaLiveGates.Wins(gate, reds) ? WinningReturnBp(gate) : 0;
        }

        return returns;
    }

    public string GateWords(short gate) =>
        XocDiaLiveGates.IsGate(gate) ? XocDiaLiveGates.Words((XocDiaLiveGate)gate) : "Cửa " + gate.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The result as the client's history writes it (XocDiaLiveStreamController.ts:973-976), "Chẵn/4 Đỏ"…; any other string as it is.</summary>
    public string ResultWords(string resultRaw)
    {
        if (!TryReadReds(resultRaw, out var reds))
        {
            return resultRaw;
        }

        return reds switch
        {
            0 => "Chẵn/4 Trắng",
            1 => "Lẻ/3 Trắng",
            2 => "Chẵn/Sấp Đôi",
            3 => "Lẻ/3 Đỏ",
            _ => "Chẵn/4 Đỏ",
        };
    }

    /// <summary>
    /// The red faces of a result: exactly one character <c>'0'</c>..<c>'4'</c> — no space, no sign, no leading zero, no other digit. Anything
    /// else is not a result of this game, and is never guessed at.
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

    /// <summary>What <paramref name="gate"/> returns when it wins, the stake included, in basis points.</summary>
    public static int WinningReturnBp(XocDiaLiveGate gate) => gate switch
    {
        XocDiaLiveGate.Even or XocDiaLiveGate.Odd => EvenOddReturnBp,
        XocDiaLiveGate.RedX3 or XocDiaLiveGate.WhiteX3 => ThreeOneReturnBp,
        XocDiaLiveGate.RedX4 or XocDiaLiveGate.WhiteX4 => FourReturnBp,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa Live."),
    };
}
