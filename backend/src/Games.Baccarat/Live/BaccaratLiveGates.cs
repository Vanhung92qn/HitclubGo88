namespace Games.Baccarat.Live;

/// <summary>
/// Baccarat Live's five gates on the C5 page's wire (docs/HOP-DONG-BACCARAT-LIVE.md §5): the page names them in its bets, its table
/// totals, its own bets and its wins — <c>player</c>, <c>banker</c>, <c>tie</c>, <c>player_pair</c>, <c>banker_pair</c>, exactly, lower case
/// (r001/C5BCRL_Define.ts:73-79) — and the money layer stores them as the family's gate numbers (<see cref="Gate"/>: Player 1, Banker 2,
/// Tie 3, Player pair 4, Banker pair 5). Pure.
/// </summary>
public static class BaccaratLiveGates
{
    /// <summary>Every gate, by number.</summary>
    public static IReadOnlyList<Gate> All => Gates.All;

    /// <summary>The page's name of <paramref name="gate"/>.</summary>
    public static string WireName(Gate gate) => gate switch
    {
        Gate.Player => "player",
        Gate.Banker => "banker",
        Gate.Tie => "tie",
        Gate.PlayerPair => "player_pair",
        Gate.BankerPair => "banker_pair",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };

    /// <summary>The gate the page names <paramref name="wireName"/>, compared exactly; false for any other text.</summary>
    public static bool TryGateOf(string? wireName, out Gate gate)
    {
        switch (wireName)
        {
            case "player":
                gate = Gate.Player;
                return true;
            case "banker":
                gate = Gate.Banker;
                return true;
            case "tie":
                gate = Gate.Tie;
                return true;
            case "player_pair":
                gate = Gate.PlayerPair;
                return true;
            case "banker_pair":
                gate = Gate.BankerPair;
                return true;
            default:
                gate = default;
                return false;
        }
    }

    /// <summary>The gate as the money layer stores it (<c>game.live_bet.gate</c>).</summary>
    public static short Stored(Gate gate) => Gates.IsValid((int)gate)
        ? (short)gate
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate.");

    /// <summary>The gate a stored number names, or false when it names none.</summary>
    public static bool TryOfStored(short stored, out Gate gate)
    {
        if (Gates.IsValid(stored))
        {
            gate = (Gate)stored;
            return true;
        }

        gate = default;
        return false;
    }

    /// <summary>
    /// The gate's name as the game says it in the player's history — the family's own words (Kim Tài: "Con", "Cái", "Hoà", "Con Đôi", "Cái
    /// Đôi"; HistoryRounds.BaccaratGate), which are the page's (its rules image: CON, CÁI, HOÀ, CON ĐÔI, CÁI ĐÔI).
    /// </summary>
    public static string Word(Gate gate) => gate switch
    {
        Gate.Player => "Con",
        Gate.Banker => "Cái",
        Gate.Tie => "Hoà",
        Gate.PlayerPair => "Con Đôi",
        Gate.BankerPair => "Cái Đôi",
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}
