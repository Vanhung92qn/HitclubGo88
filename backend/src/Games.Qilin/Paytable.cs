namespace Games.Qilin;

/// <summary>
/// What a bet gets back, stake included (owner Q2, 2026-11-06: the guide picture as printed). The client prints each gate's
/// ratio as <c>"1:" + ert</c> from the server (QilinBetItemView.ts:91), and the picture shows Chẵn 1:2, Lẻ 1:2, Lam 1:3,
/// Tím 1:3, Đỏ 1:5, Hồng 1:10, Vàng 1:10 — "1:N" returning N times the stake: every colour then returns exactly 30/32 when the
/// stop is even over the 32 tiles. A throw of three alike multiplies a winning gate's return by 1.5, on both winning gates
/// (the client lights its "x1.5" on each, QilinRoundController.ts:156-164), rounded DOWN to the coin: the coin left over stays
/// with the house through the round's <see cref="RoundOutcome.HouseNet"/> (CLAUDE.md rule 8). See
/// docs/THIET-KE-QILIN.md §2.3 for the return-to-player of each gate.
/// </summary>
public static class Paytable
{
    /// <summary>The ratio the client prints for <paramref name="gate"/> (<c>ert</c>): the multiple of the stake a win returns.</summary>
    public static int ReturnMultiple(Gate gate) => gate switch
    {
        Gate.Even or Gate.Odd => 2,
        Gate.Yellow or Gate.Pink => 10,
        Gate.Red => 5,
        Gate.Purple or Gate.Blue => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "An undefined gate."),
    };

    /// <summary>
    /// What a bet of <paramref name="amount"/> on <paramref name="gate"/> gets back from <paramref name="walk"/>: 0 when the
    /// gate lost; the stake × the gate's multiple when it won; × 1.5 more, rounded down, on a triple.
    /// </summary>
    public static Int128 Returned(Gate gate, long amount, Walk walk)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "A stake is never negative.");
        }

        if (!walk.Wins(gate))
        {
            return 0;
        }

        Int128 plain = (Int128)amount * ReturnMultiple(gate);
        return walk.Dice.IsTriple ? plain * 3 / 2 : plain;
    }

    /// <summary>The most a bet of <paramref name="amount"/> on <paramref name="gate"/> can ever get back: a win on a triple.</summary>
    public static Int128 MostReturned(Gate gate, long amount) => (Int128)amount * ReturnMultiple(gate) * 3 / 2;
}
