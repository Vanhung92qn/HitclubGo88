using System.Text.Json.Nodes;
using System.Threading.Channels;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// A desk's socket, admitted by its ticket (docs/HOP-DONG-BAN-CA.md §4): 3001 sits it at its session's desk (2001, 2002), 2008
/// leaves (the session closes and pays back), 2052 and 2038 hide and show the app. Requests are handled one at a time, in order,
/// off the read loop. The shots (2005, 2007) come with plan step E.
/// </summary>
internal sealed partial class BanCaDeskSocket(BanCaConnection connection, BanCaSessionRow session, BanCaDesks desks, BanCaServices services, ILogger logger)
    : IBanCaProtocol, IBanCaSocket
{
    /// <summary>Requests waiting for their turn: the client sends one 3001 per opening and a few hide/show; 32 is a flood.</summary>
    private const int QueueCapacity = 32;

    /// <summary>A desk retired between its opening and the sitting down is opened again, this many times at most.</summary>
    private const int SitAttempts = 3;

    private readonly Channel<BanCaRequest> _requests = Channel.CreateBounded<BanCaRequest>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });

    private BanCaDesk? _desk;
    private bool _gone;

    public long PlayerId => session.PlayerId;

    public long LoginId => session.LoginId;

    public long SessionId => session.Id;

    public short Seat => session.Seat;

    public Closing? OnRequest(BanCaRequest request) => request.RequestId switch
    {
        BanCaWire.GameJoinDesk or BanCaWire.GameExit or BanCaWire.GameHide or BanCaWire.GameShowAgain =>
            _requests.Writer.TryWrite(request) ? null : Closing.TooManyRequests,

        // 2800 (the tab closes: nothing to answer), and until step E the shots.
        _ => null,
    };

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

    /// <summary>Frames to this socket, in order; a client that stopped reading is closed.</summary>
    public void Send(params JsonObject[] frames)
    {
        if (connection.Send(frames) is { } closing)
        {
            _ = connection.CloseAsync(closing);
        }
    }

    public void Kick(int code, Closing closing) => connection.Kick(code, closing);

    public void Close(Closing closing) => _ = connection.CloseAsync(closing);

    private async Task HandleAsync(BanCaRequest request, CancellationToken cancellationToken)
    {
        var desk = Volatile.Read(ref _desk);
        switch (request.RequestId)
        {
            case BanCaWire.GameJoinDesk when desk is null:
                await SitAsync(cancellationToken);
                break;

            case BanCaWire.GameExit when desk is not null:
                await desk.ExitAsync(this, cancellationToken);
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
            if (await desk.AttachAsync(this, cancellationToken))
            {
                Volatile.Write(ref _desk, desk);
                if (Volatile.Read(ref _gone))
                {
                    // The socket ended while it sat down: it must not hold the seat for ever.
                    desk.Detach(this);
                }

                return;
            }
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
