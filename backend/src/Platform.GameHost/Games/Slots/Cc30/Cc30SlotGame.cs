using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots.Cc30;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>What every version of the cc30 slot family shares on a host.</summary>
internal sealed record Cc30SlotServices(Cc30SlotSessionStore Store, Cc30SlotPoolReader Pools, DatabaseWork Database, Cc30SlotRoom Room);

/// <summary>
/// One version of the cc30 slot family on the host's cc30 socket (<see cref="ICc30Game"/>; docs/THIET-KE-SLOT-CC30.md §4): its
/// rules and its frames, one instance a version, the family's seat for each socket that plays it. Names no gid.
/// </summary>
internal sealed class Cc30SlotGame(ICc30Slot slot, ICc30SlotFrames frames, Cc30SlotServices services, ILogger logger) : ICc30Game
{
    public string ServiceId => slot.ServiceId;

    public ICc30Slot Slot => slot;

    public ICc30SlotFrames Frames => frames;

    /// <summary>The channel the client opens for the version's jackpots (<c>gCN</c>), as its socket.io namespace.</summary>
    public string JackpotNamespace { get; } = Platform.Protocol.Cc30.Cc30Wire.NamespaceOf(Cc30SlotWire.JackpotChannel(slot.ServiceId));

    public ICc30Seat Seat(Cc30Session socket) => new Cc30SlotSeat(socket, this, services, logger);

    /// <summary>Nothing kept: the socket's own <c>wallet-updated</c> tells the client its balance after every step (HOP-DONG §11.4).</summary>
    public void Offer(PlayerBalances balances)
    {
    }
}

/// <summary>
/// A version's part of one cc30 socket of a logged-in player (docs/HOP-DONG-SLOT-CC30.md §3–§11): the join, the paid spin, the
/// later steps of the player's session, and a glt — each answered with the step the store committed (rule 19), every frame built
/// from that step alone. A database that fails or does not answer leaves the request unanswered: the client's wait runs out into
/// its panic, whose glt reads what the database holds (GSS:696-708).
/// </summary>
internal sealed partial class Cc30SlotSeat(Cc30Session socket, Cc30SlotGame game, Cc30SlotServices services, ILogger logger) : ICc30Seat
{
    /// <summary>Paid spins of this socket whose orders are kept, so that one sent again keeps its session id and its ledger key.</summary>
    private const int OrdersKept = 16;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Cc30SpinOrder> _orders = new(StringComparer.Ordinal);
    private readonly Queue<string> _ordered = new();
    private bool _joined;

    public Cc30Session Socket => socket;

    public Cc30SlotGame Game => game;

    /// <summary>
    /// Joined: the host renews the socket's token on its schedule for the lobby's popups (<see cref="Cc30Tokens"/>); the token the
    /// slot client keeps was pinned at the join (<see cref="Cc30Session.PinToken"/>).
    /// </summary>
    public bool Seated
    {
        get
        {
            lock (_lock)
            {
                return _joined;
            }
        }
    }

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30SlotWire.Join => JoinAsync(data, commandId, stop),
        Cc30SlotWire.NormalSpin => SpinAsync(data, commandId, stop),
        Cc30SlotWire.FreeSpinOption => StepAsync(PlayCommand.FreeSpinOption, Whole(data, Cc30SlotWire.OptionKey), commandId, stop),
        Cc30SlotWire.FreeSpin => StepAsync(PlayCommand.FreeSpin, 0, commandId, stop),
        Cc30SlotWire.MiniGame => StepAsync(PlayCommand.MiniGame, Whole(data, Cc30SlotWire.CellKey), commandId, stop),
        Cc30SlotWire.LatestState => LatestAsync(stop),
        _ => Ignored(eventName),
    };

    public void Released() => services.Room.Leave(this);

    /// <summary>
    /// <c>client-join-game-result</c> (GSS:867-887): the bets, every pool of the version, the jackpots' channel, and the player's open
    /// session for the client to resume. A closed game is joined all the same: its paid spin is what is refused (<c>0029</c>).
    /// </summary>
    private async Task JoinAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        if ((Cc30Session.Text(data, "tkn") ?? Cc30Session.Text(data, "token")) is { } token)
        {
            socket.PinToken(token);
        }

        var gameId = game.Slot.GameId;
        var pools = await services.Database.BoundedAsync(ct => services.Pools.ReadAsync(gameId, ct), stop);
        var open = await services.Database.BoundedAsync(ct => services.Store.OpenSessionOfAsync(socket.PlayerId, gameId, ct), stop);
        var jackpots = new JsonObject();
        foreach (var pool in pools)
        {
            jackpots[Cc30SlotFrame.PoolKey(game.ServiceId, pool.BetLevel, pool.Tier)] = pool.Amount;
        }

        var result = new JsonObject
        {
            ["cId"] = commandId,
            ["exD"] = game.Frames.Extend(),
            ["jp"] = jackpots,
            ["gCN"] = Cc30SlotWire.JackpotChannel(game.ServiceId),
        };
        if (open is not null)
        {
            result[socket.UserId] = game.Frames.Resume(open, socket.UserId);
        }

        lock (_lock)
        {
            _joined = true;
        }

        services.Room.Join(this);
        socket.SendPrivate(Cc30SlotWire.JoinResult, result, game.ServiceId);
    }

    private async Task SpinAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        var betId = Cc30Session.Text(data, Cc30SlotWire.BetIdKey) ?? string.Empty;
        var order = await OrderAsync(commandId, betId, stop);
        Answer(await services.Store.SpinAsync(order, stop), PlayCommand.NormalSpin, commandId);
    }

    private async Task StepAsync(PlayCommand command, int argument, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        Answer(
            await services.Store.AdvanceAsync(new Cc30StepOrder(game.Slot.GameId, socket.PlayerId, commandId, command, argument), stop),
            command,
            commandId);
    }

    /// <summary>
    /// <c>state-pushed</c> (GSS:935-951): the newest step of the player's newest session, <c>cIdt</c> its command — the client takes it
    /// when that is the command it waits for, and asks again otherwise. Nothing played: no answer, as the client's panic expects.
    /// </summary>
    private async Task LatestAsync(CancellationToken stop)
    {
        var newest = await services.Database.BoundedAsync(ct => services.Store.NewestAsync(socket.PlayerId, game.Slot.GameId, ct), stop);
        if (newest is null)
        {
            return;
        }

        var frame = game.Frames.Step(newest, socket.UserId);
        frame["cIdt"] = newest.CommandId;
        socket.SendPrivate(Cc30SlotWire.StatePushed, frame, game.ServiceId);
    }

    private void Answer(Cc30SlotResult result, PlayCommand command, string commandId)
    {
        if (result.Played is { } played)
        {
            socket.SendPrivate(Cc30SlotWire.StateUpdated, game.Frames.Step(played, socket.UserId), game.ServiceId);
            return;
        }

        var code = result.Refusal switch
        {
            Cc30SlotRefusal.InsufficientFunds => Cc30SlotWire.NotEnoughMoney,
            Cc30SlotRefusal.GameClosed => Cc30SlotWire.Maintenance,
            Cc30SlotRefusal.NoSession => Cc30SlotWire.NoSession,
            Cc30SlotRefusal.OutOfTurn when command == PlayCommand.FreeSpinOption => Cc30SlotWire.NoFreeSpinOption,
            _ => Cc30SlotWire.SystemError,
        };
        Log.Refused(logger, command, result.Refusal);
        socket.SendPrivate(Cc30SlotWire.Error, new JsonArray(new JsonObject { ["cd"] = code, ["cId"] = commandId }), game.ServiceId);
    }

    /// <summary>The order of a paid spin: kept by its command id, so the same command sent again on this socket is the same order.</summary>
    private async Task<Cc30SpinOrder> OrderAsync(string commandId, string betId, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_orders.TryGetValue(commandId, out var kept) && kept.BetId == betId)
            {
                return kept;
            }
        }

        var sessionId = await services.Database.BoundedAsync(ct => services.Store.NextSessionIdAsync(ct), stop);
        var order = new Cc30SpinOrder(sessionId, Guid.NewGuid(), game.Slot.GameId, socket.PlayerId, socket.LoginId, betId, commandId);
        lock (_lock)
        {
            if (_orders.TryAdd(commandId, order))
            {
                _ordered.Enqueue(commandId);
                while (_ordered.Count > OrdersKept)
                {
                    _orders.Remove(_ordered.Dequeue());
                }
            }

            return _orders[commandId];
        }
    }

    /// <summary>A request's whole number (<c>opt</c>, <c>cOp</c>), written as a number or as text; −1 when it is neither.</summary>
    private static int Whole(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<int>(out var number) => number,
        JsonValue value when value.TryGetValue<string>(out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => -1,
    };

    private Task Ignored(string eventName)
    {
        Log.Ignored(logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "cc30 slot request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);

        [LoggerMessage(Level = LogLevel.Information, Message = "cc30 slot {Command} refused: {Refusal}")]
        public static partial void Refused(ILogger logger, PlayCommand command, Cc30SlotRefusal? refusal);
    }
}

/// <summary>The seats of the family that joined, for the jackpots' channel. Thread-safe.</summary>
internal sealed class Cc30SlotRoom
{
    private readonly Lock _lock = new();
    private readonly HashSet<Cc30SlotSeat> _seats = [];

    public void Join(Cc30SlotSeat seat)
    {
        lock (_lock)
        {
            _seats.Add(seat);
        }
    }

    public void Leave(Cc30SlotSeat seat)
    {
        lock (_lock)
        {
            _seats.Remove(seat);
        }
    }

    /// <summary>The seats of a version, a copy.</summary>
    public IReadOnlyList<Cc30SlotSeat> Of(Cc30SlotGame game)
    {
        lock (_lock)
        {
            return [.. _seats.Where(seat => ReferenceEquals(seat.Game, game))];
        }
    }
}
