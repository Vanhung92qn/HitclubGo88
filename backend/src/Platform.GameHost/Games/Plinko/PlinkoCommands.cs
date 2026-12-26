using System.Text.Json.Nodes;
using Games.Plinko;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Plinko;
using Platform.Infrastructure.Persistence;
using Platform.Protocol.Plinko;

namespace Platform.GameHost.Games.Plinko;

/// <summary>
/// Plinko's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","plinkoPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-PLINKO.md §5) — as the zone table declares them, each needing the zone logged in. Its plugin is this
/// game's alone: no command of another game reaches it, and its 1302 is never the mini slots' 1302 (CLAUDE.md §8).
/// </summary>
internal sealed class PlinkoCommands(PlinkoSubscribeCommand subscribe, PlinkoSpinCommand spin, PlinkoTryCommand test)
{
    /// <summary>Spins per PLAYER: a spin takes seconds of animation, and the client greys the button meanwhile (PlinkoController.ts:506-517).</summary>
    public static readonly RequestBudget Spins = new("plinko spins", 3, TimeSpan.FromMilliseconds(500), PerPlayer: true);

    /// <summary>Subscriptions (1902) per socket: 3 at once, then one every 2 s.</summary>
    public static readonly RequestBudget Subscriptions = new("plinko subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>"Thử Vận May" per PLAYER: 2 at once, then one a second. A double tap costs the meter once whatever gets through.</summary>
    public static readonly RequestBudget Tries = new("plinko tries", 2, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>1902 the scene opened, 1901 a spin, 1903 "Thử Vận May". The client sends nothing else (PlinkoRequestHandle.ts:20-43).</summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        // Ordered, never dropped: the scene waits for its board.
        new(PlinkoWire.Zone, PlinkoWire.Plugin, PlinkoWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new(PlinkoWire.Zone, PlinkoWire.Plugin, PlinkoWire.Spin, QueueClass.Ordered, Spins, RequiresLogin: true, spin,
            new ZoneStake(_ => PlinkoGame.GameId, (_, words) => PlinkoFrames.SpinRefused(words))),
        new(PlinkoWire.Zone, PlinkoWire.Plugin, PlinkoWire.TestLucky, QueueClass.Ordered, Tries, RequiresLogin: true, test,
            new ZoneStake(_ => PlinkoGame.GameId, (_, words) => PlinkoFrames.TryRefused(words))),
    ];
}

/// <summary>
/// SUBSCRIBE 1902 <c>{gid}</c> (PlinkoRequestHandle.ts:30-36): the board's multipliers, the player's "Thử Vận May" meter at every bet
/// level and the five jackpots — everything the scene needs before its first ball (PlinkoController.ts:324-334). A closed game is told
/// so: its scene would otherwise sit with an empty board.
/// </summary>
internal sealed class PlinkoSubscribeCommand(PlinkoSpinStore store, PlinkoPoolReader pools) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!Names(request.Body))
        {
            return null;
        }

        var session = request.Session!;
        var open = await pools.ReadAsync(PlinkoGame.GameId, cancellationToken);
        if (open.Count == 0 || !open[0].Open)
        {
            return request.Reply(PlinkoFrames.Error(PlinkoMessages.Maintenance));
        }

        var meters = await store.ReadMetersAsync(session.PlayerId, PlinkoGame.GameId, cancellationToken);
        var first = !await store.HasPlayedAsync(session.PlayerId, PlinkoGame.GameId, cancellationToken);
        return request.Reply(PlinkoFrames.Subscribed(
            new PlinkoSubscribed(Board.Multipliers, PlinkoWires.Meters(meters), PlinkoWires.Jackpots(open), first)));
    }

    /// <summary>Over its budget, or the zone not logged in: the scene is told, so it does not sit on an empty board.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        Names(request.Body)
            ? request.Reply(PlinkoFrames.Error(why == Unserved.OverBudget ? PlinkoMessages.TooFast : PlinkoMessages.Busy))
            : null;

    /// <summary>Whether the body names this game: a frame with another gid is no request of this scene.</summary>
    internal static bool Names(JsonObject body) =>
        FrameValues.TryInteger(body["gid"], out var game) && game == PlinkoWire.ClientGameId;
}

/// <summary>
/// SPIN 1901 <c>{b, nB, aid, gid}</c> (PlinkoRequestHandle.ts:20-29): ONE ledger transaction — the bet, every ball, the lucky wheel the
/// Spin Bonus bar earned, both mini game rounds and the jackpot — answered only once it has committed (CLAUDE.md rule 19). ALWAYS
/// answered: the client greys its Start button when it sends and frees it only on an answer (PlinkoController.ts:506-517), so a spin
/// left unanswered leaves the scene dead.
/// </summary>
internal sealed partial class PlinkoSpinCommand(PlinkoSpinStore store, PlinkoPoolReader pools, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Attempts of one order on an outcome not known, and the pause between them: the same key each time, so at most one is applied.</summary>
    internal const int Attempts = 3;

    internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!PlinkoSubscribeCommand.Names(request.Body))
        {
            return null;
        }

        if (!TryRead(request.Body, out var stake, out var balls))
        {
            return request.Reply(PlinkoFrames.SpinRefused(PlinkoMessages.InvalidBet));
        }

        var session = request.Session!;
        var (result, words) = await PlinkoAttempts.RunAsync(
            request,
            time,
            () => store.NextSpinIdAsync(cancellationToken),
            (spinId, requestId) => store.SpinAsync(new PlinkoSpinOrder(spinId, requestId, PlinkoGame.GameId, session.PlayerId, session.LoginId, stake, balls), cancellationToken),
            cancellationToken);
        if (result?.Taken is not { } taken)
        {
            return request.Reply(PlinkoFrames.SpinRefused(words ?? Words(result!.Refusal!.Value)));
        }

        return request.Reply(PlinkoWires.Spun(taken, await ReadPoolsAsync(pools, PlinkoGame.GameId, cancellationToken)));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        PlinkoSubscribeCommand.Names(request.Body)
            ? request.Reply(PlinkoFrames.SpinRefused(why == Unserved.OverBudget ? PlinkoMessages.TooFast : PlinkoMessages.Busy))
            : null;

    /// <summary><c>b</c> one of the bet levels, <c>nB</c> one of the ball counts, <c>aid</c> the one asset. The store holds them to it again.</summary>
    internal static bool TryRead(JsonObject body, out long stake, out int balls)
    {
        balls = 0;
        return FrameValues.TryInteger(body["b"], out stake) && PlinkoGame.IsBetLevel(stake)
            && FrameValues.TryInteger(body["nB"], out var count) && count is > 0 and <= 60 && PlinkoGame.IsBallCount(balls = (int)count)
            && FrameValues.TryInteger(body["aid"], out var asset) && asset == PlinkoWire.Asset;
    }

    /// <summary>The jackpots as the spin left them; empty when they cannot be read, and the 1304 then tells nothing new.</summary>
    internal static async Task<IReadOnlyList<PlinkoPool>> ReadPoolsAsync(PlinkoPoolReader pools, short gameId, CancellationToken cancellationToken)
    {
        try
        {
            return await pools.ReadAsync(gameId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex))
        {
            // The money is committed; only the jackpot label would be stale. The next spin tells it.
            return [];
        }
    }

    internal static string Words(PlinkoRefusal refusal) => refusal switch
    {
        PlinkoRefusal.InvalidBet => PlinkoMessages.InvalidBet,
        PlinkoRefusal.GameClosed => PlinkoMessages.Maintenance,
        PlinkoRefusal.SessionEnded => PlinkoMessages.SessionEnded,
        PlinkoRefusal.InsufficientFunds => PlinkoMessages.NotEnoughMoney,
        PlinkoRefusal.NotEnoughPoints => PlinkoMessages.NotEnoughPoints,
        PlinkoRefusal.MeterChanged => PlinkoMessages.MeterChanged,
        PlinkoRefusal.Compacted => PlinkoMessages.AlreadyPlayed,
        _ => PlinkoMessages.Busy,
    };
}

/// <summary>
/// TEST LUCKY 1903 <c>{b, gid}</c> (PlinkoRequestHandle.ts:37-43): the meter of this player at this bet level is the chance, to the point,
/// and goes back to zero either way (<c>faqThuVanMay.png</c>). A win opens a mini game, paid in one ledger transaction of its own; a loss
/// moves no money. ALWAYS answered: the client frees its buttons on the answer alone (PlinkoController.ts:293-305).
/// </summary>
internal sealed class PlinkoTryCommand(PlinkoSpinStore store, PlinkoPoolReader pools, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!PlinkoSubscribeCommand.Names(request.Body))
        {
            return null;
        }

        if (!FrameValues.TryInteger(request.Body["b"], out var stake) || !PlinkoGame.IsBetLevel(stake))
        {
            return request.Reply(PlinkoFrames.TryRefused(PlinkoMessages.InvalidBet));
        }

        var session = request.Session!;
        var (result, words) = await PlinkoAttempts.RunAsync(
            request,
            time,
            () => store.NextSpinIdAsync(cancellationToken),
            (spinId, requestId) => store.TryAsync(new PlinkoTryOrder(spinId, requestId, PlinkoGame.GameId, session.PlayerId, session.LoginId, stake), cancellationToken),
            cancellationToken);
        if (result?.Taken is not { } taken)
        {
            return request.Reply(PlinkoFrames.TryRefused(words ?? PlinkoSpinCommand.Words(result!.Refusal!.Value)));
        }

        return request.Reply(PlinkoWires.Tried(
            taken,
            taken.Won ? await PlinkoSpinCommand.ReadPoolsAsync(pools, PlinkoGame.GameId, cancellationToken) : []));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        PlinkoSubscribeCommand.Names(request.Body)
            ? request.Reply(PlinkoFrames.TryRefused(why == Unserved.OverBudget ? PlinkoMessages.TooFast : PlinkoMessages.Busy))
            : null;
}

/// <summary>
/// One order, tried until its outcome is known: the spin's id AND its request id are taken once, before the first attempt, and the
/// SAME order is asked again, so at most one is applied (CLAUDE.md rule 10). A new request id an attempt would be a new idempotency
/// key — the very thing rule 10 forbids: an outcome not known would be settled a second time under a key of its own.
/// A spin and a "Thử Vận May" are whole or not at all, so what no attempt could settle needs no recovery — the player's history
/// tells whether it was applied.
/// </summary>
internal static partial class PlinkoAttempts
{
    public static async Task<(TResult? Result, string? Words)> RunAsync<TResult>(
        ZoneRequest request,
        TimeProvider time,
        Func<Task<long>> nextSpinId,
        Func<long, Guid, Task<TResult>> run,
        CancellationToken cancellationToken)
        where TResult : class
    {
        // One order, one key, however many attempts: made here and never again inside the loop.
        var requestId = Guid.NewGuid();
        long spinId;
        try
        {
            spinId = await nextSpinId();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nothing was attempted: no key exists yet.
            Log.NotAttempted(request.Logger, ex);
            return (null, PlinkoMessages.Busy);
        }

        var mayBeApplied = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return (await run(spinId, requestId), null);
            }
            catch (LedgerOutcomeUnknownException ex)
            {
                mayBeApplied = true;
                if (attempt == PlinkoSpinCommand.Attempts)
                {
                    Log.OutcomeUnknown(request.Logger, spinId, ex);
                    return (null, PlinkoMessages.Busy);
                }
            }
            catch (LedgerUnavailableException ex)
            {
                if (attempt == PlinkoSpinCommand.Attempts)
                {
                    Log.OutcomeUnknown(request.Logger, spinId, ex);
                    return (null, PlinkoMessages.Busy);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex))
            {
                // A read around the ledger's own transaction, the database out of reach: this attempt applied nothing, as
                // LedgerUnavailableException says; an earlier one may have, and the same order finds out.
                if (attempt == PlinkoSpinCommand.Attempts)
                {
                    Log.OutcomeUnknown(request.Logger, spinId, ex);
                    return (null, PlinkoMessages.Busy);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Says only that this call stopped, nothing of the key (ILedger's contract).
                Log.Failed(request.Logger, spinId, ex, mayBeApplied);
                return (null, PlinkoMessages.Busy);
            }

            await Task.Delay(PlinkoSpinCommand.Pause, time, cancellationToken);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Plinko command was not attempted: its spin id could not be taken.")]
        public static partial void NotAttempted(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Plinko spin {Spin}: no attempt could settle its outcome; the player's history tells.")]
        public static partial void OutcomeUnknown(ILogger logger, long spin, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Plinko spin {Spin} stopped on an error nobody expected; its key may be applied ({MayBeApplied}).")]
        public static partial void Failed(ILogger logger, long spin, Exception exception, bool mayBeApplied);
    }
}
