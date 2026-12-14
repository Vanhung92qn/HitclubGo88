using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Live;

/// <summary>
/// A gen-B Live game's snapshot request (Tài Xỉu Live's 15000, Xóc Đĩa Live's 14000; docs/cong/go88/HOP-DONG-LIVE.md §7) while the
/// game is not served on that wire: answered with the game's snapshot under maintenance, its whole shape with <c>errC</c> 10005, so the
/// client shows its maintenance popup (L4a: the frames' rounds are L4b's). Nothing is read and nothing is written.
/// </summary>
internal sealed class LiveMaintenanceSnapshot(Func<JsonArray> frame) : IZoneCommandHandler
{
    /// <summary>
    /// The Live socket's snapshot requests, both games': 5 at once, then one every 2 s. The client asks once a game opens, once its
    /// maintenance ends and once the page regains its focus (TXLR:29-37 = T099/TXLiveRequestHandle.ts); over it a request is dropped
    /// unanswered, and the next focus asks again.
    /// </summary>
    public static readonly RequestBudget Snapshots = new("live gen-B snapshots", 5, TimeSpan.FromSeconds(2));

    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult(request.Reply(frame()));
}
