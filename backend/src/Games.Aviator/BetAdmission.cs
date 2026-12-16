namespace Games.Aviator;

/// <summary>Why a bet was refused, or that it was not.</summary>
public enum BetVerdict
{
    Accepted = 0,

    /// <summary>A panel other than the client's two.</summary>
    BadPanel,

    /// <summary>Below the least stake or above the most (the owner's Q3).</summary>
    BadStake,

    /// <summary>An automatic cash-out rate outside what the client can choose.</summary>
    BadRate,
}

/// <summary>What a bet may be, checked before anything reaches the database (docs/THIET-KE-AVIATOR.md §3.4).</summary>
public static class BetAdmission
{
    /// <summary>The owner's least stake a bet (Q3, 2026-11-01): the client's smallest chip (AviatorGamePlayBetTable.ts:206).</summary>
    public const long LeastStake = 1_000;

    /// <summary>The owner's most a panel may hold in a round (Q3): "All in" sends the whole balance (AviatorGamePlayBetTable.ts:265).</summary>
    public const long MostStake = 100_000_000;

    /// <summary>The client's first panel (AviatorGamePlayBetDefault.ts <c>_betId</c>).</summary>
    public const int PanelOne = 1;

    /// <summary>The client's second panel.</summary>
    public const int PanelTwo = 2;

    /// <summary>The least rate the client can choose: 1.01 (AviatorHelper.ts:61-112).</summary>
    public const int LeastAutoRate = 101;

    /// <summary>The most rate the client can choose: 99.99.</summary>
    public const int MostAutoRate = 9_999;

    public static bool IsPanel(long panel) => panel is PanelOne or PanelTwo;

    public static BetVerdict Check(long panel, long stake, int? autoRate)
    {
        if (!IsPanel(panel))
        {
            return BetVerdict.BadPanel;
        }

        if (stake is < LeastStake or > MostStake)
        {
            return BetVerdict.BadStake;
        }

        return IsAutoRate(autoRate) ? BetVerdict.Accepted : BetVerdict.BadRate;
    }

    /// <summary>No automatic rate, or one the client can choose.</summary>
    public static bool IsAutoRate(int? autoRate) => autoRate is null or (>= LeastAutoRate and <= MostAutoRate);

    /// <summary>
    /// The rate the client sent as a number of two decimals (Sun Phung's <c>mul</c>: Number("2.35"), AviatorGamePlayBetAutoSetupPanel.ts:116-119;
    /// Classic's <c>odd</c>: parseFloat("aa.bb"), Go88's T651/AviatorBoxBet.ts:485-507) in whole hundredths, at most <paramref name="cap"/>, the
    /// version's curve's. Zero is "none" (AviatorGamePlayBetTable.ts:258). False for anything else that is not a whole number of
    /// hundredths: a client never sends one, and rounding it could pay a rate nobody asked for.
    /// </summary>
    public static bool TryReadAutoRate(double wire, int cap, out int? rate)
    {
        rate = null;
        if (wire == 0)
        {
            return true;
        }

        if (!double.IsFinite(wire) || wire < 0 || wire > cap / 100.0)
        {
            return false;
        }

        var hundredths = Math.Round(wire * 100);
        if (Math.Abs((wire * 100) - hundredths) > 1e-6)
        {
            return false;
        }

        rate = (int)hundredths;
        return true;
    }
}
