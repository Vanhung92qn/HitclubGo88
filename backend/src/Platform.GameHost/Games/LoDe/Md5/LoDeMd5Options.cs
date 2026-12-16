using System.Globalization;
using Games.LoDe;
using Games.LoDe.Md5;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// One stream of Siêu Tốc MD5 as the client's <c>/games</c> names it (docs/cong/go88/HOP-DONG-LO-DE.md §5.3): its id is its period in
/// MINUTES — the client counts a draw as 60 × id seconds (SC:3559) and Nuôi số has 1, 3 and 5 written in (NSS:19-28) — and its name is
/// what the results popup puts after "Siêu tốc " (SKQ:34-35) and looks the stream up by (SC:1073-1079): every name differs.
/// </summary>
internal sealed record LoDeMd5Stream(int Id, string Name)
{
    public DrawStreamSchedule Schedule { get; } = new(Id * 60);

    /// <summary>The stream's column value in game.lode_draw: the client's id, "1", "3" or "5".</summary>
    public string Key => Id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What Siêu Tốc MD5 (2303) is played under: 303's three streams of one, three and five minutes (contract §5.3), the North's sheet,
/// and no reveal window — a draw is settled as it closes, and the frame 201 follows the settlement (§6.2): the client's own popup
/// shows the sheet for eleven seconds after it. Not configurable: nobody asked for it, and a change is the owner's decision.
/// </summary>
internal sealed record LoDeMd5Options(IReadOnlyList<LoDeMd5Stream> Streams)
{
    public const short GameId = LoDeMd5Game.GameId;

    /// <summary>Every sheet of the game: the client's popup and result table have the North's 27 numbers (contract §5.6).</summary>
    public const Region SheetRegion = Region.North;

    /// <summary>How many draws ahead of the open one a Nuôi số order may buy (NSS:28: one to twenty).</summary>
    public const int MostSessionsAhead = 20;

    public static LoDeMd5Options Production { get; } = new(
        [
            new LoDeMd5Stream(1, "1 phút"),
            new LoDeMd5Stream(3, "3 phút"),
            new LoDeMd5Stream(5, "5 phút"),
        ]);

    /// <summary>The stream of a client's game id (<c>gameId</c>, <c>{id}</c>, <c>gid</c>); null for an id that is none of them.</summary>
    public LoDeMd5Stream? StreamOf(int id) => Streams.FirstOrDefault(stream => stream.Id == id);

    /// <summary>The plan of a draw of <paramref name="stream"/>: it takes tickets for a period up to its close, and is settled at its close.</summary>
    public static LoDeDrawPlan PlanOf(LoDeMd5Stream stream, StreamDraw draw)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new LoDeDrawPlan(stream.Key, draw.Key, draw.Day, SheetRegion, draw.ClosesAt - stream.Schedule.Period, draw.ClosesAt, draw.ClosesAt);
    }
}
