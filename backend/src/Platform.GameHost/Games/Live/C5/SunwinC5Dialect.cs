using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Live;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The C5 game socket as Sunwin's pages speak it (docs/THIET-KE-LIVE.md §6.2): the URL names the game by the id its lane gives it
/// (<c>bc_77784</c>…), the token is the page's agent ticket (<see cref="LiveAgentTickets"/>), and a ticket that stands for nobody — or a
/// login that ended — is told <see cref="C5LiveSocket.TicketEndedFrame"/>; a refused bet or tip, or a voided round, the frame its seat built,
/// byte for byte as before the generation-B wire (C5SunwinRefusalFramesTests); nothing beyond its seat's frames (<see cref="C5Extras.None"/>).
/// </summary>
internal sealed class SunwinC5Dialect(LiveAgentTickets tickets) : IC5Dialect
{
    public byte[] NobodyFrame => C5LiveSocket.TicketEndedFrame;

    public byte[] LoginEndedFrame => C5LiveSocket.TicketEndedFrame;

    public string? WireGameIdOf(string urlGameId) => urlGameId;

    public JsonObject Refusal(string pageGameId, C5Refusal refusal, JsonObject sunwinFrame) => sunwinFrame;

    public JsonObject RoundVoided(string pageGameId, JsonObject sunwinFrame) => sunwinFrame;

    public C5Extras ExtrasOf(string pageGameId) => C5Extras.None;

    /// <summary>A Sunwin page's chat pings are dropped, as before the generation-B wire: its PONG comes every 30 s alone.</summary>
    public bool AnswersChatPing => false;

    /// <summary>A Sunwin page's chat frames as they always were.</summary>
    public C5ChatExtras ChatExtras => C5ChatExtras.None;

    public async Task<C5Admission> AdmitAsync(string token, CancellationToken cancellationToken) =>
        await tickets.ResolveAsync(token, cancellationToken) is { } player
            ? C5Admission.Admitted(player)
            : C5Admission.Refused(C5LiveSocket.TicketEndedFrame);
}
