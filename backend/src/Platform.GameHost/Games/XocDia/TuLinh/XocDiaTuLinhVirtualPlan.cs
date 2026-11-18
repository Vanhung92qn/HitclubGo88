namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Draws a Tứ Linh room's round of the virtual table: the family's plan (<see cref="XocDiaVirtualPlan"/>) with the owner's
/// numbers of the room (<see cref="XocDiaTuLinhVirtualShape"/>), the gates it shows, Tứ Linh's chips and Tứ Linh's salts.
/// </summary>
internal static class XocDiaTuLinhVirtualPlan
{
    /// <summary>The spread (σ of the logarithm) of one crowd flight around its share of its gate's money: the live flights'.</summary>
    public const double FlightSpread = XocDiaVirtualPlan.FlightSpread;

    private const ulong SeatSalt = 0x5D5D_5EA7_0000_0002UL;
    private const ulong CrowdSalt = 0x5D5D_C20D_0000_0003UL;

    /// <summary>Round <paramref name="roundId"/> of <paramref name="room"/> as the virtual table shows it (<see cref="XocDiaVirtualPlan.ForRound"/>).</summary>
    public static XocDiaVirtualRound ForRound(
        long roundId,
        XocDiaTuLinhRoom room,
        XocDiaTuLinhRoomOptions options,
        TimeSpan window,
        TimeSpan frame,
        IReadOnlyList<XocDiaGuest> guests,
        double fullness,
        int seats,
        long standingPlayersMoney,
        Func<long, long> moneyOf,
        int seatBetChance = Sicbo.SicboLiveShape.SeatBetChance)
    {
        ArgumentNullException.ThrowIfNull(options);
        return XocDiaVirtualPlan.ForRound(
            roundId,
            XocDiaTuLinhVirtualShape.Of(room),
            options.Shows,
            XocDiaTuLinhChips.Virtual,
            new XocDiaPlanSalts(SeatSalt, CrowdSalt),
            window,
            frame,
            guests,
            fullness,
            seats,
            standingPlayersMoney,
            moneyOf,
            seatBetChance);
    }

    /// <summary>The frames of a betting time (<see cref="XocDiaVirtualPlan.FramesOf"/>).</summary>
    public static int FramesOf(TimeSpan window, TimeSpan frame) => XocDiaVirtualPlan.FramesOf(window, frame);
}
