namespace Games.Aviator.SunPhung;

/// <summary>
/// What is Sun Phung's own in Aviator's rules (Sunwin's client, bundle aviator): its curve. The sky it tells is
/// <see cref="SunPhungFlightScript"/>, its jackpot's flight <see cref="SunPhungJackpotFlight"/>.
/// </summary>
public static class SunPhungRules
{
    /// <summary>
    /// The client's curve: <c>calculateRate</c> (AviatorHelper.ts:15-18) is e^(GAME_SPEED · (1 − 0.0001 · s) · s), GAME_SPEED .058 by
    /// default (AviatorController.ts:106) and sent as <c>gsr</c>. It reaches the cap after 80.041 s of flight.
    /// </summary>
    public static RateCurve Curve { get; } = new(speedPerSecond: 0.058, dampingPerSecond: 0.0001);
}
