using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// The 313 page as Sunwin's speaks it (docs/THIET-KE-VOLTA.md §B.5.6; wire: docs/HOP-DONG-VOLTA.md §3–§5), as before the generation-B wire
/// (SocketGatewayTests.VoltaSunwinWire): its token is its agent ticket (<see cref="LiveAgentTickets"/>), and an answer the host cannot give now
/// is a 503 — any status but 200 makes the page log in again 10 s later (r004/VoltaHttpManager.ts:582-606); its match is
/// <see cref="VoltaClassicFrames.Match"/>'s, without the MD5 or the result code (fields 29, 30: the page reads neither).
/// </summary>
internal sealed class VoltaClassicSunwinWire(LiveAgentTickets tickets) : IVoltaClassicWire
{
    public Task<Session?> PlayerOfAsync(string token, CancellationToken cancellationToken) => tickets.ResolveAsync(token, cancellationToken);

    public int UnreadStatus => StatusCodes.Status503ServiceUnavailable;

    public JsonObject MatchOf(VoltaMatchShown match, DateTimeOffset now) => VoltaClassicFrames.Match(match, now);
}
