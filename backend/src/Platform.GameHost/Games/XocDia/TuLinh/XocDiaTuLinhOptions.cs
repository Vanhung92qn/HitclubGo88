using Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>
/// What one room shows and takes: its minimum stake (copied into each round's row at the open), whether the client is shown
/// the round's MD5, and its gates — 6 (Chẵn, Lẻ and the four "vị") or 7 (with Sấp Đôi, eid 6).
/// </summary>
internal sealed record XocDiaTuLinhRoomOptions(long MinimumStake, bool Md5Shown, int Gates)
{
    /// <summary>Whether a bet on <paramref name="gateId"/> is one this room's table shows: Sấp Đôi only in a room of seven.</summary>
    public bool Shows(int gateId) => gateId >= 0 && gateId < Gates;
}

/// <summary>
/// What Xóc Đĩa's rounds are played under (docs/THIET-KE-XOC-DIA.md §4.2, §4.11, §4.13, approved 2026-10-15): one schedule
/// for the four rooms — betting 20 s, the owner's choice; the other phases estimates to tune at runtime — and each room's
/// options. The rules, the paytable and how a result is drawn are the same in every room; a room differs only in what it
/// shows and takes. Not configurable: a change is a decision.
/// </summary>
internal sealed record XocDiaTuLinhOptions(RoundSchedule Schedule, IReadOnlyDictionary<XocDiaTuLinhRoom, XocDiaTuLinhRoomOptions> Rooms)
{
    /// <summary>Tứ Linh's game, the client's gid 14: its rounds' game_id, its rows in game.lease and game.game_switch.</summary>
    public const short GameId = (short)XocDiaTuLinhWire.GameId;

    /// <summary>The four rooms, in the order a driver's turn steps them.</summary>
    public static IReadOnlyList<XocDiaTuLinhRoom> AllRooms { get; } = Enum.GetValues<XocDiaTuLinhRoom>();

    /// <summary>
    /// MD5 shown in Hoa Chu Tước and Hải Huyền Vũ, not in Hoàng Kim Long and Phong Bạch Hổ (§4.11 — what is shown, never
    /// how the result is drawn). Sấp Đôi in the MD5 rooms only, as the original (owner: "bê nguyên xi", 2026-10-15): the
    /// client always lays Hoàng Kim Long out with six gates (XocDiaTuLinhGameView.ts:704-708), and ships the seven-gate art
    /// in one pack with the MD5 panel (data/sprites/xdtl_images_packed_md5). The minimum is Sicbo's 1,000 in every room until
    /// the owner sets each room's own.
    /// </summary>
    public static XocDiaTuLinhOptions Production { get; } = new(
        RoundSchedule.Default,
        new Dictionary<XocDiaTuLinhRoom, XocDiaTuLinhRoomOptions>
        {
            [XocDiaTuLinhRoom.HoangKimLong] = new(MinimumStake: 1_000, Md5Shown: false, Gates: 6),
            [XocDiaTuLinhRoom.HoaChuTuoc] = new(MinimumStake: 1_000, Md5Shown: true, Gates: 7),
            [XocDiaTuLinhRoom.HaiHuyenVu] = new(MinimumStake: 1_000, Md5Shown: true, Gates: 7),
            [XocDiaTuLinhRoom.PhongBachHo] = new(MinimumStake: 1_000, Md5Shown: false, Gates: 6),
        });

    public XocDiaTuLinhRoomOptions Of(XocDiaTuLinhRoom room) =>
        Rooms.TryGetValue(room, out var options) ? options : throw new ArgumentOutOfRangeException(nameof(room), room, "A room without options.");
}
