using System.Globalization;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// One stream of Lô Đề Nhanh as the client's game list names it (docs/HOP-DONG-LO-DE.md §2.2): its id is its period in
/// seconds — the client counts the id down as the draw's seconds (LDSTTimer.ts:77) — and its name is shown as it is, and
/// looked up by (LDSTGamePicker.ts:51-57): every name differs.
/// </summary>
internal sealed record LoDeSieuTocStream(DrawStreamSchedule Schedule, string Name)
{
    public int Id => Schedule.PeriodSeconds;

    /// <summary>The stream's column value in game.lode_draw: its period, as the client's game list id.</summary>
    public string Key => Id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What Lô Đề Nhanh (gid 303) is played under (docs/THIET-KE-LO-DE.md §5.1, approved 2026-10-28): three streams of one,
/// three and five minutes, a reveal window of 18 s after each close (the client's machine, HOP-DONG-LO-DE.md §2.4) — when
/// the draw is settled — and the North's sheet. Not configurable: nobody asked for it, and a change is the owner's decision.
/// </summary>
internal sealed record LoDeSieuTocOptions(IReadOnlyList<LoDeSieuTocStream> Streams, TimeSpan Reveal)
{
    public const short GameId = 303;

    /// <summary>Every sheet of the game: the client's machine and result table have the North's 27 numbers (contract §2.3).</summary>
    public const Region SheetRegion = Region.North;

    public static LoDeSieuTocOptions Production { get; } = new(
        [
            new LoDeSieuTocStream(new DrawStreamSchedule(60), "1 phút"),
            new LoDeSieuTocStream(new DrawStreamSchedule(180), "3 phút"),
            new LoDeSieuTocStream(new DrawStreamSchedule(300), "5 phút"),
        ],
        TimeSpan.FromSeconds(18));

    /// <summary>The stream of a client's game id (the path's <c>{gid}</c>); null for an id that is none of them.</summary>
    public LoDeSieuTocStream? StreamOf(int id) => Streams.FirstOrDefault(stream => stream.Id == id);
}
