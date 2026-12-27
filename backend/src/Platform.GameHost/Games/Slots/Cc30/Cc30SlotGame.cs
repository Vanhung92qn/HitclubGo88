using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.Cc30;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots.Cc30;

/// <summary>What every version of the cc30 slot family shares on a host.</summary>
/// <param name="Switches">Read at a trial spin: a closed game has no trial play either.</param>
/// <param name="Clock">The trial frames' <c>bt</c> and <c>rt</c>.</param>
/// <param name="TrialRandom">The draws of trial play (<see cref="Cc30SlotTrialRandom"/>).</param>
internal sealed record Cc30SlotServices(
    Cc30SlotSessionStore Store,
    Cc30SlotPoolReader Pools,
    DatabaseWork Database,
    IGameSwitches Switches,
    Cc30Clock Clock,
    IRandomSource TrialRandom);

/// <summary>
/// One version of the cc30 slot family on the host's cc30 socket (<see cref="ICc30Game"/>; docs/THIET-KE-SLOT-CC30.md §4): its
/// rules and its frames, one instance a version, the family's seat for each socket that plays it. Names no gid.
/// </summary>
internal sealed class Cc30SlotGame(ICc30Slot slot, ICc30SlotFrames frames, Cc30SlotServices services, ILogger logger) : ICc30Game
{
    public string ServiceId => slot.ServiceId;

    /// <inheritdoc />
    public short GameId => slot.GameId;

    /// <summary>The slots' own "maintenance" (error-pushed [{cd 0029, cId}]): the client leaves the game.</summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(
            Cc30SlotWire.Error,
            new JsonArray(new JsonObject { [frames.Dialect.Code] = Cc30SlotWire.Maintenance, [frames.Dialect.CommandId] = commandId ?? string.Empty }),
            slot.ServiceId);

    /// <summary>
    /// The paid spin, a gamble round — a session of its own, staked out of the wallet (<see cref="Cc30SlotSessionStore.GambleAsync"/>) —
    /// and a trial session's first spin: refused to a person banned from the game (part B2, Q5), as a closed game's (0029).
    /// Every other request goes on — the session's later steps (fo, fg, mg, rg) and its glt.
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        Cc30SlotWire.NormalSpin,
        Cc30SlotWire.GambleSpin,
        Cc30SlotWire.TrialSpin,
        Cc30SlotWire.NormalSpinLong,
        Cc30SlotWire.GambleSpinLong,
        Cc30SlotWire.TrialSpinLong,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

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
/// A version's part of one cc30 socket of a logged-in player (docs/HOP-DONG-SLOT-CC30.md §3–§12): the join, the paid spin, the
/// later steps of the player's session, and a glt — each answered with the step the store committed (rule 19), every frame built
/// from that step alone; and trial play, in the socket's memory (<see cref="Cc30SlotTrial"/>). A database that fails or does not answer leaves the request unanswered: the client's wait runs out into
/// its panic, whose glt reads what the database holds (GSS:696-708).
/// </summary>
internal sealed partial class Cc30SlotSeat(Cc30Session socket, Cc30SlotGame game, Cc30SlotServices services, ILogger logger) : ICc30Seat
{
    /// <summary>Paid spins of this socket whose orders are kept, so that one sent again keeps its session id and its ledger key.</summary>
    private const int OrdersKept = 16;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Cc30SpinOrder> _orders = new(StringComparer.Ordinal);
    private readonly Queue<string> _ordered = new();
    private readonly Dictionary<string, Cc30GambleOrder> _gambles = new(StringComparer.Ordinal);
    private readonly Queue<string> _gambled = new();
    private bool _joined;

    // The socket's trial play of the version, made at its first trial request; a join or a leave of trial play starts it afresh.
    private Cc30SlotTrial? _trial;

    /// <summary>
    /// In the game — joined, or served a request of real play (<see cref="InTheGame"/>): the host renews the socket's token on its
    /// schedule for the lobby's popups (<see cref="Cc30Tokens"/>); the token the slot client keeps was pinned at the join
    /// (<see cref="Cc30Session.PinToken"/>), or kept when it came back on a socket opened again (Cc30Session.AcceptsAsync).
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

    /// <summary>
    /// A request of the version, by its short name: a client without USE_SHORT_PARAM sends the long one and the long keys, and
    /// this is where both spellings become the one the family works in (<see cref="Cc30SlotWire.ShortRequest"/>).
    /// </summary>
    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => Request(Cc30SlotWire.ShortRequest(eventName), data, commandId, stop);

    private Task Request(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30SlotWire.Join => JoinAsync(data, commandId, stop),
        Cc30SlotWire.NormalSpin => SpinAsync(data, commandId, stop),
        Cc30SlotWire.FreeSpinOption => StepAsync(PlayCommand.FreeSpinOption, Whole(data, Cc30SlotWire.OptionKey, Cc30SlotWire.OptionLongKey), commandId, stop),
        Cc30SlotWire.FreeSpin => StepAsync(PlayCommand.FreeSpin, 0, commandId, stop),
        Cc30SlotWire.MiniGame => StepAsync(PlayCommand.MiniGame, Whole(data, Cc30SlotWire.CellKey, Cc30SlotWire.CellLongKey), commandId, stop),
        Cc30SlotWire.Respin => StepAsync(PlayCommand.Respin, 0, commandId, stop),
        Cc30SlotWire.GambleSpin => GambleAsync(data, commandId, stop),
        Cc30SlotWire.LatestState => LatestAsync(stop),
        Cc30SlotWire.TrialSpin => TrialSpinAsync(data, commandId, stop),
        Cc30SlotWire.TrialFreeSpinOption => TrialStep(PlayCommand.FreeSpinOption, Whole(data, Cc30SlotWire.OptionKey, Cc30SlotWire.OptionLongKey), commandId),
        Cc30SlotWire.TrialFreeSpin => TrialStep(PlayCommand.FreeSpin, 0, commandId),
        Cc30SlotWire.TrialMiniGame => TrialStep(PlayCommand.MiniGame, Whole(data, Cc30SlotWire.CellKey, Cc30SlotWire.CellLongKey), commandId),
        Cc30SlotWire.TrialRespin => TrialStep(PlayCommand.Respin, 0, commandId),
        Cc30SlotWire.TrialGamble => TrialGamble(data, commandId),
        Cc30SlotWire.TrialLeave => TrialLeave(commandId),
        _ => Ignored(eventName),
    };

    /// <summary>Nothing held of the socket: its jackpots follow the channel it has open (<see cref="Cc30SlotJackpotPump"/>), its session the database.</summary>
    public void Released()
    {
    }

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
        var carries = await services.Database.BoundedAsync(ct => services.Store.CarriesOfAsync(socket.PlayerId, gameId, ct), stop);
        var gold = await socket.GoldAsync(stop);
        var jackpots = new JsonObject();
        foreach (var pool in pools)
        {
            jackpots[game.Frames.PoolKeyOf(pool.BetLevel, pool.Tier)] = pool.Amount;
        }

        // The wallet the client shows comes from the join alone on a client without USE_SHORT_PARAM (Director.js:306): it fills
        // this in itself only under useShortParam (GSS:1134-1139), and keeps its own count of it afterwards.
        var extend = game.Frames.Extend(carries);
        extend["metaDataUser"] = new JsonObject { ["currentWalletAmount"] = gold };
        var dialect = game.Frames.Dialect;
        var result = new JsonObject
        {
            [dialect.CommandId] = commandId,
            [dialect.ExtendData] = extend,
            [dialect.Jackpots] = jackpots,
            [dialect.Channel] = Cc30SlotWire.JackpotChannel(game.ServiceId),
        };
        if (open is not null)
        {
            result[socket.UserId] = game.Frames.Resume(open, socket.UserId);
        }

        lock (_lock)
        {
            // A join starts the client afresh, in real play (GSS:356): trial play, if it had any, is gone with its session.
            _joined = true;
            _trial = null;
        }

        socket.SendPrivate(Cc30SlotWire.JoinResult, result, game.ServiceId);
    }

    private async Task SpinAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        var betId = Cc30Session.Text(data, Cc30SlotWire.BetIdKey) ?? Cc30Session.Text(data, Cc30SlotWire.BetIdLongKey) ?? string.Empty;
        var order = await OrderAsync(commandId, betId, stop);
        var result = await services.Store.SpinAsync(order, stop);
        InTheGame();
        Answer(result, PlayCommand.NormalSpin, commandId);
        await WalletIfOverAsync(result, stop);
    }

    private async Task StepAsync(PlayCommand command, int argument, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        var result = await services.Store.AdvanceAsync(new Cc30StepOrder(game.Slot.GameId, socket.PlayerId, commandId, command, argument), stop);
        InTheGame();
        Answer(result, command, commandId);
        await WalletIfOverAsync(result, stop);
    }

    /// <summary>
    /// <c>gg</c>: one gamble round, which is a session of its own — or, where the request stakes nothing, the player taking
    /// their win instead (<see cref="CollectAsync"/>). What the round stakes is NOT taken from the request: the store reads the
    /// player's newest session under their account lock and stakes what it paid (<see cref="Cc30SlotSessionStore.GambleAsync"/>).
    /// A version with no gamble refuses every one of these.
    /// </summary>
    private async Task GambleAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        if (game.Slot is not ICc30SlotGamble)
        {
            Log.Refused(logger, PlayCommand.GambleSpin, Cc30SlotRefusal.OutOfTurn);
            Refuse(Cc30SlotRefusal.OutOfTurn, PlayCommand.GambleSpin, commandId);
            return;
        }

        var order = await GambleOrderAsync(commandId, Whole(data, Cc30SlotWire.CellKey, Cc30SlotWire.CellLongKey), stop);
        if (Stakes(data) == 0)
        {
            await CollectAsync(order, commandId, stop);
            return;
        }

        var result = await services.Store.GambleAsync(order, stop);
        InTheGame();
        Answer(result, PlayCommand.GambleSpin, commandId);
        await WalletIfOverAsync(result, stop);
    }

    /// <summary>
    /// The player collecting instead of gambling (<c>gg</c> with a <c>totalBet</c> of 0): no stake, no ledger entry, no row —
    /// the money was paid into the wallet by the session that won it. Answered with the version's own frame, built from the
    /// newest session so that the amount told is the one the player holds. Refused where there is nothing to collect, which is
    /// what a client that has lost track of its session would ask.
    /// </summary>
    private async Task CollectAsync(Cc30GambleOrder order, string commandId, CancellationToken stop)
    {
        var newest = await services.Database.BoundedAsync(ct => services.Store.NewestAsync(socket.PlayerId, game.Slot.GameId, ct), stop);
        InTheGame();
        if (newest is not { Finished: true, SessionWon: > 0 }
            || game.Frames.Collected(order.PublicId, newest.SessionWon, commandId) is not { } frame)
        {
            var refusal = newest is null ? Cc30SlotRefusal.NoSession : Cc30SlotRefusal.OutOfTurn;
            Log.Refused(logger, PlayCommand.GambleSpin, refusal);
            Refuse(refusal, PlayCommand.GambleSpin, commandId);
            return;
        }

        socket.SendPrivate(Cc30SlotWire.StateUpdated, game.Frames.Dialect.StateUpdated(game.ServiceId, frame), game.ServiceId);
    }

    /// <summary>
    /// A session over: after the frame that ends it, the socket is told its wallet as it now stands (Cc30Session.TellWalletAsync). The
    /// client opens its label at <c>isF</c> (docs/HOP-DONG-SLOT-CC30.md §11.4); a session that paid back exactly its bet sent nothing
    /// on the bus, and the label stood at the balance less the bet (seen on the real client, e2e/ongdo-flow.mjs).
    /// </summary>
    private Task WalletIfOverAsync(Cc30SlotResult result, CancellationToken stop) =>
        result.Played is { Finished: true } ? socket.TellWalletAsync(stop) : Task.CompletedTask;

    /// <summary>
    /// <c>state-pushed</c> (GSS:935-951): the newest step of the player's newest session, <c>cIdt</c> its command — the client takes it
    /// when that is the command it waits for, and asks again otherwise. Nothing played: no answer, as the client's panic expects.
    /// </summary>
    private async Task LatestAsync(CancellationToken stop)
    {
        var newest = await services.Database.BoundedAsync(ct => services.Store.NewestAsync(socket.PlayerId, game.Slot.GameId, ct), stop);
        InTheGame();
        if (newest is null)
        {
            return;
        }

        // A state-pushed is flat for both dialects (GSS:819-821). The short stack matches it by cIdt (gameCommandId after its
        // renaming); the long one by the step's own commandId and its lastEvent's, which the frame carries already.
        var frame = game.Frames.Step(newest, socket.UserId);
        if (!game.Frames.Dialect.NestsSteps)
        {
            frame["cIdt"] = newest.CommandId;
        }

        socket.SendPrivate(Cc30SlotWire.StatePushed, frame, game.ServiceId);
    }

    /// <summary>
    /// A request of real play served (ng, fo, fg, mg, rg, glt): the client is in the game though it may have sent no join on this
    /// socket — one opened again after a lost network is caught up by a glt and goes on playing (slot QA, 2026-11-21). Seated so,
    /// its token is renewed on the host's schedule as a joined socket's is; else the lobby's popups and the next reconnect's URL
    /// were left with a token that ran out (a 401).
    /// </summary>
    private void InTheGame()
    {
        lock (_lock)
        {
            _joined = true;
        }
    }

    private void Answer(Cc30SlotResult result, PlayCommand command, string commandId)
    {
        if (result.Played is { } played)
        {
            socket.SendPrivate(
                Cc30SlotWire.StateUpdated,
                game.Frames.Dialect.StateUpdated(game.ServiceId, game.Frames.Step(played, socket.UserId)),
                game.ServiceId);
            return;
        }

        Log.Refused(logger, command, result.Refusal);
        Refuse(result.Refusal, command, commandId);
    }

    /// <summary><c>error-pushed</c> [{cd, cId}] (GSS:849-865): the client matches it to its command by <c>cId</c> (GSS:668-669).</summary>
    private void Refuse(Cc30SlotRefusal? refusal, PlayCommand command, string commandId)
    {
        var code = refusal switch
        {
            Cc30SlotRefusal.InsufficientFunds => Cc30SlotWire.NotEnoughMoney,
            Cc30SlotRefusal.GameClosed => Cc30SlotWire.Maintenance,
            Cc30SlotRefusal.NoSession => Cc30SlotWire.NoSession,
            Cc30SlotRefusal.OutOfTurn when command == PlayCommand.FreeSpinOption => Cc30SlotWire.NoFreeSpinOption,
            Cc30SlotRefusal.OutOfTurn when command == PlayCommand.Respin => Cc30SlotWire.NoRespin,
            _ => Cc30SlotWire.SystemError,
        };
        var dialect = game.Frames.Dialect;
        socket.SendPrivate(Cc30SlotWire.Error, new JsonArray(new JsonObject { [dialect.Code] = code, [dialect.CommandId] = commandId }), game.ServiceId);
    }

    /// <summary>
    /// <c>ngt</c>: a trial session's first step (<see cref="Cc30SlotTrial"/>). A closed game has no trial play either — as a big
    /// slot's (SlotTrialCommand) — and one whose switch cannot be read is closed (CLAUDE.md rule 16); refused all the same: the
    /// client's wait for a trial step ends in its "system error" (GSS:196-202), sooner told than waited for. A command answered
    /// already is answered as it was.
    /// </summary>
    private async Task TrialSpinAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (commandId is null)
        {
            return;
        }

        var receivedAt = services.Clock.NowMilliseconds;
        var trial = Trial();
        if (trial.Answered(commandId) is { } answered)
        {
            socket.SendPrivate(Cc30SlotWire.StateUpdated, game.Frames.Dialect.StateUpdated(game.ServiceId, answered), game.ServiceId);
            return;
        }

        bool open;
        try
        {
            open = await services.Database.BoundedAsync(ct => services.Switches.ReadAsync(game.Slot.GameId, ct), stop) is { Open: true };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested)
        {
            Log.SwitchUnread(logger, game.ServiceId, DatabaseWork.Describe(ex));
            Refuse(Cc30SlotRefusal.Busy, PlayCommand.NormalSpin, commandId);
            return;
        }

        if (!open)
        {
            Log.TrialRefused(logger, PlayCommand.NormalSpin, Cc30SlotRefusal.GameClosed);
            Refuse(Cc30SlotRefusal.GameClosed, PlayCommand.NormalSpin, commandId);
            return;
        }

        var betId = Cc30Session.Text(data, Cc30SlotWire.BetIdKey) ?? Cc30Session.Text(data, Cc30SlotWire.BetIdLongKey) ?? string.Empty;
        TrialAnswer(trial.Spin(betId, commandId, services.TrialRandom, receivedAt, services.Clock.NowMilliseconds), PlayCommand.NormalSpin, commandId);
    }

    /// <summary><c>fot</c>, <c>fgt</c>, <c>mgt</c>: a later step of the trial session, all in memory.</summary>
    private Task TrialStep(PlayCommand command, int argument, string? commandId)
    {
        if (commandId is not null)
        {
            var receivedAt = services.Clock.NowMilliseconds;
            TrialAnswer(
                Trial().Advance(command, argument, commandId, services.TrialRandom, receivedAt, services.Clock.NowMilliseconds),
                command,
                commandId);
        }

        return Task.CompletedTask;
    }

    /// <summary><c>lgt</c>: trial play ends, its session and its pools with it; answered "left" (GSS:963-967) whatever there was.</summary>
    private Task TrialLeave(string? commandId)
    {
        if (commandId is null)
        {
            return Task.CompletedTask;
        }

        lock (_lock)
        {
            _trial = null;
        }

        socket.SendPrivate(
            Cc30SlotWire.TrialLeft,
            new JsonObject { ["cId"] = commandId, [Cc30SlotWire.TrialLeftKey] = Cc30SlotWire.TrialLeftDone },
            game.ServiceId);
        return Task.CompletedTask;
    }

    private Cc30SlotTrial Trial()
    {
        lock (_lock)
        {
            return _trial ??= new Cc30SlotTrial(game.Slot, game.Frames, socket.UserId);
        }
    }

    private void TrialAnswer(Cc30SlotTrialAnswer answer, PlayCommand command, string commandId)
    {
        if (answer.Frame is { } frame)
        {
            socket.SendPrivate(Cc30SlotWire.StateUpdated, game.Frames.Dialect.StateUpdated(game.ServiceId, frame), game.ServiceId);
            return;
        }

        Log.TrialRefused(logger, command, answer.Refusal);
        Refuse(answer.Refusal, command, commandId);
    }

    /// <summary><c>ggt</c>: a gamble round of trial play, all in memory (<see cref="Cc30SlotTrial"/>).</summary>
    private Task TrialGamble(JsonObject data, string? commandId)
    {
        if (commandId is not null)
        {
            var receivedAt = services.Clock.NowMilliseconds;
            TrialAnswer(
                Trial().Gamble(
                    Whole(data, Cc30SlotWire.CellKey, Cc30SlotWire.CellLongKey),
                    Stakes(data),
                    commandId,
                    services.TrialRandom,
                    receivedAt,
                    services.Clock.NowMilliseconds),
                PlayCommand.GambleSpin,
                commandId);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// What a gamble request says it stakes (<c>totalBet</c>). 🔴 Read for ONE thing: whether it is zero, which is the player
    /// collecting. A request with no number, or one that is not a whole number, reads as zero — collecting moves no money, so
    /// the unreadable request fails closed (CLAUDE.md §3.2 rule 16).
    /// </summary>
    private static long Stakes(JsonObject data) => data[Cc30SlotWire.StakeLongKey] switch
    {
        JsonValue value when value.TryGetValue<long>(out var number) => number,
        JsonValue value when value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => 0,
    };

    /// <summary>
    /// The order of a gamble round: a session id and a public id of its own, kept by command id as a paid spin's is, so the
    /// same command sent again on this socket asks for the same round — and a collect sent again is answered with the same
    /// frame.
    /// </summary>
    private async Task<Cc30GambleOrder> GambleOrderAsync(string commandId, int option, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_gambles.TryGetValue(commandId, out var kept) && kept.Option == option)
            {
                return kept;
            }
        }

        var sessionId = await services.Database.BoundedAsync(ct => services.Store.NextSessionIdAsync(ct), stop);
        var order = new Cc30GambleOrder(sessionId, Guid.NewGuid(), game.Slot.GameId, socket.PlayerId, socket.LoginId, option, commandId);
        lock (_lock)
        {
            if (_gambles.TryAdd(commandId, order))
            {
                _gambled.Enqueue(commandId);
                while (_gambled.Count > OrdersKept)
                {
                    _gambles.Remove(_gambled.Dequeue());
                }
            }

            return _gambles[commandId];
        }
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

    /// <summary>
    /// A request's whole number (<c>opt</c>, <c>cOp</c>, or the long <c>option</c>, <c>openCell</c>), written as a number or as
    /// text; −1 when it is neither.
    /// </summary>
    private static int Whole(JsonObject data, string key, string longKey) => (data[key] ?? data[longKey]) switch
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

        [LoggerMessage(Level = LogLevel.Information, Message = "cc30 slot trial {Command} refused: {Refusal}")]
        public static partial void TrialRefused(ILogger logger, PlayCommand command, Cc30SlotRefusal? refusal);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The switch of cc30 slot {Service} could not be read for a trial spin: {Reason}")]
        public static partial void SwitchUnread(ILogger logger, string service, string reason);
    }
}
