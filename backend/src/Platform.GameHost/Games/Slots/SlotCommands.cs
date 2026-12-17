using System.Text.Json.Nodes;
using Games.Slots;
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

    /// <summary>X2 with no win to gamble: the window closes (ASX2View.ts:138-144).</summary>
    public const string NothingToGamble = "Không còn tiền thắng để X2.";

    /// <summary>A pick that may have been made: the balance tells, never a second pick under a new key.</summary>
    public const string GambleOutcomeUnknown = "Chưa rõ kết quả X2, vui lòng xem số dư.";
}

/// <summary>
/// The slots' requests on the minigame socket, as the zone table declares them (docs/THIET-KE-MINI-SLOT.md §7,
/// docs/THIET-KE-SLOT-LON.md §8). 1303, 1305, 1308 and 10002: no path of the client sends them. 1301 one does — Tam Hoa's scene as it
/// leaves, with gid 88 (<c>unsubcribeGame(GAME.HAC_HONG)</c>, T053/DWController.ts:564; docs/cong/go88/HOP-DONG-TAM-HOA.md §12 TH4) — and it
/// stays undeclared: the session drops it with a debug line (SocketSession.ZonePluginAsync), as it did.
/// </summary>
internal sealed class SlotCommands(
    SlotWireTable wires,
    SlotSpinCommand spin,
    SlotSubscribeCommand subscribe,
    SlotLobbySubscribeCommand lobby,
    SlotTrialCommand trial,
    SlotGambleCommand gamble,
    SlotGambleStopCommand stop)
{
    /// <summary>
    /// Spins, per PLAYER over every socket: 5 at once, then one every 250 ms. A spin is a transaction on the house's row, and a
    /// player's fastest pace is one every half second (the reels and their pause, MiniPokerGameView.ts:174). Over it the
    /// spin is answered, never dropped: an unanswered spin turns forever. A big slot's trial spin counts as a spin.
    /// </summary>
    public static readonly RequestBudget Spins = new("slot spins", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Subscriptions, per socket: three windows after a LogIn, and one more each time a chip is clicked. Over it, dropped: the window keeps what it shows.</summary>
    public static readonly RequestBudget Subscriptions = new("slot subscriptions", 10, TimeSpan.FromSeconds(1));

    /// <summary>X2's picks and stops, per PLAYER over every socket: a person picks a card a second at the most (the cards turn and the window waits).</summary>
    public static readonly RequestBudget Gambles = new("slot gambles", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>
    /// The zone table's rows. A stake's gate reads the ban of the game's canonical id and tells its refusal under the client's gid
    /// (<see cref="SlotWireTable"/>): the admin bans 2202, the generation-B client spins and reads 202.
    /// </summary>
    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, SlotWire.Spin, QueueClass.Ordered, Spins, RequiresLogin: true, spin,
            new ZoneStake(body => CanonicalGidOf(wires, body), (game, words) => SlotFrames.SpinRefused(wires.ClientOf(game), words))),

        // Ordered, never Foldable: a fold answers one request for all, by the number alone, and these name different games.
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, SlotWire.Subscribe, QueueClass.Ordered, Subscriptions, RequiresLogin: true, subscribe),
        new ZoneCommand(SlotWire.Zone, SlotWire.LobbyPlugin, SlotWire.LobbySubscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, lobby),
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, BigSlotWire.Trial, QueueClass.Ordered, Spins, RequiresLogin: true, trial,
            new ZoneStake(body => CanonicalGidOf(wires, body), (game, words) => BigSlotFrames.Refused(BigSlotWire.Trial, wires.ClientOf(game), words))),
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, BigSlotWire.Gamble, QueueClass.Ordered, Gambles, RequiresLogin: true, gamble),
        new ZoneCommand(SlotWire.Zone, SlotWire.Plugin, BigSlotWire.GambleStop, QueueClass.Ordered, Gambles, RequiresLogin: true, stop),
    ];

    /// <summary>The canonical id of the game a body's <c>gid</c> names; null for none.</summary>
    private static int? CanonicalGidOf(SlotWireTable wires, JsonObject body) => ZoneStake.GidOf(body) is { } gid ? wires.CanonicalOf(gid) : null;
}

/// <summary>
/// SPIN 1302, [6,"MiniGame","slotMachinePlugin",{cmd:1302,b,aid,ls,gid}] (MiniPokerGameView.ts:237-247): one ledger transaction,
/// answered only once it has committed (CLAUDE.md rule 19). ALWAYS answered: the client has no clock on a spin, and a spin
/// left unanswered turns forever. A big slot with X2 first pays the player's open gamble into the wallet: its window was
/// closed with the X, which sends nothing (docs/THIET-KE-SLOT-LON.md Q11).
/// </summary>
internal sealed partial class SlotSpinCommand(SlotWireTable wires, SlotSpinStore store, SlotGambleStore gambles, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Attempts of one order on an outcome not known, and the pause between them: the same key each time, so at most one is applied.</summary>
    private const int Attempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    /// <summary>The most lines any version names (Dragon Ball's 27): more is no client of this game.</summary>
    private const int MostLines = 27;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game))
        {
            // No game named, no frame the client could route: nothing to answer with.
            return null;
        }

        if (wires.Of(game) is not { } wire)
        {
            // A game of this client with no wire yet is paused, never left to turn; any other, no client of this game sends it.
            return wires.IsUnwired(game) ? request.Reply(SlotFrames.SpinRefused(game, SlotMessages.Maintenance)) : null;
        }

        if (!TryRead(request.Body, out var stake, out var lines))
        {
            return request.Reply(SlotFrames.SpinRefused(game, SlotMessages.InvalidBet));
        }

        var session = request.Session!;
        if (wire.Machine.Gamble is not null && !await CollectOpenGambleAsync(request, wire.Machine.GameId, session.PlayerId, cancellationToken))
        {
            return request.Reply(SlotFrames.SpinRefused(game, SlotMessages.Busy));
        }

        var (result, words) = await SpinAsync(request, wire.Machine.GameId, session.PlayerId, session.LoginId, stake, lines, cancellationToken);
        return result?.Taken is { } taken
            ? (wire is IBigSlotWire big ? request.Reply(big.SpunFrames(taken)) : request.Reply(wire.Spun(taken)))
            : request.Reply(SlotFrames.SpinRefused(game, words ?? Words(result!.Refusal!.Value)));
    }

    /// <summary>The game's toast: too fast over the budget; busy when the minigame zone is not logged in.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        FrameValues.TryInteger(request.Body["gid"], out var game) && (wires.Of(game) is not null || wires.IsUnwired(game))
            ? request.Reply(SlotFrames.SpinRefused(game, why == Unserved.OverBudget ? SlotMessages.TooFast : SlotMessages.Busy))
            : null;

    /// <summary><c>b</c> a whole positive amount, <c>aid</c> the one asset, <c>ls</c> whole numbers. Which stakes and lines a version takes is its own to say, in the store.</summary>
    internal static bool TryRead(JsonObject body, out long stake, out int[] lines)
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

    /// <summary>
    /// The player's open X2 of this game, paid into the wallet before the spin; false when that could not be settled, and
    /// the spin is not tried: a spin never waits on an escrow whose fate is not known.
    /// </summary>
    private async Task<bool> CollectOpenGambleAsync(ZoneRequest request, short game, long playerId, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await gambles.CollectAsync(playerId, game, SlotGambleCollector.NextSpin, cancellationToken);
                return true;
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex)))
            {
                if (attempt == Attempts)
                {
                    Log.GambleNotCollected(request.Logger, game, ex);
                    return false;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.GambleCollectFailed(request.Logger, game, ex);
                return false;
            }

            await Task.Delay(Pause, time, cancellationToken);
        }
    }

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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A spin of game {Game} was not attempted: its id could not be taken.")]
        public static partial void SpinNotAttempted(ILogger logger, short game, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Spin {Spin} of game {Game}: no attempt could settle its outcome; the player's history tells.")]
        public static partial void SpinOutcomeUnknown(ILogger logger, short game, long spin, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "Spin {Spin} of game {Game} stopped on an error nobody expected; its key may be applied.")]
        public static partial void SpinFailed(ILogger logger, short game, long spin, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The open X2 of a player of game {Game} could not be paid out before a spin; the spin waits for the next click.")]
        public static partial void GambleNotCollected(ILogger logger, short game, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "The open X2 of a player of game {Game} stopped on an error nobody expected before a spin.")]
        public static partial void GambleCollectFailed(ILogger logger, short game, Exception exception);
    }
}

/// <summary>
/// SUBSCRIBE 1300, [6,"MiniGame","slotMachinePlugin",{cmd:1300,gid}]: after a minigame LogIn, when a window opens and when a
/// chip is clicked (MiniPokerGameView.ts:157,188,358). Answered with every stake's jackpot, and the lines of a version that
/// takes them from here; the zone is told what changes from now on (1304). A big slot tells the player's free spins and open
/// X2 as well (ASFullScreenGameView.ts:758-791). A closed game is answered too: its window stays usable, and its spin says why not.
/// </summary>
internal sealed class SlotSubscribeCommand(SlotBoard board, SlotSpinStore spins, SlotGambleStore gambles, DatabaseWork database, SlotTrialSessions trials) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game) || board.Wires.Of(game) is not { } wire)
        {
            return null;
        }

        // The client counts its free spins afresh from this answer: a trial's of this socket start afresh too (CT1b).
        trials.Forget(request.Connection, wire.Machine.GameId);

        SlotBoardState state;
        IReadOnlyList<SlotFreeSpinsLeft> freeSpins = [];
        SlotGamblePlaying? gambling = null;
        try
        {
            state = await database.BoundedAsync(ct => board.CurrentAsync(ct), cancellationToken);
            if (wire is IBigSlotWire)
            {
                var player = request.Session!.PlayerId;
                var gameId = wire.Machine.GameId;
                freeSpins = await database.BoundedAsync(ct => spins.ReadFreeSpinsAsync(player, gameId, ct), cancellationToken);
                if (wire.Machine.Gamble is not null)
                {
                    gambling = await database.BoundedAsync(ct => gambles.ReadPlayingAsync(player, gameId, ct), cancellationToken);
                }
            }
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
        var jackpots = state.Of(wire.Machine.GameId);
        return wire is IBigSlotWire big ? request.Reply(big.SubscribedFrames(jackpots, freeSpins, gambling)) : request.Reply(wire.Subscribed(jackpots));
    }

    /// <summary>Dropped: a window keeps what it shows.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => null;
}

/// <summary>
/// 10001, [6,"MiniGame","lobbyPlugin",{cmd:10001}] after a minigame LogIn (MiniGameNodeController.ts:223-230,839): the lobby's
/// icons are told the jackpots of the games that are open (10000), now and as they change — the mini slots', and the other rows the
/// host's wire tells (<see cref="ILobbyJackpotRows"/>), then its keyed jackpots in a 10000 of their own (<see cref="SlotBoardState.LobbyFrames"/>).
/// None, no frame.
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
        return state.AnyForTheLobby ? request.Connection.Enqueue(SocketConnection.Encode(request.Codec, state.LobbyFrames())) : null;
    }
}

/// <summary>
/// TRIAL 1307, [6,"MiniGame","slotMachinePlugin",{cmd:1307,b,aid,ls,gid}] (ASFullScreenGameView.ts:582-592): a spin of the
/// trial stake with no money, no row and no X2 (docs/THIET-KE-SLOT-LON.md Q12) that always wins (§19, CT1): its kind comes from
/// the socket's deck — a pop (shown as the pool's seed), a big win, the bonus round, free spins, a plain win — and its grid is drawn
/// by the version's rules until it is of that kind. The free spins it awards are the socket's (CT1b): the next trials at its stake
/// spin them, each a win, and the client counts them down from <c>fss</c> as it counts a real spin's. ALWAYS answered, like a spin:
/// the reels turn until it is.
/// </summary>
internal sealed class SlotTrialCommand(SlotWireTable wires, SlotBoard board, DatabaseWork database, SlotTrialSessions trials) : IZoneCommandHandler, IZoneCommandRefusal
{
    private readonly IRandomSource _random = new CryptoRandomSource();

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game))
        {
            return null;
        }

        if (wires.Of(game) is not IBigSlotWire wire)
        {
            // As a spin's: a game of this client with no wire yet is paused.
            return wires.IsUnwired(game) ? request.Reply(BigSlotFrames.Refused(BigSlotWire.Trial, game, SlotMessages.Maintenance)) : null;
        }

        var machine = wire.Machine;
        if (!SlotSpinCommand.TryRead(request.Body, out var stake, out var lines) || machine.TotalBet(stake, lines) is null)
        {
            return request.Reply(BigSlotFrames.Refused(BigSlotWire.Trial, game, SlotMessages.InvalidBet));
        }

        SlotBoardState state;
        try
        {
            state = await database.BoundedAsync(ct => board.CurrentAsync(ct), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Whether the game is open is not known: no trial (CLAUDE.md rule 16), and still an answer.
            return request.Reply(BigSlotFrames.Refused(BigSlotWire.Trial, game, SlotMessages.Busy));
        }

        if (state.Pools.FirstOrDefault(pool => pool.GameId == machine.GameId && pool.Stake == stake) is not { Open: true } pool)
        {
            return request.Reply(BigSlotFrames.Refused(BigSlotWire.Trial, game, SlotMessages.Maintenance));
        }

        var seat = trials.SeatOf(request.Connection, machine);
        SlotTrialSpin spin;
        lock (seat.Gate)
        {
            if (seat.Free is { } free && free.Stake == stake)
            {
                // One of the socket's free spins, drawn as the version's own are, always a win.
                var (freeSymbols, freeOutcome, after) = TrialDraw.Free(machine, free.Chain, _random, stake, free.Lines);
                var left = free.Left - 1;
                seat.Free = left > 0 ? free with { Left = left, Chain = after } : null;
                spin = new SlotTrialSpin(stake, freeSymbols, freeOutcome.Lines, freeOutcome.Won, 0, null, 0) { FreeSpinsLeft = left };
            }
            else
            {
                seat.Free = null;
                var kind = seat.Deck.Next(_random);
                var symbols = TrialDraw.Of(machine, kind, _random, stake, lines);
                var outcome = machine.Evaluate(symbols, stake, lines);
                PickBonusRound? round = null;
                long bonusWon = 0;
                if (outcome.OpensBonus && machine.Bonus is { } bonus)
                {
                    (round, bonusWon) = TrialDraw.BonusRound(bonus, _random, outcome.BonusSymbols, stake, lines.Length);
                }

                if (outcome.FreeSpins > 0)
                {
                    seat.Free = new SlotTrialFree(stake, lines, outcome.FreeSpins, machine.Chain is null ? ChainState.None : ChainState.Opened(outcome.FreeSpinMultiplier));
                }

                spin = new SlotTrialSpin(stake, symbols, outcome.Lines, outcome.Won, outcome.Jackpot ? pool.Seed : 0, round, bonusWon)
                {
                    FreeSpinsLeft = outcome.FreeSpins,
                    FreeSpinsWon = outcome.FreeSpins,
                };
            }
        }

        return request.Reply(wire.Trial(spin));
    }

    /// <summary>As a spin's: answered, never dropped.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        FrameValues.TryInteger(request.Body["gid"], out var game) && (wires.Of(game) is IBigSlotWire || wires.IsUnwired(game))
            ? request.Reply(BigSlotFrames.Refused(BigSlotWire.Trial, game, why == Unserved.OverBudget ? SlotMessages.TooFast : SlotMessages.Busy))
            : null;
}

/// <summary>
/// X2 PICK 1306, [6,"MiniGame","slotMachinePlugin",{cmd:1306,gid,aid}] (ASX2View.ts:110-119): one card, one ledger transaction
/// (docs/THIET-KE-SLOT-LON.md §5.2), answered once committed with <c>iid</c> and <c>crd</c>. A second click within the click
/// window is the same click: not answered, its first answer is on its way.
/// </summary>
internal sealed partial class SlotGambleCommand(SlotWireTable wires, SlotGambleStore gambles, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    private const int Attempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game) || wires.Of(game) is not IBigSlotWire { Machine.Gamble: not null } wire)
        {
            return null;
        }

        if (!FrameValues.TryInteger(request.Body["aid"], out var asset) || asset != SlotWire.Asset)
        {
            return request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, SlotMessages.NothingToGamble));
        }

        var session = request.Session!;
        SlotGambleOrder order;
        try
        {
            order = new SlotGambleOrder(await gambles.NextGambleIdAsync(cancellationToken), session.PlayerId, session.LoginId, wire.Machine.GameId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.PickNotAttempted(request.Logger, game, ex);
            return request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, SlotMessages.Busy));
        }

        // The click is aimed once, at what it found when it came: every attempt after acts on that, never on what an earlier
        // attempt made of it - an answer lost after its COMMIT would otherwise be a further pick nobody asked for (rule 10).
        SlotGambleAim? aim = null;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                aim ??= await gambles.AimAsync(order, cancellationToken);
                var result = await gambles.PickAsync(aim, cancellationToken);
                return result.Picked is { } picked
                    ? request.Reply(wire.Picked(picked))
                    : result.Refusal == SlotGambleRefusal.TooSoon
                        ? null
                        : request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, Words(result.Refusal!.Value)));
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex)))
            {
                if (attempt == Attempts)
                {
                    Log.PickOutcomeUnknown(request.Logger, game, order.NewGambleId, ex);
                    return request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, SlotMessages.GambleOutcomeUnknown));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.PickFailed(request.Logger, game, order.NewGambleId, ex);
                return request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, SlotMessages.GambleOutcomeUnknown));
            }

            await Task.Delay(Pause, time, cancellationToken);
        }
    }

    /// <summary>Over the budget: the window closes with a word.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        FrameValues.TryInteger(request.Body["gid"], out var game) && wires.Of(game) is IBigSlotWire { Machine.Gamble: not null }
            ? request.Reply(BigSlotFrames.Refused(BigSlotWire.Gamble, game, why == Unserved.OverBudget ? SlotMessages.TooFast : SlotMessages.Busy))
            : null;

    private static string Words(SlotGambleRefusal refusal) => refusal switch
    {
        SlotGambleRefusal.GameClosed => SlotMessages.Maintenance,
        SlotGambleRefusal.SessionEnded => SlotMessages.SessionEnded,
        SlotGambleRefusal.InsufficientFunds => SlotMessages.InsufficientFunds,
        _ => SlotMessages.NothingToGamble,
    };

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "An X2 pick of game {Game} was not attempted: a gamble id could not be taken.")]
        public static partial void PickNotAttempted(ILogger logger, long game, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "An X2 pick of game {Game} (gamble id {Gamble} if it started one): no attempt could settle its outcome; the balance tells.")]
        public static partial void PickOutcomeUnknown(ILogger logger, long game, long gamble, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "An X2 pick of game {Game} (gamble id {Gamble} if it started one) stopped on an error nobody expected; its key may be applied.")]
        public static partial void PickFailed(ILogger logger, long game, long gamble, Exception exception);
    }
}

/// <summary>
/// X2 STOP 1309, [6,"MiniGame","slotMachinePlugin",{cmd:1309,gid,aid}] (ASX2View.ts:213-223): the escrow into the wallet; what cannot
/// be settled now, the next spin or the sweeper settles. Sunwin's client reads no answer and refreshes its balance itself. A version
/// whose client waits for one (<see cref="IBigSlotWire.Stopped"/>: the generation-B Thần Tài, docs/cong/go88/THIET-KE-SLOT-LON.md D5)
/// is told on every way out: after the COMMIT that paid the escrow, or there was none to pay; or once the stop could not pay it, the
/// escrow still the player's. The answer tells no money; the wallet's balance is pushed after the COMMIT.
/// </summary>
internal sealed partial class SlotGambleStopCommand(SlotWireTable wires, SlotGambleStore gambles, TimeProvider time) : IZoneCommandHandler, IZoneCommandRefusal
{
    private const int Attempts = 3;

    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(200);

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["gid"], out var game) || wires.Of(game) is not IBigSlotWire { Machine.Gamble: not null } wire)
        {
            return null;
        }

        var player = request.Session!.PlayerId;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await gambles.CollectAsync(player, wire.Machine.GameId, SlotGambleCollector.Player, cancellationToken);
                return Told(request, wire);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || (ex is not OperationCanceledException && DatabaseErrors.IsTransient(ex)))
            {
                if (attempt == Attempts)
                {
                    Log.StopNotSettled(request.Logger, game, ex);
                    return Told(request, wire);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Log.StopFailed(request.Logger, game, ex);
                return Told(request, wire);
            }

            await Task.Delay(Pause, time, cancellationToken);
        }
    }

    /// <summary>
    /// Not served (over the budget, not logged in): the next spin or the sweeper pays the gamble out. Dropped for a client that reads no
    /// answer; one that waits for it is told all the same.
    /// </summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        FrameValues.TryInteger(request.Body["gid"], out var game) && wires.Of(game) is IBigSlotWire { Machine.Gamble: not null } wire
            ? Told(request, wire)
            : null;

    /// <summary>The version's answer to a stop; nothing for a client that reads none.</summary>
    private static Closing? Told(ZoneRequest request, IBigSlotWire wire) => wire.Stopped() is { } frame ? request.Reply(frame) : null;

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "An X2 stop of game {Game} could not be settled now; the next spin or the sweeper pays it out.")]
        public static partial void StopNotSettled(ILogger logger, long game, Exception exception);

        [LoggerMessage(Level = LogLevel.Error, Message = "An X2 stop of game {Game} stopped on an error nobody expected.")]
        public static partial void StopFailed(ILogger logger, long game, Exception exception);
    }
}
