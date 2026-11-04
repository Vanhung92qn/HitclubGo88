using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Persistence;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots;

/// <summary>The words of a refused spin; the client shows them in a toast and stops the machine.</summary>
internal static class SlotMessages
{
    public const string InvalidBet = "Bet không hợp lệ!";
    public const string InsufficientFunds = "Số dư không đủ.";
    public const string SessionEnded = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.";
    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";
    public const string Maintenance = "Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.";

    /// <summary>The spin may have been written: never "you lost", and never another attempt under a new key (CLAUDE.md rule 10).</summary>
    public const string OutcomeUnknown = "Chưa rõ kết quả lượt quay, vui lòng xem Lịch Sử Cược.";
}

/// <summary>The mini slots' requests on the minigame socket, as the zone table declares them (docs/THIET-KE-MINI-SLOT.md §7). 1301, 1303, 1305, 1308 and 10002: no path of the client sends them.</summary>
internal sealed class SlotCommands(SlotSpinCommand spin, SlotSubscribeCommand subscribe, SlotLobbySubscribeCommand lobby)
{
    /// <summary>
    /// Spins, per PLAYER over every socket: 5 at once, then one every 250 ms. A spin is a transaction on the house's row, and a
    /// player's fastest pace is one every half second (the reels and their pause, MiniPokerGameView.ts:174). Over it the
    /// spin is answered, never dropped: an unanswered spin turns forever.
    /// </summary>
    public static readonly RequestBudget Spins = new("slot spins", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Subscriptions, per socket: three windows after a LogIn, and one more each time a chip is clicked. Over it, dropped: the window keeps what it shows.</summary>
    public static readonly RequestBudget Subscriptions = new("slot subscriptions", 10, TimeSpan.FromSeconds(1));

    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, SlotWire.Spin, QueueClass.Ordered, Spins, RequiresLogin: true, spin),

        // Ordered, never Foldable: a fold answers one request for all, by the number alone, and these name different games.
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, SlotWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new ZoneCommand(SlotWire.Zone, SlotWire.LobbyPlugin, SlotWire.LobbySubscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, lobby),
    ];
}

/// <summary>
/// SPIN 1302, [6,"MiniGame","slotMachinePlugin",{cmd:1302,b,aid,ls,gid}] (MiniPokerGameView.ts:237-247): one ledger transaction,
/// answered only once it has committed (CLAUDE.md rule 19). ALWAYS answered: the client has no clock on a spin, and a spin
/// left unanswered turns forever.
/// </summary>
internal sealed partial class SlotSpinCommand(SlotSpinStore store, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Attempts of one order on an outcome not known, and the pause between them: the same key each time, so at most one is applied.</summary>
    private const int Attempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    /// <summary>The most lines any version names (Dragon Ball's 27): more is no client of this game.</summary>
    private const int MostLines = 27;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game) || SlotWires.Of(game) is not { } wire)
        {
            // No game named, no frame the client could route: nothing to answer with, and no client of this game sends it.
            return null;
        }

        if (!TryRead(request.Body, out var stake, out var lines))
        {
            return request.Reply(SlotFrames.SpinRefused(game, SlotMessages.InvalidBet));
        }

        var session = request.Session!;
        var (result, words) = await SpinAsync(request, wire.Machine.GameId, session.PlayerId, session.LoginId, stake, lines, cancellationToken);
        return request.Reply(result?.Taken is { } taken ? wire.Spun(taken) : SlotFrames.SpinRefused(game, words ?? Words(result!.Refusal!.Value)));
    }

    /// <summary>The game's toast: too fast over the budget; busy when the minigame zone is not logged in.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        FrameValues.TryInteger(request.Body["gid"], out var game) && SlotWires.Of(game) is not null
            ? request.Reply(SlotFrames.SpinRefused(game, why == Unserved.OverBudget ? SlotMessages.TooFast : SlotMessages.Busy))
            : null;

    /// <summary>
    /// The spin's fate, or the words of a fate not known. A spin is whole or not at all, so what no attempt could settle needs
    /// no recovery: the player's history tells whether it was applied.
    /// </summary>
    private async Task<(SlotSpinResult? Result, string? Words)> SpinAsync(
        ZoneRequest request, short game, long playerId, long loginId, long stake, int[] lines, CancellationToken cancellationToken)
    {
        SlotSpinOrder order;
        try
        {
            order = new SlotSpinOrder(await store.NextSpinIdAsync(cancellationToken), Guid.NewGuid(), game, playerId, loginId, stake, lines);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nothing was attempted: no key exists yet.
            Log.SpinNotAttempted(request.Logger, game, ex);
            return (null, SlotMessages.Busy);
        }

        var mayBeApplied = false;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return (await store.SpinAsync(order, cancellationToken), null);
            }
            catch (LedgerOutcomeUnknownException ex)
            {
                mayBeApplied = true;
                if (attempt == Attempts)
                {
                    Log.SpinOutcomeUnknown(request.Logger, game, order.SpinId, ex);
                    return (null, SlotMessages.OutcomeUnknown);
                }
            }
            catch (LedgerUnavailableException ex)
            {
                if (attempt == Attempts)
                {
                    Log.SpinOutcomeUnknown(request.Logger, game, order.SpinId, ex);
                    return (null, mayBeApplied ? SlotMessages.OutcomeUnknown : SlotMessages.Busy);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex))
            {
                // A read around the ledger's own transaction, the database out of reach: this attempt applied nothing, as
                // LedgerUnavailableException says; an earlier one may have, and the same order finds out.
                if (attempt == Attempts)
                {
                    Log.SpinOutcomeUnknown(request.Logger, game, order.SpinId, ex);
                    return (null, mayBeApplied ? SlotMessages.OutcomeUnknown : SlotMessages.Busy);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Says only that this call stopped, nothing of the key (ILedger's contract).
                Log.SpinFailed(request.Logger, game, order.SpinId, ex);
                return (null, SlotMessages.OutcomeUnknown);
            }

            await Task.Delay(Pause, time, cancellationToken);
        }
    }

    private static string Words(SlotSpinRefusal refusal) => refusal switch
    {
        SlotSpinRefusal.InvalidBet => SlotMessages.InvalidBet,
        SlotSpinRefusal.GameClosed => SlotMessages.Maintenance,
        SlotSpinRefusal.SessionEnded => SlotMessages.SessionEnded,
        SlotSpinRefusal.InsufficientFunds => SlotMessages.InsufficientFunds,
        _ => SlotMessages.Busy,
    };

    /// <summary><c>b</c> a whole positive amount, <c>aid</c> the one asset, <c>ls</c> whole numbers. Which stakes and lines a version takes is its own to say, in the store.</summary>
    private static bool TryRead(JsonObject body, out long stake, out int[] lines)
    {
        lines = [];
        if (!FrameValues.TryInteger(body["b"], out stake) || stake is < 1 or > MoneyLimits.MaxAbsoluteAmount
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != SlotWire.Asset
            || body["ls"] is not JsonArray named || named.Count > MostLines)
        {
            return false;
        }

        var read = new int[named.Count];
        for (var i = 0; i < named.Count; i++)
        {
            if (!FrameValues.TryInteger(named[i], out var line) || line is < 0 or >= MostLines)
            {
                return false;
            }

            read[i] = (int)line;
        }

        lines = read;
        return true;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A spin of game {Game} was not attempted: its id could not be taken.")]
        public static partial void SpinNotAttempted(ILogger logger, short game, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Spin {Spin} of game {Game}: no attempt could settle its outcome; the player's history tells.")]
        public static partial void SpinOutcomeUnknown(ILogger logger, short game, long spin, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Spin {Spin} of game {Game} stopped on an error nobody expected; its key may be applied.")]
        public static partial void SpinFailed(ILogger logger, short game, long spin, Exception exception);
    }
}

/// <summary>
/// SUBSCRIBE 1300, [6,"MiniGame","slotMachinePlugin",{cmd:1300,gid}]: after a minigame LogIn, when a window opens and when a
/// chip is clicked (MiniPokerGameView.ts:157,188,358). Answered with every stake's jackpot, and the lines of a version that
/// takes them from here; the zone is told what changes from now on (1304). A closed game is answered too: its window stays
/// usable, and its spin says why not.
/// </summary>
internal sealed class SlotSubscribeCommand(SlotBoard board, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game) || SlotWires.Of(game) is not { } wire)
        {
            return null;
        }

        SlotBoardState state;
        try
        {
            state = await database.BoundedAsync(ct => board.CurrentAsync(ct), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // No answer rather than made-up jackpots: the client asks again at its next LogIn, window or chip.
            return null;
        }

        var zones = request.Watches!;
        if (zones.Watching(SlotWire.Plugin) is not SlotJackpotWatch watch)
        {
            watch = new SlotJackpotWatch(SlotWire.Plugin, board, zones, lobby: false);
            zones.Watch(watch);
        }

        watch.Follow(wire.Machine.GameId, state);
        return request.Reply(wire.Subscribed(state.Of(wire.Machine.GameId)));
    }

    /// <summary>Dropped: a window keeps what it shows.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => null;
}

/// <summary>
/// 10001, [6,"MiniGame","lobbyPlugin",{cmd:10001}] after a minigame LogIn (MiniGameNodeController.ts:223-230,839): the lobby's
/// icons are told the jackpots of the games that are open (10000), now and as they change. None open, no frame.
/// </summary>
internal sealed class SlotLobbySubscribeCommand(SlotBoard board, DatabaseWork database) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        SlotBoardState state;
        try
        {
            state = await database.BoundedAsync(ct => board.CurrentAsync(ct), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var zones = request.Watches!;
        if (zones.Watching(SlotWire.LobbyPlugin) is not SlotJackpotWatch watch)
        {
            watch = new SlotJackpotWatch(SlotWire.LobbyPlugin, board, zones, lobby: true);
            zones.Watch(watch);
        }

        watch.Told(state);
        return state.Open.Count == 0 ? null : request.Reply(SlotFrames.LobbyJackpots(state.Open));
    }
}
