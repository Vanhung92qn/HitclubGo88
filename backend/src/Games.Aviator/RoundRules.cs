namespace Games.Aviator;

/// <summary>A bet still open when the round crashed.</summary>
public readonly record struct OpenBet(long BetId, long PlayerId, long Stake, int? AutoRate);

/// <summary>
/// What the crash made of an open bet: cashed out automatically at <see cref="Rate"/>, or lost (Rate null, nothing returned) — or, in a
/// round that popped the jackpot, won at the crash (<paramref name="Jackpot"/>: <see cref="Rate"/> the crash point).
/// </summary>
public readonly record struct SettledBet(long BetId, long PlayerId, long Stake, int? Rate, long Returned, bool Jackpot = false);

/// <summary>What a crash pays out of a round's escrow: to the players, and what is left over or missing to the house.</summary>
/// <param name="Bets">Each open bet's fate.</param>
/// <param name="Escrow">The open stakes: all the escrow still holds.</param>
/// <param name="Returned">What goes to the players.</param>
/// <param name="HouseNet">Escrow − Returned: what the house keeps, negative when it adds.</param>
public sealed record CrashOutcome(IReadOnlyList<SettledBet> Bets, long Escrow, long Returned, long HouseNet);

/// <summary>The crash, in whole coins (docs/THIET-KE-AVIATOR.md §6.3).</summary>
public static class RoundRules
{
    /// <summary>
    /// The fate of the bets still open at the crash of a round of <paramref name="version"/>: one with an automatic rate the bird reached
    /// is paid exactly that rate — however late the driver came — and the others are lost.
    /// </summary>
    public static CrashOutcome Crash(IEnumerable<OpenBet> open, int crashRate, AviatorVersion version) => Crash(open, crashRate, version, jackpot: false);

    /// <summary>
    /// <see cref="Crash(IEnumerable{OpenBet}, int, AviatorVersion)"/> for a round that popped the jackpot when <paramref name="jackpot"/>: nobody loses there —
    /// a bet the bird did not carry to its automatic rate wins at the crash, as the client draws it at the round's end
    /// (AviatorGamePlayBetDefault.ts:562-582; docs/THIET-KE-AVIATOR.md §17, J6).
    /// </summary>
    public static CrashOutcome Crash(IEnumerable<OpenBet> open, int crashRate, AviatorVersion version, bool jackpot)
    {
        ArgumentNullException.ThrowIfNull(open);
        var settled = new List<SettledBet>();
        long escrow = 0;
        long returned = 0;
        foreach (var bet in open)
        {
            escrow += bet.Stake;
            if (bet.AutoRate is { } rate && Payout.AutoWins(rate, crashRate))
            {
                var won = Payout.Won(bet.Stake, rate, version);
                returned += won;
                settled.Add(new SettledBet(bet.BetId, bet.PlayerId, bet.Stake, rate, won));
            }
            else if (jackpot)
            {
                var won = Payout.Won(bet.Stake, crashRate, version);
                returned += won;
                settled.Add(new SettledBet(bet.BetId, bet.PlayerId, bet.Stake, crashRate, won, Jackpot: true));
            }
            else
            {
                settled.Add(new SettledBet(bet.BetId, bet.PlayerId, bet.Stake, null, 0));
            }
        }

        return new CrashOutcome(settled, escrow, returned, escrow - returned);
    }
}
