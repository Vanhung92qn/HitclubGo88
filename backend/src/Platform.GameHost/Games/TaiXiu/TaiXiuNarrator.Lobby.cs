using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>
/// The lobby icon's part of the narration (generation B's 1015 and 1016, docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9): the zones that sent
/// the lobby's 10001 and do not watch the game (<see cref="TaiXiuLobbyWatch"/>) are told a new round, the totals and the close — the
/// close with the window's 1003, after the COMMIT that closed the round, never before (CLAUDE.md rule 17) — and a fresh 1016 at every
/// retelling. Only for a wire whose icon follows the round (<see cref="ITaiXiuWire.ShowsLobby"/>): Sunwin's narrator never builds a
/// lobby frame, and no zone of its host follows one.
/// </summary>
internal sealed partial class TaiXiuNarrator
{
    // Under _gate: the zones whose lobby icon follows the round, and the array a narration is told from (as _telling).
    private readonly HashSet<TaiXiuLobbyWatch> _lobby = [];
    private TaiXiuLobbyWatch[]? _lobbyTelling;

    // Under _gate: the icon's 1016 as last built, served for SharedSnapshotLife within its version.
    private SharedSnapshot? _lobbyShared;

    // The loop's: the session whose ticker line was told, or not told for good (TellBigWinsAsync).
    private long _bigWinsToldFor;

    /// <summary>
    /// How long after a round's settlement its ticker line may still be told: a settlement this host read later than this — the database
    /// away, the host just started — is not told at all. The next round opens a few seconds after the settlement (its paying time from the
    /// close, RoundDriver.SettleDelay before it): told later, the line would come in the middle of another round.
    /// </summary>
    public static readonly TimeSpan BigWinsTellableFor = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Work loop, the lobby's 10001 of a generation-B zone: its icon follows the round from now on — suspended while the zone watches the
    /// game itself (its 1005). Its first turn is a 1016. A zone that follows already is told a fresh one: the client sends 10001 after
    /// every minigame LogIn, and redraws its icon from it.
    /// </summary>
    public TaiXiuLobbyWatch WatchFromLobby(IZoneWatches zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!wire.ShowsLobby)
        {
            throw new InvalidOperationException("This host's Tài Xỉu wire tells its lobby nothing: no zone of it follows the round from the lobby.");
        }

        if (zone.Watching(LobbyKey) is not TaiXiuLobbyWatch watch)
        {
            watch = new TaiXiuLobbyWatch(this, zone, suspended: zone.IsWatching(Plugin));
            zone.Watch(watch);
            lock (_gate)
            {
                _lobby.Add(watch);
                _lobbyTelling = null;
            }
        }

        long version;
        lock (_gate)
        {
            version = _version;
        }

        watch.Stale(version);
        return watch;
    }

    /// <summary>A lobby watch disposed — the zone's LogOut, a LogIn as another session, the socket's end: it is told nothing more.</summary>
    public void LeaveLobby(TaiXiuLobbyWatch watch)
    {
        lock (_gate)
        {
            if (_lobby.Remove(watch))
            {
                // Not held any longer by the array either: with it would stay its zone, and the session of its socket.
                _lobbyTelling = null;
            }
        }
    }

    /// <summary>The zones whose lobby icon follows the round now.</summary>
    public int LobbyWatching
    {
        get
        {
            lock (_gate)
            {
                return _lobby.Count;
            }
        }
    }

    /// <summary>A lobby watch whose frames can wait: its turn comes when the wake pump reaches it, paced with the zones of that narration.</summary>
    public void WakeLater(TaiXiuLobbyWatch watch, long version) => pump.Add(watch, version);

    /// <summary>
    /// The icon's 1016 as the round stands now, in <paramref name="codec"/>, with the version it shows — followed by the totals while
    /// betting: the icon reads no money from 1016 (T095/TXMinigameNode.ts:221-229), only from a 1015 (242-249). Built once per version
    /// for every zone, and served for <see cref="SharedSnapshotLife"/>: its clock moves. Null before the narrator told anything.
    /// </summary>
    public TaiXiuLobbyShown? LobbySnapshot(WebSocketMessageType codec)
    {
        var now = time.GetUtcNow();
        SharedSnapshot shared;
        lock (_gate)
        {
            if (_told is not { } told)
            {
                return null;
            }

            if (_lobbyShared is not { } built || built.Version != _version || now < built.At || now - built.At >= SharedSnapshotLife)
            {
                var snapshot = Describe(told, null, now);
                JsonArray[] frames = snapshot.Phase == TaiXiuPhase.Betting
                    ? [wire.LobbySnapshot(snapshot), wire.LobbyTotals(snapshot.Tai.Stake, snapshot.Xiu.Stake)]
                    : [wire.LobbySnapshot(snapshot)];
                built = _lobbyShared = new SharedSnapshot(_version, now, Shared.Of(frames));
            }

            shared = built;
        }

        return new TaiXiuLobbyShown(shared.Frames.In(codec), shared.Version);
    }

    /// <summary>Under _gate: the lobby watches a narration with lobby frames is told to; none without them, and none on a wire with no lobby.</summary>
    private TaiXiuLobbyWatch[] LobbyToTell(Shared? lobby) => lobby is null || _lobby.Count == 0 ? [] : _lobbyTelling ??= [.. _lobby];

    /// <summary>The lobby's frames of a narration told at <paramref name="version"/>, to every lobby watch.</summary>
    private static void TellLobby(TaiXiuLobbyWatch[] watching, Shared? lobby, long version, bool canWait, long? staleAfter)
    {
        if (lobby is null || watching.Length == 0)
        {
            return;
        }

        var paced = canWait && watching.Length > WakePump.Floor;
        foreach (var watch in watching)
        {
            watch.Offer(version, lobby.In(watch.Codec), paced, staleAfter);
        }
    }

    /// <summary>
    /// The lobby ticker's line of <paramref name="settled"/>, a round this loop just read go from closed to settled (generation B's cmd 10,
    /// <see cref="TaiXiuBigWins"/>): its biggest winners — a virtual table's guests among them (<see cref="ITaiXiuShownGuests.WinnersOf"/>) —,
    /// to every zone of THIS host that follows from the lobby — those watching the game
    /// as well: the ticker is the header's (<see cref="TaiXiuLobbyWatch.Announce"/>). Once a round on this host. Each zone lives on one host,
    /// and each host tells its own zones what it read from the database (this narrator's rule): a player is told a round once however many
    /// hosts run — two colours during a deploy included —, and no host waits on a lease or the bus for it. Nothing for a wire without a
    /// ticker (<see cref="ITaiXiuWire.BigWinLine"/>), nor without winners to read; nothing either for a settlement read more than
    /// <see cref="BigWinsTellableFor"/> late, nor for a round nobody won enough in. A read that fails is reported and the line not told —
    /// the guests' alone neither: the ticker is no part of the round, the narration goes on.
    /// </summary>
    private async Task TellBigWinsAsync(RoundRecord settled, CancellationToken stop)
    {
        if (wire.BigWinLine is not { } line || winners is null || settled.SettledAt is not { } settledAt || _bigWinsToldFor == settled.Sid)
        {
            return;
        }

        _bigWinsToldFor = settled.Sid;
        if (view.Since(settledAt) > BigWinsTellableFor)
        {
            metrics.Narrated("bigwins-late");
            return;
        }

        IReadOnlyList<TaiXiuRoundWinner> read;
        try
        {
            read = await database.BackgroundAsync(token => winners.ReadAsync(settled.Id, token), stop);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Report(ex);
            return;
        }

        // A virtual table's guests of the winning side join the round's own winners in one line-up (MD5's; the lead's way B, 2026-12-17): as
        // its plan has them, pure, the same on every host. A display name is one player's (uq_player_display_name), and a guest is no bet of
        // the round: no name is in both.
        var told = TaiXiuBigWins.Pick(guests is null ? read : [.. read, .. guests.WinnersOf(settled)]);
        if (told.Count == 0)
        {
            return;
        }

        var frame = Shared.Of(TaiXiuBigWins.Frame(line, told));
        TaiXiuLobbyWatch[] watching;
        lock (_gate)
        {
            watching = LobbyToTell(frame);
        }

        foreach (var watch in watching)
        {
            watch.Announce(frame.In(watch.Codec));
        }

        metrics.Narrated("bigwins");
    }

    /// <summary>A lobby frame of this narration, for a wire whose icon follows the round; null for any other: nothing is built.</summary>
    private Shared? Lobby(Func<JsonArray> frame) => wire.ShowsLobby ? Shared.Of(frame()) : null;
}
