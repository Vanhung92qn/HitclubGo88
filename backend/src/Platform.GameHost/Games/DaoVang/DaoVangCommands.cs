using System.Text.Json.Nodes;
using Games.DaoVang;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.DaoVang;
using Platform.Protocol.DaoVang;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.DaoVang;

/// <summary>What the client is told, in its language (docs/cong/go88/HOP-DONG-DAO-VANG.md §6.2).</summary>
internal static class DaoVangMessages
{
    public const string InsufficientFunds = "Không đủ tiền.";
    public const string Maintenance = "Game đang bảo trì.";
    public const string TooFast = "Thao tác quá nhanh.";
    public const string Busy = "Hệ thống đang bận, vui lòng thử lại.";
    public const string SessionEnded = "Phiên đăng nhập đã kết thúc.";
    public const string NotAllowed = "Lựa chọn không hợp lệ.";
    public const string Stale = "Lượt chơi đã kết thúc, hãy bắt đầu lượt mới.";
    public const string NothingToTake = "Hãy đập ít nhất một cục đá.";
}

/// <summary>
/// Đào Vàng's requests on the minigame socket — <c>[6,"MiniGame","goalMachinePlugin",{cmd,…}]</c> — as the zone table declares
/// them (docs/cong/go88/HOP-DONG-DAO-VANG.md §5). Answers go out only after the COMMIT (CLAUDE.md rule 19).
/// </summary>
internal sealed class DaoVangCommands(
    DaoVangSessionStore sessions, DaoVangNarrator narrator, DaoVangVirtualFeed feed, DatabaseWork database, ILogger<DaoVangCommands> logger)
{
    /// <summary>
    /// A session's moves, per player over all its sockets: 20 at once, then one every 200 ms. A rock takes the client about a
    /// second to break open (its animation), so this is far above a person clicking.
    /// </summary>
    public static readonly RequestBudget Turns = new("daovang turns", 20, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>1502: once on entering the scene, and again after every reconnection (MineSweeperController.ts:184-200).</summary>
    public static readonly RequestBudget Subscriptions = new("daovang info", 5, TimeSpan.FromSeconds(2));

    public IReadOnlyList<ZoneCommand> Declared { get; } =
    [
        new ZoneCommand(
            DaoVangWire.Zone, DaoVangWire.Plugin, DaoVangWire.Subscribe, QueueClass.Foldable, Subscriptions,
            RequiresLogin: true, new DaoVangSubscribeCommand(sessions, narrator, feed, database, logger)),
        // Only a turn that opens a session stakes money; breaking the next rock and taking the money go on with what is already
        // in play, and the client sends all three under 1501 (the owner's Q5).
        new ZoneCommand(
            DaoVangWire.Zone, DaoVangWire.Plugin, DaoVangWire.Spin, QueueClass.Ordered, Turns,
            RequiresLogin: true, new DaoVangSpinCommand(sessions, narrator, feed, database, logger),
            new ZoneStake(DaoVangBody.StakedGame, (_, words) => DaoVangFrames.SpinRefused(words))),
        new ZoneCommand(
            DaoVangWire.Zone, DaoVangWire.Plugin, DaoVangWire.Unsubscribe, QueueClass.Droppable, Subscriptions,
            RequiresLogin: true, new DaoVangLeaveCommand()),
    ];
}

/// <summary>SUBSCRIBLE 1502: the paytable, the player's newest session and who else has been winning (§6.1).</summary>
internal sealed class DaoVangSubscribeCommand(
    DaoVangSessionStore sessions, DaoVangNarrator narrator, DaoVangVirtualFeed feed, DatabaseWork database, ILogger logger)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>How many rows the client's popup keeps (PopupInfoUserBetMines.ts:36-45).</summary>
    private const int Played = 30;

    /// <summary>The stake and bomb count the client puts on the board for a player who has never played (MineSweeperController.ts:231-232).</summary>
    private static readonly (long Stake, int Mines) FirstSettings = (10_000, 1);

    /// <summary>The whole paytable, built once: the very numbers <see cref="Paytable.Paid"/> pays out of.</summary>
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<long>> Table = BuildTable();

    /// <summary>Over its budget: nothing. The client asks again at its next reconnection, and its board is unchanged meanwhile.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => null;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watch = narrator.Watch(request.Watches!, session.PlayerId);
        try
        {
            var view = await database.BoundedAsync(ct => sessions.ClaimAsync(session.PlayerId, watch.Token, ct), cancellationToken).ConfigureAwait(false);
            var played = feed.Played(await database.BoundedAsync(ct => sessions.ReadPlaysAsync(Played, ct), cancellationToken).ConfigureAwait(false));
            return request.Reply(DaoVangFrames.Subscribed(
                Table,
                (long)sessions.Options.Hold.TotalMilliseconds,
                view is { Ended: false } open
                    ? new DaoVangOpenShown(open.SessionId, open.Stake, open.Mines, open.Opened, open.Gold, open.Held, open.RemainingMs)
                    : null,
                view is { Ended: true } last
                    ? new DaoVangEndedShown(last.SessionId, last.Stake, last.Mines, last.AutoTaken, last.Paid)
                    : null,
                view is null ? FirstSettings : (view.Stake, view.Mines),
                feed.Online(narrator.Watching),
                played.Select(row => new DaoVangPlayed(row.PlayerId, row.Name, row.Stake, row.Paid, row.Factor)).ToArray(),
                first: view is null));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Unanswered: the client asks again on its next reconnection, and the session is where its row says.
            DaoVangLog.Failed(logger, "1502", ex);
            return null;
        }
    }

    private static Dictionary<int, IReadOnlyList<long>> BuildTable()
    {
        var table = new Dictionary<int, IReadOnlyList<long>>(Board.MostMines);
        for (var mines = Board.LeastMines; mines <= Board.MostMines; mines++)
        {
            table[mines] = Paytable.RowOf(mines);
        }

        return table;
    }
}

/// <summary>
/// SPIN 1501: the client's one command for every move of a session (MineSweeperRequestHandle.ts:43-94). What it carries says
/// which move it is — <c>stp</c> takes the money, <c>sAPos</c> is one automatic turn, <c>sPos</c> breaks a rock (opening the
/// session when none stands open).
/// </summary>
internal sealed class DaoVangSpinCommand(
    DaoVangSessionStore sessions, DaoVangNarrator narrator, DaoVangVirtualFeed feed, DatabaseWork database, ILogger logger)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>Over the budget, or the zone not logged in: a toast, which puts the client back at its start (MSC:156-163).</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(DaoVangFrames.SpinRefused(why == Unserved.OverBudget ? DaoVangMessages.TooFast : DaoVangMessages.Busy));

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        var session = request.Session!;
        var watch = narrator.Watch(request.Watches!, session.PlayerId);
        try
        {
            var turn = await TakeTurnAsync(session.PlayerId, session.LoginId, watch.Token, request.Body, cancellationToken).ConfigureAwait(false);
            if (turn.Move is not { } move)
            {
                return request.Reply(DaoVangFrames.SpinRefused(Words(turn.Refusal)));
            }

            return request.Reply(move.Ended
                ? DaoVangFrames.Ended(new DaoVangEndShown(move.SessionId, move.Opened, move.Bombs ?? [], move.Paid, move.AutoTaken))
                : DaoVangFrames.Broken(new DaoVangBrokenShown(move.Opened, move.Held, move.RemainingMs, Steps(move), feed.Online(narrator.Watching))));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The row alone knows whether it applied: the player is told to wait and the next 1502 reads it (CLAUDE.md rule 10).
            DaoVangLog.Failed(logger, "1501", ex);
            return request.Reply(DaoVangFrames.SpinRefused(DaoVangMessages.Busy));
        }
    }

    private Task<DaoVangTurn> TakeTurnAsync(long playerId, long loginId, Guid watch, JsonObject body, CancellationToken cancellationToken)
    {
        if (DaoVangBody.IsTake(body))
        {
            return database.BoundedAsync(ct => sessions.TakeAsync(playerId, watch, ct), cancellationToken);
        }

        if (!DaoVangBody.TryTurn(body, out var stake, out var mines))
        {
            return Task.FromResult(new DaoVangTurn(null, DaoVangRefusal.NotAMove));
        }

        if (DaoVangBody.TryAutomatic(body, out var cells))
        {
            return database.BoundedAsync(ct => sessions.OpenAsync(playerId, loginId, stake, mines, cells, auto: true, watch, ct), cancellationToken);
        }

        // A frame with neither stp, sAPos nor sPos is the start button of the ordinary mode, which the scene never lights
        // (MineSweeperController.ts:586): refused, and nothing is written.
        return DaoVangBody.TryCell(body, out var cell)
            ? database.BoundedAsync(ct => sessions.PlayAsync(playerId, loginId, stake, mines, cell, watch, ct), cancellationToken)
            : Task.FromResult(new DaoVangTurn(null, DaoVangRefusal.NotAMove));
    }

    /// <summary>
    /// <c>al</c> of a 1501 that leaves the session standing: what it would have paid at one rock of gold, at two, up to the gold
    /// it has (MSC:377-385). The client shows the difference of the last two as the money flying up.
    /// </summary>
    private static long[] Steps(DaoVangMove move)
    {
        var steps = new long[move.Gold];
        for (var gold = 1; gold <= move.Gold; gold++)
        {
            steps[gold - 1] = Paytable.Paid(move.Stake, move.Mines, gold);
        }

        return steps;
    }

    private static string Words(DaoVangRefusal refusal) => refusal switch
    {
        DaoVangRefusal.InsufficientFunds => DaoVangMessages.InsufficientFunds,
        DaoVangRefusal.Closed => DaoVangMessages.Maintenance,
        DaoVangRefusal.SessionEnded => DaoVangMessages.SessionEnded,
        DaoVangRefusal.NothingToTake => DaoVangMessages.NothingToTake,
        DaoVangRefusal.Stale or DaoVangRefusal.AlreadyOpen => DaoVangMessages.Stale,
        _ => DaoVangMessages.NotAllowed,
    };
}

/// <summary>UNSUBSCRIBLE 1503: the player left the scene. Nothing to answer, and nothing to undo — the session is its row.</summary>
internal sealed class DaoVangLeaveCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);
}

/// <summary>A request's numbers: whole, in range, as the client writes them. Anything else is not a move.</summary>
internal static class DaoVangBody
{
    /// <summary>The game a 1501 stakes money on: only one that opens a session — never a rock of a session already paid for.</summary>
    public static int? StakedGame(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return IsTake(body) ? null : DaoVangOptions.GameId;
    }

    /// <summary>NHẬN: <c>stp</c>, which the client only ever sends true (MineSweeperRequestHandle.ts:86-94).</summary>
    public static bool IsTake(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body["stp"] is JsonValue stop && stop.TryGetValue<bool>(out var taking) && taking;
    }

    /// <summary>The stake and the bomb count a turn carries, and the one asset the client plays in.</summary>
    public static bool TryTurn(JsonObject body, out long stake, out int mines)
    {
        ArgumentNullException.ThrowIfNull(body);
        mines = 0;
        if (!FrameValues.TryInteger(body["b"], out stake) || stake is < 1 or > MoneyLimits.MaxAbsoluteAmount
            || !FrameValues.TryInteger(body["aid"], out var asset) || asset != DaoVangWire.Asset
            || !FrameValues.TryInteger(body["nBp"], out var bombs) || bombs is < 0 or > Board.Cells)
        {
            return false;
        }

        mines = (int)bombs;
        return true;
    }

    /// <summary>One rock: <c>sPos</c>, a cell of the board.</summary>
    public static bool TryCell(JsonObject body, out int cell)
    {
        ArgumentNullException.ThrowIfNull(body);
        cell = -1;
        if (!FrameValues.TryInteger(body["sPos"], out var at) || at is < 0 or >= Board.Cells)
        {
            return false;
        }

        cell = (int)at;
        return true;
    }

    /// <summary>One automatic turn: <c>sAPos</c>, the rocks it breaks in order. The rules refuse a bad set; here only the shape is read.</summary>
    public static bool TryAutomatic(JsonObject body, out IReadOnlyList<int> cells)
    {
        ArgumentNullException.ThrowIfNull(body);
        cells = [];
        if (body["sAPos"] is not JsonArray asked || asked.Count is 0 or > Board.Cells)
        {
            return false;
        }

        var picked = new int[asked.Count];
        for (var at = 0; at < asked.Count; at++)
        {
            if (!FrameValues.TryInteger(asked[at], out var cell) || cell is < 0 or >= Board.Cells)
            {
                return false;
            }

            picked[at] = (int)cell;
        }

        cells = picked;
        return true;
    }
}

internal static partial class DaoVangLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Đào Vàng's request {What} ended without an answer")]
    public static partial void Failed(ILogger logger, string what, Exception exception);
}
