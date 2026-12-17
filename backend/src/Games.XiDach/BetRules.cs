namespace Games.XiDach;

/// <summary>What a bet is on (docs/lich-su/HOP-DONG-XI-HOANG-GIA.md §12).</summary>
public enum BetGate
{
    /// <summary>"Tụ chính": the hand's main stake.</summary>
    Main = 1,

    /// <summary>"Cái Đôi": the dealer's first two cards are a pair.</summary>
    DealerPair = 2,

    /// <summary>"Con Đôi": the hand's own first two cards are a pair.</summary>
    PlayerPair = 3,

    /// <summary>"Đánh biên": another player's first two cards are a pair.</summary>
    Cross = 4,
}

/// <summary>Why a bet is refused; nothing is written for a refused bet.</summary>
public enum BetRefusal
{
    TooSmall = 1,
    TooLarge = 2,

    /// <summary>The wallet does not hold the new money.</summary>
    NotEnoughMoney = 3,

    /// <summary>
    /// The wallet would no longer hold the main stakes once more: what a double loss asks on top (Config3966.ts:306, the client's own
    /// check: GameState3966.ts:253-333).
    /// </summary>
    KeepForDoubleLoss = 4,

    /// <summary>A side bet on a hand that has no main stake (the rules image: "Tụ phụ: chỉ được cược khi người chơi đã cược tụ chính").</summary>
    NeedsMainBet = 5,

    /// <summary>A cross bet on a player without a main stake this round (the rules image; Q16).</summary>
    TargetHasNoMainBet = 8,

    /// <summary>A cross bet on one's own hand.</summary>
    OwnHand = 9,
}

/// <summary>A table's limits: the least and most main stake, the least and most side or cross stake.</summary>
public sealed record TableLimits(long Stake, long MainMost, long SideLeast, long SideMost)
{
    public void Validate()
    {
        if (Stake <= 0 || MainMost < Stake || SideLeast <= 0 || SideMost < SideLeast)
        {
            throw new InvalidOperationException($"Table limits {this} are not limits.");
        }
    }
}

/// <summary>
/// A player's confirmed stakes in the round: the main stake — what a double loss asks on top —, its own pair, the dealer pair, cross bets
/// by target.
/// </summary>
public sealed record PlayerStakes(long Main, long PlayerPair, long DealerPair, IReadOnlyDictionary<long, long> Crosses)
{
    public static PlayerStakes None { get; } = new(0, 0, 0, new Dictionary<long, long>());
}

/// <summary>A bet as the client sends it: a gate, a target (cross bets), and the TOTAL the player wants on it (GameState3966.ts:442-538).</summary>
public readonly record struct BetAsk(BetGate Gate, long Target, long Total);

/// <summary>A verdict: the new money to take (<see cref="Delta"/>), nothing (no refusal and no delta: the total is already there), or a refusal.</summary>
public readonly record struct BetVerdict(long Delta, BetRefusal? Refusal)
{
    public bool IsAccepted => Refusal is null && Delta > 0;

    public bool IsNoChange => Refusal is null && Delta == 0;
}

/// <summary>
/// Whether a bet stands (docs/THIET-KE-XI-HOANG-GIA.md §6 M1–M3). The client sends the TOTAL it wants on a gate, not what it adds
/// (BettingGateManager3966.ts:184-200): a total at or below the confirmed one changes nothing — bets are never taken back (the rules
/// image) — and a higher one takes the difference. Pure: the store reads the stakes, the wallet and the target under its locks.
/// </summary>
public static class BetRules
{
    public static BetVerdict Admit(long playerId, BetAsk ask, PlayerStakes stakes, TableLimits limits, long wallet, bool targetHasMainBet)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        var confirmed = ask.Gate switch
        {
            BetGate.Main => stakes.Main,
            BetGate.DealerPair => stakes.DealerPair,
            BetGate.PlayerPair => stakes.PlayerPair,
            BetGate.Cross => stakes.Crosses.GetValueOrDefault(ask.Target),
            _ => throw new ArgumentOutOfRangeException(nameof(ask), ask.Gate, "Not a gate."),
        };
        if (ask.Total <= confirmed)
        {
            return new BetVerdict(0, null);
        }

        var refusal = ask.Gate switch
        {
            BetGate.Main when ask.Total < limits.Stake => BetRefusal.TooSmall,
            BetGate.Main when ask.Total > limits.MainMost => BetRefusal.TooLarge,
            BetGate.DealerPair or BetGate.PlayerPair when stakes.Main <= 0 => BetRefusal.NeedsMainBet,
            BetGate.Cross when ask.Target == playerId => BetRefusal.OwnHand,
            BetGate.Cross when !targetHasMainBet => BetRefusal.TargetHasNoMainBet,
            not BetGate.Main when ask.Total < limits.SideLeast => BetRefusal.TooSmall,
            not BetGate.Main when ask.Total > limits.SideMost => BetRefusal.TooLarge,
            _ => (BetRefusal?)null,
        };
        if (refusal is { } refused)
        {
            return Refuse(refused);
        }

        var delta = ask.Total - confirmed;
        if (wallet < delta)
        {
            return Refuse(BetRefusal.NotEnoughMoney);
        }

        var mainAfter = checked(stakes.Main + (ask.Gate == BetGate.Main ? delta : 0));
        return wallet - delta < mainAfter ? Refuse(BetRefusal.KeepForDoubleLoss) : new BetVerdict(delta, null);
    }

    private static BetVerdict Refuse(BetRefusal refusal) => new(0, refusal);
}
