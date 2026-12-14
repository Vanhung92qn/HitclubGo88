namespace Platform.GameHost.Realtime;

/// <summary>
/// A game whose icon in a generation-B lobby follows it from the lobby's 10001 to its 10002 or the zone's end (docs/cong/go88/HOP-DONG-LIVE.md
/// mục 0, under the table: the followers of 10001 as one list, the lead of the portals): Tài Xỉu's (1015 and 1016), Tài Xỉu Live's (10003),
/// Xóc Đĩa Live's (10004). Each follows through a watch of its own in the zone, under a key never on the wire, and leaves by it.
/// </summary>
internal interface ILobbyFollower
{
    /// <summary>Work loop, the zone's 10001: its icon follows the game from now on, and is told where it stands at its first turn.</summary>
    void Follow(IZoneWatches zone);

    /// <summary>Work loop, the zone's 10002: its icon is told nothing more until its next 10001. Nothing when it does not follow.</summary>
    void Leave(IZoneWatches zone);
}

/// <summary>
/// 10001 of a generation-B zone, [6,"MiniGame","lobbyPlugin",{cmd:10001}] after every minigame LogIn (WMH:111-137): the jackpots' as they
/// always were (<paramref name="jackpots"/>), and every icon of <paramref name="followers"/> follows its game from now on, each once. Over its
/// budget, the icons follow all the same — it costs no read — and the jackpots' part is refused as it was.
/// </summary>
internal sealed class LobbySubscribeCommand(IReadOnlyList<ILobbyFollower> followers, IZoneCommandHandler jackpots) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        Follow(request);
        return jackpots.HandleAsync(request, cancellationToken);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget)
        {
            Follow(request);
        }

        return jackpots is IZoneCommandRefusal refusal ? refusal.Refuse(request, why) : null;
    }

    private void Follow(ZoneRequest request)
    {
        if (request.Watches is { } zone)
        {
            foreach (var follower in followers)
            {
                follower.Follow(zone);
            }
        }
    }
}

/// <summary>
/// 10002 of a generation-B zone, [6,"MiniGame","lobbyPlugin",{cmd:10002}] as the lobby scene ends or before a minigame LogOut
/// (WSMiniGamesHandle.ts:59-61, 94-100): the client said it left the lobby — no icon of <paramref name="followers"/> is told anything more (each
/// one's watch disposed). Its next 10001 makes new ones: each told where its game stands, as at the first. The jackpots' watch stays as it
/// always was. Answered nothing.
/// </summary>
internal sealed class LobbyUnsubscribeCommand(IReadOnlyList<ILobbyFollower> followers) : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        Leave(request);
        return Task.FromResult<Closing?>(null);
    }

    /// <summary>Over its budget, the icons stop all the same: leaving costs nothing.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        Leave(request);
        return null;
    }

    private void Leave(ZoneRequest request)
    {
        if (request.Watches is { } zone)
        {
            foreach (var follower in followers)
            {
                follower.Leave(zone);
            }
        }
    }
}
