using Games.XocDia;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// The numbers of Tứ Linh's virtual table: each room's (<see cref="Of"/>, the owner's table of 2026-10-15); the rhythm the
/// crowd bets in is the family's (<see cref="XocDiaVirtualRhythm"/>, the Sicbo live table's), forwarded here.
/// </summary>
internal static class XocDiaTuLinhVirtualShape
{
    /// <summary>
    /// The guests of the whole game at the peak — Hoàng Kim Long's 60 and 35 in each other room: what the crowd's names set aside
    /// for game 14 are sized for (<c>Crowd:Uses:14</c>, its seats and its guests together).
    /// </summary>
    public static int GuestsAtPeak => XocDiaTuLinhOptions.AllRooms.Sum(room => Of(room).GuestsAtPeak);

    /// <summary>
    /// The game's seat names, as many at any hour — Hoàng Kim Long's 14 candidates and 20 regulars in each other room: what
    /// <c>Crowd:Uses:14:Seats:Size</c> is set to.
    /// </summary>
    public static int SeatNames => XocDiaTuLinhOptions.AllRooms.Sum(room => Of(room).SeatNames);

    /// <summary>
    /// Hoàng Kim Long, the VIP room: ~900–1,000 at the peak, seats of 100–200 million, Chẵn and Lẻ 100–200 million a gate, the
    /// other gates tens of millions to 100 million. The three others: some 30–40 at the peak (owner, 2026-10-15) — now some 55,
    /// their 20 regulars there at any hour so that their seats are full when quiet (2026-10-16) — guests of 1–20 million, Chẵn
    /// and Lẻ 5–30 million a gate, the other gates 0.5–5 million.
    /// </summary>
    public static XocDiaRoomShape Of(XocDiaTuLinhRoom room) => room switch
    {
        XocDiaTuLinhRoom.HoangKimLong => Long,
        XocDiaTuLinhRoom.HoaChuTuoc or XocDiaTuLinhRoom.HaiHuyenVu or XocDiaTuLinhRoom.PhongBachHo => Small,
        _ => throw new ArgumentOutOfRangeException(nameof(room), room, "Not one of the four rooms."),
    };

    /// <summary>The family of gate <paramref name="eid"/> (<see cref="XocDiaVirtualRhythm.FamilyOf"/>).</summary>
    public static XocDiaGateFamily FamilyOf(int eid) => XocDiaVirtualRhythm.FamilyOf(eid);

    /// <summary>The Sicbo family whose live numbers a family is drawn with.</summary>
    public static GateFamily LiveFamilyOf(XocDiaGateFamily family) => XocDiaVirtualRhythm.LiveFamilyOf(family);

    /// <summary>The share of a round's crowd money in by <paramref name="time"/>: the live ramp.</summary>
    public static double Ramp(double time) => XocDiaVirtualRhythm.Ramp(time);

    /// <summary>The crowd's flights a gate of <paramref name="family"/> gets a second at the peak.</summary>
    public static double FlightsASecond(XocDiaGateFamily family) => XocDiaVirtualRhythm.FlightsASecond(family);

    /// <summary>A seated guest bets in this many rounds of a hundred.</summary>
    public static int SeatBetChance => XocDiaVirtualRhythm.SeatBetChance;

    /// <summary>A seated guest's clicks a round, their median.</summary>
    public static int SeatEntriesMedian => XocDiaVirtualRhythm.SeatEntriesMedian;

    /// <summary>The most clicks a seated guest makes a round.</summary>
    public static int SeatEntriesMost => XocDiaVirtualRhythm.SeatEntriesMost;

    /// <summary>The spread of a seated guest's clicks a round.</summary>
    public static double SeatEntriesSpread => XocDiaVirtualRhythm.SeatEntriesSpread;

    /// <summary>How often a seated guest clicks a gate it already holds (per cent).</summary>
    public static int SeatAddsToHeld => XocDiaVirtualRhythm.SeatAddsToHeld;

    /// <summary>How often a seated guest's new gate is Chẵn or Lẻ (per cent).</summary>
    public const int SeatEvenOddShare = XocDiaVirtualRhythm.SeatEvenOddShare;

    private static readonly XocDiaRoomShape Long = new(
        GuestsAtPeak: 60,
        SeatNames: 14,
        AudienceShare: 0.90,
        FlightScale: 1.0,
        EvenOddMedian: 150_000_000,
        EvenOddSpread: 0.2,
        SideMedian: 50_000_000,
        SideSpread: 0.45,
        MoneyMedian: 50_000_000,
        MoneySpread: 0.75,
        LeastMoney: 5_000_000,
        MostMoney: BotSeats.MaxSeatMoney,
        SeatAmountMedian: 2_000_000,
        SeatAmountSpread: 1.0,
        SeatAmountMost: 50_000_000,
        SeatLeastMoney: 100_000_000);

    // 20 regulars: with the quietest hour's 4 standing guests (15 × 0.28), fewer than eight in the room in ~0.004 % of the
    // rounds (Poisson(24.2) ≤ 7) — against ~93 % with the standing guests alone.
    private static readonly XocDiaRoomShape Small = new(
        GuestsAtPeak: 35,
        SeatNames: 20,
        AudienceShare: 0.02,
        FlightScale: 0.25,
        EvenOddMedian: 12_000_000,
        EvenOddSpread: 0.5,
        SideMedian: 1_500_000,
        SideSpread: 0.6,
        MoneyMedian: 4_000_000,
        MoneySpread: 0.8,
        LeastMoney: 1_000_000,
        MostMoney: 20_000_000,
        SeatAmountMedian: 100_000,
        SeatAmountSpread: 1.0,
        SeatAmountMost: 5_000_000,
        SeatLeastMoney: 1_000_000);

    /// <summary>
    /// What one of Hoàng Kim Long's seat candidates comes with, its median: the seats' band, 100–200 million (owner, 2026-10-15),
    /// spread so that no two seats show the same sum (docs/THIET-KE-BOT-CHUNG.md §3.1, check 7).
    /// </summary>
    public const long CandidateMedian = 140_000_000;

    /// <summary>The spread (σ of the logarithm) of a seat candidate's money: within the band, rarely at its edges.</summary>
    public const double CandidateSpread = 0.2;
}
