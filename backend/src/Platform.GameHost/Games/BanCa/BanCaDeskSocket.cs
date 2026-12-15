using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// A desk's socket, admitted by its ticket (docs/HOP-DONG-BAN-CA.md §4): 3001 sits it at its session's desk (2001, 2002), 2008
/// leaves (the session closes and pays back), 2052 and 2038 hide and show the app — one at a time, in order, off the read loop.
/// The shots go to its seat ON the read loop: a fire (2005) and a hit (2007) are taken or dropped in memory at once; their money
/// is the seat's batch (<see cref="BanCaSeat"/>). Bullets of a skill gun (a <c>sid</c>) come with plan steps G and H. The frames its
/// version's bundle reads its own way are its host's dialect's (<paramref name="wire"/>).
/// </summary>
internal sealed partial class BanCaDeskSocket(
    BanCaConnection connection, BanCaSessionRow session, BanCaDesks desks, IBanCaWire wire, BanCaServices services, ILogger logger)
    : IBanCaProtocol, IBanCaSocket
{
    /// <summary>Requests waiting for their turn: the client sends one 3001 per opening and a few hide/show; 32 is a flood.</summary>
    private const int QueueCapacity = 32;

    /// <summary>A desk retired between its opening and the sitting down is opened again, this many times at most.</summary>
    private const int SitAttempts = 3;

    /// <summary>More fish than a screen holds in one beam: a client that names more is cut there.</summary>
    private const int MostInBeam = 200;

    private readonly Channel<BanCaRequest> _requests = Channel.CreateBounded<BanCaRequest>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    private BanCaDesk? _desk;
    private BanCaSeat? _seat;
    private bool _gone;

    public long PlayerId => session.PlayerId;

    public long LoginId => session.LoginId;

    public long SessionId => session.Id;

    public short Seat => session.Seat;

    public Closing? OnRequest(BanCaRequest request)
    {
        switch (request.RequestId)
        {
            case BanCaWire.GameFire:
                // docs §6.1: {bmul, bid (float64), ag, staId, isMe, lfid, fty, sid?}; sid 64 a free bullet of the frog gun (§11).
                if (Volatile.Read(ref _seat) is { } shooter && request.Whole("bid") is { } bulletId && request.Real("ag") is { } angle)
                {
                    var sid = request.Whole("sid") ?? 0;
                    if (sid == 0 && request.Whole("bmul") is { } bet)
                    {
                        shooter.Fire(bulletId, bet, angle, request.Whole("lfid") ?? -1, request.Whole("fty") ?? 0);
                    }
                    else if (sid == BanCaWire.FrogGunSkill)
                    {
                        shooter.FireCannon(bulletId, angle, request.Whole("lfid") ?? -1, request.Whole("fty") ?? 0);
                    }
                }

                return null;

            case BanCaWire.GameCatchFish:
                // docs §7.1: {fid, mult, bid, fty, sid}; no position, angle, time nor seat. mult is the bullet's own (§2.5).
                if (Volatile.Read(ref _seat) is { } hitter && request.Whole("sid") is null or 0 or BanCaWire.FrogGunSkill
                    && request.Whole("fid") is { } fishId && request.Whole("bid") is { } hitBullet)
                {
                    hitter.Hit(hitBullet, fishId);
                }

                return null;

            case BanCaWire.GameSkill:
                // docs §9.1: {ag, lf: [fish ids] or [-1], sid: 1} — the laser; the client sends no other skill up.
                if (Volatile.Read(ref _seat) is { } laserer && request.Whole("sid") == BanCaWire.LaserSkill && request.Real("ag") is { } aim)
                {
                    laserer.Laser(aim, BeamOf(request));
                }

                return null;

            case BanCaWire.GameFrogGunTime:
                // docs §11: the winner closed the frog's popup — its gun's end, for the countdown.
                Volatile.Read(ref _seat)?.GunTime();
                return null;

            case BanCaWire.GameFrogGunGone:
                // docs §11: the gun's countdown ended — every seat hides it.
                Volatile.Read(ref _seat)?.GunGone();
                return null;

            case BanCaWire.GameJoinDesk or BanCaWire.GameExit or BanCaWire.GameHide or BanCaWire.GameShowAgain:
                return _requests.Writer.TryWrite(request) ? null : Closing.TooManyRequests;

            case BanCaWire.GameAutoBot:
                // The gen-B bundle's auto-fire popup waits behind a screen with no limit for this answer, its sender's alone (HĐ-B §9).
                if (wire.AutoBot() is { } settings)
                {
                    Send(settings);
                }

                return null;

            default:
                // 2800 (the tab closes: nothing to answer), and what the client sends that this server does not serve.
                return null;
        }
    }

    /// <summary>The fish a laser's beam crosses as its client names them (gfLaserBox.ts:29-41): ids ≥ 1, at most a screen's worth; −1 none.</summary>
    private static List<long> BeamOf(BanCaRequest request)
    {
        var beam = new List<long>();
        if (request.Content is not null && request.Content.TryGetPropertyValue("lf", out var node) && node is JsonArray ids)
        {
            foreach (var id in ids.Take(MostInBeam))
            {
                if (BanCaNumbers.TryInteger(id, out var fishId) && fishId >= 1)
                {
                    beam.Add(fishId);
                }
            }
        }

        return beam;
    }

    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            await foreach (var request in _requests.Reader.ReadAllAsync(stop))
            {
                try
                {
                    await HandleAsync(request, stop);
                }
                catch (Exception ex) when (!stop.IsCancellationRequested)
                {
                    var transient = DatabaseWork.IsTransient(ex);
                    if (transient)
                    {
                        Log.Transient(logger, SessionId, request.RequestId, DatabaseWork.Describe(ex));
                    }
                    else
                    {
                        Log.Failed(logger, SessionId, request.RequestId, ex);
                    }

                    Send(BanCaFrames.GameError(transient ? BanCaWire.Codes.ServerUnavailable : BanCaWire.Codes.Failed));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The socket ended.
        }
    }

    public void Released()
    {
        _requests.Writer.TryComplete();
        Volatile.Write(ref _gone, true);
        Volatile.Read(ref _desk)?.Detach(this);
    }

    /// <summary>
    /// The desk binds the socket to its seat, under its lock, BEFORE its first frame (2001, 2002): the client fires as soon as it
    /// has the 2002, and a shot that came before the binding would be lost.
    /// </summary>
    public void Seated(BanCaDesk desk, BanCaSeat seat)
    {
        Volatile.Write(ref _seat, seat);
        Volatile.Write(ref _desk, desk);
    }

    /// <summary>Frames to this socket, in order; a client that stopped reading is closed.</summary>
    public void Send(params JsonObject[] frames)
    {
        if (connection.Send(frames) is { } closing)
        {
            _ = connection.CloseAsync(closing);
        }
    }

    /// <summary>The version of the session's desk.</summary>
    public short GameId => session.GameId;

    public void Kick(int code, Closing closing) => connection.Kick(code, closing);

    public void Close(Closing closing) => _ = connection.CloseAsync(closing);

    /// <summary>
    /// Seated: its room's jackpot when it moved (2033, the dragon's and the frog's rooms), the gods' when they moved (2034, one a god, their
    /// room), and a notice for each pop (2036); then the desk hears the pops — a golden god's elsewhere vanishes its own (2057).
    /// </summary>
    public void Jackpots(BanCaJackpotNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        if (Volatile.Read(ref _desk) is not { } desk)
        {
            return;
        }

        var frames = new List<JsonObject>();
        if (news.Moved && desk.Boss is RoomBoss.Dragon or RoomBoss.Frog && news.Amounts.TryGetValue(desk.Rules.Kind, out var amount))
        {
            frames.Add(BanCaFrames.RoomJackpot(amount));
        }

        if (news.GodsMoved && desk.Boss == RoomBoss.Gods)
        {
            frames.AddRange(wire.GodJackpots(BanCaWire.GameGodJackpot, news.Gods));
        }

        frames.AddRange(news.Pops.Select(pop => wire.JackpotNotice(BanCaWire.GameNotify, pop)).OfType<JsonObject>());
        if (frames.Count > 0)
        {
            Send([.. frames]);
        }

        if (desk.Boss == RoomBoss.Gods && news.Pops.Count > 0)
        {
            desk.GodsPoppedElsewhere(news.Pops);
        }
    }

    private async Task HandleAsync(BanCaRequest request, CancellationToken cancellationToken)
    {
        var desk = Volatile.Read(ref _desk);
        switch (request.RequestId)
        {
            case BanCaWire.GameJoinDesk when desk is null:
                await SitAsync(cancellationToken);
                break;

            case BanCaWire.GameExit when desk is not null:
                Volatile.Write(ref _seat, null);
                await desk.ExitAsync(SessionId, Seat, cancellationToken);
                break;

            case BanCaWire.GameExit:
                // Leaving before sitting down: the session closes all the same, and the client hears its own 2008.
                await services.Database.BoundedAsync(ct => services.Store.CloseAsync(SessionId, ct), cancellationToken);
                Send(BanCaFrames.Exit(Seat));
                break;

            case BanCaWire.GameHide:
                desk?.Hide(this);
                break;

            case BanCaWire.GameShowAgain:
                desk?.Show(this);
                break;
        }
    }

    private async Task SitAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < SitAttempts; attempt++)
        {
            var desk = await desks.OpenAsync(session.DeskId, cancellationToken);
            var (retired, seat) = await desk.AttachAsync(this, cancellationToken);
            if (retired)
            {
                continue;
            }

            // Seated by the desk when it sat; a session closed meanwhile has no seat, and its socket's 2008 closes nothing more.
            Volatile.Write(ref _desk, desk);
            _ = seat;
            if (Volatile.Read(ref _gone))
            {
                // The socket ended while it sat down: it must not hold the seat for ever.
                desk.Detach(this);
            }

            return;
        }

        throw new InvalidOperationException($"Desk {session.DeskId} kept retiring while session {SessionId} sat down.");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá session {SessionId}: desk request {RequestId} failed for a passing reason, answered 2029 105: {Reason}")]
        public static partial void Transient(ILogger logger, long sessionId, int requestId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bắn Cá session {SessionId}: desk request {RequestId} failed, answered 2029 300")]
        public static partial void Failed(ILogger logger, long sessionId, int requestId, Exception exception);
    }
}
