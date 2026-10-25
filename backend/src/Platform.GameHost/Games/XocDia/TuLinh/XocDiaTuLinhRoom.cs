namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// Tứ Linh's four rooms, by the index game.xocdia_round.room holds for game 14 (V023): what the family's stores take as a room
/// (<c>(short)room</c>) and give back (<c>(XocDiaTuLinhRoom)round.Room</c>).
/// </summary>
public enum XocDiaTuLinhRoom : short
{
    /// <summary>Hoàng Kim Long (VIP): the jackpot room, no MD5 shown.</summary>
    HoangKimLong = 0,

    /// <summary>Hoa Chu Tước: MD5 shown.</summary>
    HoaChuTuoc = 1,

    /// <summary>Hải Huyền Vũ: MD5 shown.</summary>
    HaiHuyenVu = 2,

    /// <summary>Phong Bạch Hổ: no MD5 shown.</summary>
    PhongBachHo = 3,
}

/// <summary>What Tứ Linh names of its rooms beyond their index.</summary>
internal static class XocDiaTuLinhRooms
{
    /// <summary>
    /// The room's tag in the family's numbers (<see cref="XocDiaMetrics.Transition"/>): a string of four — never the enum's
    /// boxing per call, never a value outside the four.
    /// </summary>
    public static string Tag(XocDiaTuLinhRoom room) => room switch
    {
        XocDiaTuLinhRoom.HoangKimLong => "hoang-kim-long",
        XocDiaTuLinhRoom.HoaChuTuoc => "hoa-chu-tuoc",
        XocDiaTuLinhRoom.HaiHuyenVu => "hai-huyen-vu",
        XocDiaTuLinhRoom.PhongBachHo => "phong-bach-ho",
        _ => throw new ArgumentOutOfRangeException(nameof(room), room, "Not one of the four rooms."),
    };
}
