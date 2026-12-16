namespace Games.Aviator.SunPhung;

/// <summary>
/// What is Sun Phung's own in Aviator's rules (Sunwin's client, bundle aviator): its curve and its jackpot, together its
/// <see cref="Version"/>. The sky it tells is <see cref="SunPhungFlightScript"/>, its jackpot's flight <see cref="SunPhungJackpotFlight"/>.
/// </summary>
public static class SunPhungRules
{
    /// <summary>Sunwin's Aviator, Sun Phung: feathers, meteorites, a damped curve, a jackpot.</summary>
    public const short GameId = 506;

    /// <summary>
    /// The client's curve: <c>calculateRate</c> (AviatorHelper.ts:15-18) is e^(GAME_SPEED · (1 − 0.0001 · s) · s), GAME_SPEED .058 by
    /// default (AviatorController.ts:106) and sent as <c>gsr</c>. Its cap is ×100: the client shows no more (AviatorGamePlayPanel.ts:494-495),
    /// the rules' "tối đa x100". It reaches the cap after 80.041 s of flight.
    /// </summary>
    public static RateCurve Curve { get; } = new(speedPerSecond: 0.058, dampingPerSecond: 0.0001, cap: 10_000);

    /// <summary>
    /// How much longer a round that popped the jackpot rests after its end: the client counts its rest and its jackpot's time then
    /// (<c>tFS</c> + <c>tfjp</c>, AviatorGamePlay.ts:165), and a round opened before that cuts the jackpot short (AviatorJackpotObject.ts:173-177).
    /// The client's own number, <c>JACKPOT_TIME</c> 7 (AviatorController.ts:95), sent as <c>tfjp</c>.
    /// </summary>
    public static TimeSpan JackpotRest { get; } = TimeSpan.FromSeconds(7);

    /// <summary>
    /// Sun Phung as the family's store plays it: its curve, the client's schedule (<see cref="RoundSchedule.Default"/>), an ordinary round
    /// flying to the cap, and a jackpot whose round has five feathers in its sky and crashes no sooner than they need
    /// (<see cref="SunPhungJackpotFlight.Crash"/>), resting <see cref="JackpotRest"/> longer, its open bets won at the crash (J6).
    /// </summary>
    public static AviatorVersion Version { get; } = new(
        Curve,
        RoundSchedule.Default,
        Curve.Cap,
        new AviatorJackpotRule(
            (crashRate, scriptSeed) => SunPhungJackpotFlight.Crash(crashRate, SunPhungFlightScript.Of(scriptSeed, jackpot: true)),
            JackpotRest,
            openBetsWinAtCrash: true));
}
