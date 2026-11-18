namespace Games.Baccarat.LongBao;

/// <summary>
/// Baccarat Long Bảo's nine gates (docs/THIET-KE-BACCARAT-LONG-BAO.md §3.1), as the money layer stores them (<c>game.live_bet.gate</c>):
/// the family's five first, by the family's numbers (<see cref="Gate"/>: Player 1 … Banker pair 5), then the page's four more.
/// </summary>
public enum BaccaratLongBaoGate : short
{
    Player = 1,
    Banker = 2,
    Tie = 3,
    PlayerPair = 4,
    BankerPair = 5,

    /// <summary>A pair on the first two cards of either hand (Đôi Bất Kỳ).</summary>
    EitherPair = 6,

    /// <summary>The first two cards of a hand of one rank AND one suit (Đôi Hoàn Hảo), on one hand or on both.</summary>
    PerfectPair = 7,

    /// <summary>The Player's Dragon Bonus (Con Long Bảo): the Player wins on a natural, or by four points or more.</summary>
    PlayerDragon = 8,

    /// <summary>The Banker's Dragon Bonus (Cái Long Bảo).</summary>
    BankerDragon = 9,
}

/// <summary>
/// The nine gates on the C5 page's wire (docs/HOP-DONG-BACCARAT-LONG-BAO.md §5): the page names them in its bets, its table totals, its
/// own bets, its wins and its result string — <c>player</c>, <c>banker</c>, <c>tie</c>, <c>player_pair</c>, <c>banker_pair</c>,
/// <c>player_dragon</c>, <c>banker_dragon</c>, <c>either_pair</c>, <c>perfect_pair</c>, exactly, lower case (r001/C5BCRLLB_Define.ts:73-83).
/// Pure.
/// </summary>
public static class BaccaratLongBaoGates
{
    /// <summary>Every gate, by number.</summary>
    public static IReadOnlyList<BaccaratLongBaoGate> All { get; } =
    [
        BaccaratLongBaoGate.Player,
        BaccaratLongBaoGate.Banker,
        BaccaratLongBaoGate.Tie,
        BaccaratLongBaoGate.PlayerPair,
        BaccaratLongBaoGate.BankerPair,
        BaccaratLongBaoGate.EitherPair,
        BaccaratLongBaoGate.PerfectPair,
        BaccaratLongBaoGate.PlayerDragon,
        BaccaratLongBaoGate.BankerDragon,
    ];

    /// <summary>The page's name of <paramref name="gate"/>.</summary>
    public static string WireName(BaccaratLongBaoGate gate) => gate switch
    {
        BaccaratLongBaoGate.Player => "player",
        BaccaratLongBaoGate.Banker => "banker",
        BaccaratLongBaoGate.Tie => "tie",
        BaccaratLongBaoGate.PlayerPair => "player_pair",
        BaccaratLongBaoGate.BankerPair => "banker_pair",
        BaccaratLongBaoGate.EitherPair => "either_pair",
        BaccaratLongBaoGate.PerfectPair => "perfect_pair",
        BaccaratLongBaoGate.PlayerDragon => "player_dragon",
        BaccaratLongBaoGate.BankerDragon => "banker_dragon",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>The gate the page names <paramref name="wireName"/>, compared exactly; false for any other text.</summary>
    public static bool TryGateOf(string? wireName, out BaccaratLongBaoGate gate)
    {
        foreach (var known in All)
        {
            if (string.Equals(WireName(known), wireName, StringComparison.Ordinal))
            {
                gate = known;
                return true;
            }
        }

        gate = default;
        return false;
    }

    /// <summary>The gate as the money layer stores it.</summary>
    public static short Stored(BaccaratLongBaoGate gate) => Enum.IsDefined(gate)
        ? (short)gate
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate.");

    /// <summary>The gate a stored number names, or false when it names none.</summary>
    public static bool TryOfStored(short stored, out BaccaratLongBaoGate gate)
    {
        gate = (BaccaratLongBaoGate)stored;
        if (Enum.IsDefined(gate))
        {
            return true;
        }

        gate = default;
        return false;
    }

    /// <summary>
    /// The gate's name as the game says it in the player's history: the page's own words (its rules image content_helpinfo_1.png: CON, CÁI,
    /// HÒA, CON ĐÔI, CÁI ĐÔI, ĐÔI BẤT KỲ, ĐÔI HOÀN HẢO, CON LONG BẢO, CÁI LONG BẢO) — the family's five as Kim Tài and Baccarat Live say them.
    /// </summary>
    public static string Word(BaccaratLongBaoGate gate) => gate switch
    {
        BaccaratLongBaoGate.Player => "Con",
        BaccaratLongBaoGate.Banker => "Cái",
        BaccaratLongBaoGate.Tie => "Hoà",
        BaccaratLongBaoGate.PlayerPair => "Con Đôi",
        BaccaratLongBaoGate.BankerPair => "Cái Đôi",
        BaccaratLongBaoGate.EitherPair => "Đôi Bất Kỳ",
        BaccaratLongBaoGate.PerfectPair => "Đôi Hoàn Hảo",
        BaccaratLongBaoGate.PlayerDragon => "Con Long Bảo",
        BaccaratLongBaoGate.BankerDragon => "Cái Long Bảo",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}
