namespace Platform.GameHost.Tables;

/// <summary>
/// A bot's recovery after a loss (docs/THIET-KE-BOT-GAME-BAI.md §12, owner 2026-10-28): told by the nets of its card
/// rounds settled in the business day, in the order they ended — the ledger's figures, never a count of this host's. The
/// bot enters once its net for the day is at minus the cap or below, and leaves once it is back at the exit or above;
/// between the two it stays as it was. The cap is a trigger, not a ceiling: the round that crosses it is played as any.
/// </summary>
internal static class BotRecovery
{
    /// <summary>Whether a bot whose day's settled rounds came to <paramref name="nets"/> is recovering now; a cap of 0 never recovers.</summary>
    /// <param name="exit">Where recovery ends; above <c>-lossCap</c> (the database's own rule, V094's ck_cbs_recovery_exit).</param>
    public static bool IsRecovering(IReadOnlyList<long> nets, long lossCap, long exit)
    {
        ArgumentNullException.ThrowIfNull(nets);
        if (lossCap <= 0)
        {
            return false;
        }

        var net = 0L;
        var recovering = false;
        foreach (var round in nets)
        {
            net += round;
            recovering = recovering ? net < exit : net <= -lossCap;
        }

        return recovering;
    }
}
