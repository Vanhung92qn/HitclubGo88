using System.Text.Json.Nodes;
using Games.TrenDuoi;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TrenDuoi;
using Platform.Protocol.TrenDuoi;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TrenDuoi;

/// <summary>What the client is told, in its language (docs/THIET-KE-TREN-DUOI.md §13).</summary>
internal static class TrenDuoiMessages
{
    public const string InsufficientFunds = "Không đủ tiền.";
    public const string Maintenance = "Game đang bảo trì.";
    public const string TooFast = "Thao tác quá nhanh.";
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";
    public const string AtCeiling = "Đã đạt mức tối đa, hãy nhấn Lượt mới";
    public const string SessionEnded = "Phiên đăng nhập đã kết thúc.";
    public const string NotAllowed = "Lựa chọn không hợp lệ.";
}

/// <summary>
/// Trên Dưới's requests on the minigame socket — [6,"MiniGame","updownPlugin",{cmd,…}] — as the zone table declares them
/// (docs/THIET-KE-TREN-DUOI.md §6). Answers go out only after the COMMIT (CLAUDE.md rule 19).
/// </summary>
internal sealed class TrenDuoiCommands(TrenDuoiSessionStore sessions, TrenDuoiNarrator narrator, DatabaseWork database, ILogger<TrenDuoiCommands> logger)
{
    /// <summary>
    /// A session's moves, per player over all its sockets: 10 at once, then one every 250 ms. The client's arrows are locked
    /// for at least half a second after each answer (TrenDuoiGameView.ts:422): far above a person.
    /// </summary>
    public static readonly RequestBudget Moves = new("trenduoi moves", 10, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>
    /// 1500: on every opening of the window, and 3 s after each session (TrenDuoiGameView.ts:253, 343-345, 460-463). 5 at
    /// once, then one every 2 s; over it answered by the narrator's next turn.
    /// </summary>
    public static readonly RequestBudget Infos = new("trenduoi info", 5, TimeSpan.FromSeconds(2));

    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(TrenDuoiWire.Zone, TrenDuoiWire.Plugin, TrenDuoiWire.Info, QueueClass.Foldable, Infos, RequiresLogin: true, new TrenDuoiInfoCommand(narrator, logger)),
        // Only a session's start stakes: a guess and a stop go on with the session already taken (the owner's Q5).
        new ZoneCommand(TrenDuoiWire.Zone, TrenDuoiWire.Plugin, TrenDuoiWire.Start, QueueClass.Ordered, Moves, RequiresLogin: true, new TrenDuoiStartCommand(sessions, narrator, database, logger),
            new ZoneStake(_ => Platform.Infrastructure.Games.TrenDuoi.TrenDuoiOptions.GameId, (_, words) => TrenDuoiFrames.StartRefused(words))),
        new ZoneCommand(TrenDuoiWire.Zone, TrenDuoiWire.Plugin, TrenDuoiWire.Guess, QueueClass.Ordered, Moves, RequiresLogin: true, new TrenDuoiGuessCommand(sessions, narrator, database, logger)),
        new ZoneCommand(TrenDuoiWire.Zone, TrenDuoiWire.Plugin, TrenDuoiWire.Stop, QueueClass.Ordered, Moves, RequiresLogin: true, new TrenDuoiStopCommand(sessions, narrator, database, logger)),
    ];
}

/// <summary>INFO_GAME 1500: the jackpots and the player's open session — and this socket holds it from now on.</summary>
internal sealed class TrenDuoiInfoCommand(TrenDuoiNarrator narrator, ILogger logger) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Over its budget: the game comes with the narrator's next turn. The client asks only when it needs the answer (3 s after a session).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && request.Session is { } session && request.Watches is { } watches)
        {
            narrator.Watch(watches, session.PlayerId).OweInfo();
        }

        return null;
    }

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var watch = narrator.Watch(request.Watches!, request.Session!.PlayerId);
        watch.Begin();
        try
        {
            return request.Reply(await narrator.InfoAsync(watch, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Unanswered for now: the game comes with the narrator's next turn, read again.
            TrenDuoiLog.Failed(logger, "1500", ex);
            watch.OweInfo();
            return null;
        }
        finally
        {
            watch.Done();
        }
    }
}

/// <summary>What the three moves share: their refusal, and telling the zone the game when a move found it changed.</summary>
internal abstract class TrenDuoiMoveCommand(TrenDuoiNarrator narrator, ILogger logger) : IZoneCommandHandler, IZoneCommandRefusal
{
    protected TrenDuoiNarrator Narrator { get; } = narrator;

    protected ILogger Logger { get; } = logger;

    public abstract Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Over the budget, or the zone not logged in: a toast, and — a client whose wheel spins waiting for an answer it will not
    /// get — the game with the narrator's next turn.
    /// </summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && request.Session is { } session && request.Watches is { } watches)
        {
            Narrator.Watch(watches, session.PlayerId).OweInfo();
        }

        return request.Reply(TrenDuoiFrames.Error(why == Unserved.OverBudget ? TrenDuoiMessages.TooFast : TrenDuoiMessages.Busy));
    }

    /// <summary>The game as it stands: what a move answers when the zone's picture was not the row's.</summary>
    protected async Task<Closing?> AnswerWithTheGameAsync(ZoneRequest request, TrenDuoiWatch watch, CancellationToken cancellationToken) =>
        request.Reply(await Narrator.InfoAsync(watch, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// A move whose outcome this call does not know — the store tried the same key, a database that fails, a budget run out — or
    /// that failed otherwise. The row alone knows: the player is told to wait, the game follows with the narrator's next turn
    /// (rule 10: never a "failed", never a retry under a new key).
    /// </summary>
    protected Closing? Unknown(ZoneRequest request, TrenDuoiWatch watch, string what, Exception exception)
    {
        TrenDuoiLog.Failed(Logger, what, exception);
        watch.OweInfo();
        return request.Reply(TrenDuoiFrames.Error(TrenDuoiMessages.Busy));
    }
}

/// <summary>START_GAME 1501, [6,…,{cmd:1501,aid:1,b}] (TrenDuoiMessageHandler.ts:99-102).</summary>
internal sealed class TrenDuoiStartCommand(TrenDuoiSessionStore sessions, TrenDuoiNarrator narrator, DatabaseWork database, ILogger logger)
    : TrenDuoiMoveCommand(narrator, logger)
{
    public override async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watch = Narrator.Watch(request.Watches!, session.PlayerId);
        if (!TrenDuoiBody.TryStake(request.Body, out var stake))
        {
            return request.Reply(TrenDuoiFrames.StartRefused(TrenDuoiMessages.NotAllowed));
        }

        watch.Begin();
        try
        {
            var open = await database.BoundedAsync(ct => sessions.OpenAsync(session.PlayerId, session.LoginId, stake, watch.Token, ct), cancellationToken).ConfigureAwait(false);
            if (open.Session is { } opened)
            {
                watch.Told(opened.SessionId, 0, false);
                return request.Reply(TrenDuoiFrames.Started(opened.Card, opened.Stake, opened.Stake, opened.SessionId, opened.Up, opened.Down));
            }

            return open.Refusal switch
            {
                TrenDuoiOpenRefusal.Repeated => null,
                TrenDuoiOpenRefusal.AlreadyOpen => await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false),
                TrenDuoiOpenRefusal.InsufficientFunds => request.Reply(TrenDuoiFrames.StartRefused(TrenDuoiMessages.InsufficientFunds)),
                TrenDuoiOpenRefusal.Closed => request.Reply(TrenDuoiFrames.StartRefused(TrenDuoiMessages.Maintenance)),
                TrenDuoiOpenRefusal.SessionEnded => request.Reply(TrenDuoiFrames.StartRefused(TrenDuoiMessages.SessionEnded)),
                _ => request.Reply(TrenDuoiFrames.StartRefused(TrenDuoiMessages.NotAllowed)),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Unknown(request, watch, "1501", ex);
        }
        finally
        {
            watch.Done();
        }
    }
}

/// <summary>
/// START_ROUND 1502, [6,…,{cmd:1502,aid:1,b,sid,udr}] (TrenDuoiMessageHandler.ts:103-108). <c>b</c> is the client's copy: the
/// session's stake is the row's.
/// </summary>
internal sealed class TrenDuoiGuessCommand(TrenDuoiSessionStore sessions, TrenDuoiNarrator narrator, DatabaseWork database, ILogger logger)
    : TrenDuoiMoveCommand(narrator, logger)
{
    public override async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watch = Narrator.Watch(request.Watches!, session.PlayerId);
        watch.Begin();
        try
        {
            if (!TrenDuoiBody.TryGuess(request.Body, out var sessionId, out var direction))
            {
                return request.Reply(TrenDuoiFrames.Error(TrenDuoiMessages.NotAllowed)) ?? await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
            }

            if (watch.SeenStep(sessionId) is not { } seen)
            {
                return await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
            }

            var guess = await database.BoundedAsync(ct => sessions.GuessAsync(sessionId, session.PlayerId, watch.Token, direction, seen, ct), cancellationToken).ConfigureAwait(false);
            if (guess.Step is { } step)
            {
                watch.Told(step.SessionId, step.Number, step.Lost);
                return request.Reply(TrenDuoiFrames.Step(new TrenDuoiStepShown(step.Card, step.Credit, step.Stake, step.SessionId, step.Up, step.Down, step.Lost, step.Jackpot, step.AtCeiling)));
            }

            if (guess.Unserved == TrenDuoiUnserved.Repeated)
            {
                return null;
            }

            // What the client has no answer for in 1502 (it reads no mgs there, TrenDuoiMessageHandler.ts:68-81): a toast, and the
            // game, which stops its wheel. A socket closing ends the answer there.
            var toast = guess.Unserved switch
            {
                TrenDuoiUnserved.AtCeiling => request.Reply(TrenDuoiFrames.Error(TrenDuoiMessages.AtCeiling)),
                TrenDuoiUnserved.NotAllowed => request.Reply(TrenDuoiFrames.Error(TrenDuoiMessages.NotAllowed)),
                _ => null,
            };
            return toast ?? await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Unknown(request, watch, "1502", ex);
        }
        finally
        {
            watch.Done();
        }
    }
}

/// <summary>STOP_GAME 1503, [6,…,{cmd:1503,sid}] (TrenDuoiMessageHandler.ts:109-110): "LƯỢT MỚI".</summary>
internal sealed class TrenDuoiStopCommand(TrenDuoiSessionStore sessions, TrenDuoiNarrator narrator, DatabaseWork database, ILogger logger)
    : TrenDuoiMoveCommand(narrator, logger)
{
    public override async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watch = Narrator.Watch(request.Watches!, session.PlayerId);
        watch.Begin();
        try
        {
            if (!FrameValues.TryInteger(request.Body["sid"], out var sessionId))
            {
                return await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
            }

            if (watch.SeenStep(sessionId) is not { } seen)
            {
                return await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
            }

            var stop = await database.BoundedAsync(ct => sessions.StopAsync(sessionId, session.PlayerId, watch.Token, seen, ct), cancellationToken).ConfigureAwait(false);
            if (stop.Paid is { } paid)
            {
                watch.ToldNone();
                return request.Reply(TrenDuoiFrames.Stopped(paid));
            }

            return stop.Unserved == TrenDuoiUnserved.Repeated
                ? null
                : await AnswerWithTheGameAsync(request, watch, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Unknown(request, watch, "1503", ex);
        }
        finally
        {
            watch.Done();
        }
    }
}

/// <summary>A request's numbers: whole, in range, as the client writes them. Anything else is not a move.</summary>
internal static class TrenDuoiBody
{
    public static bool TryStake(JsonObject body, out long stake) =>
        FrameValues.TryInteger(body["b"], out stake) && stake is >= 1 and <= MoneyLimits.MaxAbsoluteAmount
        && FrameValues.TryInteger(body["aid"], out var asset) && asset == TrenDuoiWire.Asset;

    public static bool TryGuess(JsonObject body, out long sessionId, out Direction direction)
    {
        direction = default;
        if (!FrameValues.TryInteger(body["sid"], out sessionId) || !FrameValues.TryInteger(body["udr"], out var guessed) || guessed is not (1 or -1))
        {
            return false;
        }

        direction = guessed == 1 ? Direction.Up : Direction.Down;
        return true;
    }
}

internal static partial class TrenDuoiLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Trên Dưới's request {What} ended without an answer")]
    public static partial void Failed(ILogger logger, string what, Exception exception);
}
