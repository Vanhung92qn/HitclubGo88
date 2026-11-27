using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.CoUp;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.CoUp;
using Platform.Protocol.Cc30;
using Platform.Protocol.CoUp;

namespace Platform.GameHost.Games.CoUp;

/// <summary>What every Cờ Úp seat of the host shares.</summary>
internal sealed record CoUpServices(CoUpStore Store, ILedgerAccounts Ledger, DatabaseWork Database, CoUpNarrator Narrator, TimeProvider Time);

/// <summary>Cờ Úp on the host's cc30 socket (<see cref="ICc30Game"/>, service "7993").</summary>
internal sealed class CoUpGame(CoUpServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<CoUpSession>();

    public string ServiceId => CoUpWire.ServiceId;

    /// <inheritdoc />
    public short GameId => CoUpHosting.GameId;

    /// <summary>
    /// A sitting (a group, quick join, a new table, a code) and a rematch: refused to a person banned from the game (part B2, Q5).
    /// Every other request goes on — a game's moves, a draw, a resign; a ready (the start refuses a banned person).
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        CoUpWire.JoinGroup,
        CoUpWire.QuickJoin,
        CoUpWire.CreateTable,
        CoUpWire.JoinByCode,
        CoUpWire.Rematch,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

    /// <summary>Cờ Úp's own "closed for maintenance" (error-pushed).</summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(CoUpWire.Error, CoUpFrames.Error(CoUpWire.Maintain, commandId), CoUpWire.ServiceId);

    public ICc30Seat Seat(Cc30Session socket) => new CoUpSession(socket, services, _logger);

    // The table lines show the balances the narrator reads with each table; the cc30 socket tells the wallet itself.
    public void Offer(PlayerBalances balances)
    {
    }
}

/// <summary>
/// Cờ Úp's part of one cc30 socket of a logged-in player (docs/HOP-DONG-CO-UP.md §4): the lobby, sitting down (a group, quick play, a
/// private table), ready and confirm, the moves, draw offers and answers, resigning, the rematch, leaving, <c>glt</c>, chat. Every command
/// is one transaction of the store; its answer is sent after its COMMIT through the socket's watch, naming the command
/// (<c>commandId</c>, GS:132-134) — or an <c>error-pushed</c> naming it.
/// </summary>
internal sealed partial class CoUpSession : ICc30Seat
{
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(5);
    public const int ChatMaxLength = 100;

    private readonly Cc30Session _socket;
    private readonly CoUpServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private CoUpWatch? _watch;
    private long _lastChatAt;

    public CoUpSession(Cc30Session socket, CoUpServices services, ILogger logger)
    {
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    private long PlayerId => _socket.PlayerId;

    public bool Seated
    {
        get
        {
            lock (_lock)
            {
                return _watch is not null;
            }
        }
    }

    /// <summary>The socket ended: the narrator forgets it. Its seat stays — a round goes on, its clock running (owner 2026-11-07, Q10).</summary>
    public void Released()
    {
        Unwatch();
        _services.Narrator.InLobby(_socket, false);
    }

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30Wire.JoinGame => JoinGameAsync(commandId, stop),
        Cc30Wire.LatestState => LatestAsync(commandId, stop),
        CoUpWire.JoinGroup => JoinGroupAsync(data, commandId, stop),
        CoUpWire.QuickJoin => SitAsync(token => _services.Store.QuickSitAsync(PlayerId, token), commandId, CoUpWire.NotEnoughToStart, stop),
        CoUpWire.CreateTable => CreateAsync(data, commandId, stop),
        CoUpWire.FindByCode => FindAsync(data, commandId, stop),
        CoUpWire.JoinByCode => SitAsync(token => _services.Store.SitPrivateAsync(PlayerId, Text(data, "password") ?? string.Empty, token), commandId, CoUpWire.NotEnoughToStart, stop),
        CoUpWire.JoinById => JoinGameAsync(commandId, stop),
        Cc30Wire.LeaveTable => LeaveAsync(commandId, stop),
        CoUpWire.Ready => CommandAsync(token => _services.Store.ReadyAsync(PlayerId, token), commandId, stop),
        CoUpWire.AutoReady => AutoReadyAsync(data, commandId, stop),
        CoUpWire.ConfirmReady => CommandAsync(token => _services.Store.ConfirmAsync(PlayerId, token), commandId, stop),
        CoUpWire.Move => MoveAsync(data, commandId, stop),
        CoUpWire.OfferDraw => CommandAsync(token => _services.Store.OfferDrawAsync(PlayerId, token), commandId, stop),
        CoUpWire.AnswerDraw => CommandAsync(token => _services.Store.AnswerDrawAsync(PlayerId, Flag(data, "agreeHoa"), token), commandId, stop),
        CoUpWire.QuitInfo => CommandAsync(token => Task.FromResult(new CoUpAnswer(null)), commandId, stop),
        CoUpWire.Resign => CommandAsync(token => _services.Store.ResignAsync(PlayerId, token), commandId, stop),
        CoUpWire.Rematch => RematchAsync(data, commandId, stop),
        CoUpWire.AutoRematch => CommandAsync(token => _services.Store.SetAutoRematchAsync(PlayerId, Flag(data, "active"), token), commandId, stop),
        CoUpWire.Active => ActiveAsync(stop),
        Cc30Wire.ReadChat => ReadChatAsync(),
        Cc30Wire.SendChat => ChatAsync(data),
        _ => Ignored(eventName),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby and sitting down
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>client-join-game-result</c> (GS:764-794): the lobby — or, the player seated, straight to its table.</summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        var (room, wallet) = await RoomAsync(stop);
        var seat = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatOfAsync(PlayerId, token), stop);
        if (seat.TableId is { } table && await ReadSeatedAsync(table, stop) is { } read)
        {
            var watch = await WatchAtAsync(read, stop);
            watch.TellWhole(read, (player, frame) => CoUpFrames.JoinGameResult(room, _socket.UserId, _socket.DisplayName, Cc30Rest.AvatarOf(PlayerId), wallet,
                (CoUpWire.TableId(table), player, frame), commandId), CoUpWire.JoinGameResult);
            await _socket.RenewTokenAsync(stop);
            return;
        }

        Unwatch();
        _services.Narrator.InLobby(_socket, true);
        _socket.SendPrivate(CoUpWire.JoinGameResult, CoUpFrames.JoinGameResult(room, _socket.UserId, _socket.DisplayName, Cc30Rest.AvatarOf(PlayerId), wallet, null, commandId),
            CoUpWire.ServiceId);
    }

    /// <summary><c>glt</c> ⇒ <c>multi-state-pushed</c>: at its table, the player and the table; otherwise the lobby.</summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        var (room, _) = await RoomAsync(stop);
        var seat = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatOfAsync(PlayerId, token), stop);
        if (seat.TableId is { } table && await ReadSeatedAsync(table, stop) is { } read)
        {
            var watch = await WatchAtAsync(read, stop);
            watch.TellWhole(read, (player, frame) => CoUpFrames.MultiState(_socket.UserId, room, (CoUpWire.TableId(table), player, frame), commandId), CoUpWire.MultiState);
            await _socket.RenewTokenAsync(stop);
            return;
        }

        Unwatch();
        _services.Narrator.InLobby(_socket, true);
        _socket.SendPrivate(CoUpWire.MultiState, CoUpFrames.MultiState(_socket.UserId, room, null, commandId), CoUpWire.ServiceId);
    }

    /// <summary>A lobby row picked: <c>{groupId, matchTime, betAmount}</c> (BGS:1222-1236); the group is read from its id.</summary>
    private Task JoinGroupAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (!CoUpWire.TryParseGroupId(Text(data, "groupId"), out var stake, out var minutes))
        {
            Refuse(commandId, CoUpWire.NoSuchTable);
            return Task.CompletedTask;
        }

        return SitAsync(token => _services.Store.SitInGroupAsync(PlayerId, new CoUpGroup(stake, minutes), token), commandId, CoUpWire.NotEnoughToStart, stop);
    }

    /// <summary>"Tạo bàn": <c>{betAmount: "&lt;coins&gt;", time: 0 (5') | 1 (10')}</c> (PCR:135-145).</summary>
    private Task CreateAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var time = Number(data, "time");
        if (Number(data, "betAmount") is not { } stake || time is not (0 or 1))
        {
            Refuse(commandId, CoUpWire.NoSuchTable);
            return Task.CompletedTask;
        }

        var minutes = (short)(time == 1 ? 10 : 5);
        return SitAsync(token => _services.Store.CreatePrivateAsync(PlayerId, new CoUpGroup(stake, minutes), token), commandId, CoUpWire.NotEnoughToCreate, stop);
    }

    /// <summary>A code looked up (<c>get-table-info-by-pass-request</c>): <c>lobby-data-update</c> naming the command, or 0021.</summary>
    private async Task FindAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var found = Text(data, "password") is { } code ? await _services.Database.BoundedAsync(token => _services.Store.FindPrivateAsync(code, token), stop) : null;
        if (found is null)
        {
            Refuse(commandId, CoUpWire.NoSuchTable);
            return;
        }

        var rules = ClockRules.ForMinutes(found.Minutes);
        var host = new CoUpLine(CoUpView.Id(found.HostId), found.HostName, Cc30Rest.AvatarOf(found.HostId), 0, true);
        _socket.SendPrivate(CoUpWire.LobbyData, CoUpFrames.LobbyData(host, found.Stake, found.Minutes * 60, (int)(rules.TurnMs / 1000), commandId), CoUpWire.ServiceId);
    }

    /// <summary>Sitting down by any way: the table joined is told as <c>client-join-table-result</c> naming the command.</summary>
    private async Task SitAsync(Func<CancellationToken, Task<CoUpAnswer>> sit, string? commandId, string noMoney, CancellationToken stop)
    {
        var answer = await _services.Database.BoundedAsync(sit, stop);
        if (!answer.Done || answer.TableId is not { } table)
        {
            Refuse(commandId, answer.Refusal switch
            {
                CoUpRefusal.NoMoney => noMoney,
                CoUpRefusal.SwitchClosed => CoUpWire.Maintain,
                _ => CoUpWire.NoSuchTable,
            });
            return;
        }

        _services.Narrator.Wake();
        if (await ReadSeatedAsync(table, stop) is not { } read)
        {
            Refuse(commandId, CoUpWire.NoSuchTable);
            return;
        }

        var watch = await WatchAtAsync(read, stop);
        watch.TellWhole(read, (player, frame) => CoUpFrames.JoinTableResult(_socket.UserId, CoUpWire.TableId(table), player, frame, commandId), CoUpWire.JoinTableResult);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary><c>client-leave-table-request</c> ⇒ <c>client-leave-table-result</c> naming it — refused (0016) while a round of its is played.</summary>
    private async Task LeaveAsync(string? commandId, CancellationToken stop)
    {
        var answer = await _services.Database.BoundedAsync(token => _services.Store.LeaveAsync(PlayerId, token), stop);
        if (answer.Refusal == CoUpRefusal.WrongPhase)
        {
            Refuse(commandId, "0016");
            return;
        }

        Unwatch();
        _services.Narrator.Wake();
        _services.Narrator.InLobby(_socket, true);
        _socket.SendPrivate(CoUpWire.LeaveTableResult, CoUpFrames.LeaveTable(commandId), CoUpWire.ServiceId);
    }

    /// <summary>"Tái đấu": yes (<c>quickStart 1</c>, or <c>0/0</c> when auto) — or no (<c>cancel 1</c>): back to the lobby, the command's own leave.</summary>
    private async Task RematchAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var again = Number(data, "cancel") is not 1;
        var answer = await _services.Database.BoundedAsync(token => _services.Store.RematchAsync(PlayerId, again, token), stop);
        if (!again && answer.Done)
        {
            Unwatch();
            _services.Narrator.Wake();
            _services.Narrator.InLobby(_socket, true);
            _socket.SendPrivate(CoUpWire.LeaveTableResult, CoUpFrames.LeaveTable(commandId), CoUpWire.ServiceId);
            return;
        }

        await AnsweredAsync(answer, commandId, stop);
    }

    private async Task AutoReadyAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var active = Flag(data, "active");
        var answer = await _services.Database.BoundedAsync(token => _services.Store.SetAutoReadyAsync(PlayerId, active, token), stop);
        if (CurrentWatch() is { } watch)
        {
            watch.AutoReady = active;
        }

        if (CurrentWatch() is null)
        {
            // In the lobby: answered by a private state-updated carrying sard (GS:152-158).
            _socket.SendVersioned(CoUpWire.StateUpdated, CoUpWire.ServiceId, version =>
                CoUpFrames.PlayerUpdate(CoUpFrames.Command(new JsonObject { ["sard"] = active, ["version"] = version }, commandId)));
            return;
        }

        await AnsweredAsync(answer, commandId, stop);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Playing
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A move <c>{indexOld, indexNew}</c>: played — the move frame naming the command; refused — the move frame with <c>drs</c>, which takes
    /// the client's piece back (an <c>error-pushed 0053</c> alone would leave it where the client moved it, DIR:528-530).
    /// </summary>
    private async Task MoveAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (Number(data, "indexOld") is not { } from || Number(data, "indexNew") is not { } to || from is < 0 or > 89 || to is < 0 or > 89 || commandId is null)
        {
            Refuse(commandId, CoUpWire.MoveInvalid);
            return;
        }

        var move = new Move((int)from, (int)to);
        var answer = await _services.Database.BoundedAsync(token => _services.Store.PlayAsync(PlayerId, move, commandId, token), stop);
        if (answer.Done)
        {
            await AnsweredAsync(answer, commandId, stop);
            return;
        }

        var code = answer.Refusal switch
        {
            CoUpRefusal.PerpetualCheck => CoUpWire.PerpetualCheck,
            CoUpRefusal.PerpetualChase => CoUpWire.PerpetualChase,
            CoUpRefusal.TimedOut => CoUpWire.MoveTimedOut,
            _ => CoUpWire.MoveInvalid,
        };
        if (CurrentWatch() is { } watch && await ReadSeatedAsync(watch.TableId, stop) is { } read)
        {
            watch.Tell(read, commandId, CoUpView.Refused(CoUpView.Shown(read), move, code));
            return;
        }

        Refuse(commandId, code);
    }

    private async Task ActiveAsync(CancellationToken stop)
    {
        if (Seated)
        {
            await _services.Database.BoundedAsync(
                async token =>
                {
                    await _services.Store.TouchAsync([PlayerId], token);
                    return true;
                },
                stop);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Answers
    // ---------------------------------------------------------------------------------------------------------------------

    private async Task CommandAsync(Func<CancellationToken, Task<CoUpAnswer>> command, string? commandId, CancellationToken stop) =>
        await AnsweredAsync(await _services.Database.BoundedAsync(command, stop), commandId, stop);

    /// <summary>After a command committed (or was refused): the table read again and the player's state sent naming the command.</summary>
    private async Task AnsweredAsync(CoUpAnswer answer, string? commandId, CancellationToken stop)
    {
        // Told first, the narrator woken after: what the command did goes out naming it (a move is never told twice — the client would
        // take a second frame of the same move for a lost one and send it again).
        if (CurrentWatch() is { } watch && await ReadSeatedAsync(watch.TableId, stop) is { } read)
        {
            watch.Tell(read, commandId);
            _services.Narrator.Wake();
            return;
        }

        _services.Narrator.Wake();

        if (!answer.Done)
        {
            Refuse(commandId, CoUpWire.NotInTable);
        }
    }

    private void Refuse(string? commandId, string code) =>
        _socket.SendPrivate(CoUpWire.Error, CoUpFrames.Error(code, commandId), CoUpWire.ServiceId);

    // ---------------------------------------------------------------------------------------------------------------------
    // Chat
    // ---------------------------------------------------------------------------------------------------------------------

    private Task ReadChatAsync()
    {
        if (CurrentWatch() is { } watch)
        {
            _socket.SendPrivate(Cc30Wire.ChatHistory, new JsonObject
            {
                ["groupId"] = CoUpWire.TableId(watch.TableId),
                ["listMessageChat"] = _services.Narrator.ChatHistory(watch.TableId),
                ["serviceId"] = CoUpWire.ServiceId,
            }, CoUpWire.ServiceId);
        }

        return Task.CompletedTask;
    }

    private Task ChatAsync(JsonObject data)
    {
        var text = Platform.GameHost.Games.Xeng.XengSession.ChatLine(Text(data, "content"), _socket.UserId);
        var watch = CurrentWatch();
        lock (_lock)
        {
            if (watch is null || text is null || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        _services.Narrator.Chat(watch.TableId, PlayerId, _socket.DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The table read whole, when this player sits there.</summary>
    private async Task<CoUpTableRead?> ReadSeatedAsync(long tableId, CancellationToken stop)
    {
        var read = await _services.Database.BoundedAsync(token => _services.Store.ReadTableAsync(tableId, token), stop);
        return read is not null && read.Seats.Any(seat => seat.PlayerId == PlayerId) ? read : null;
    }

    private async Task<CoUpWatch> WatchAtAsync(CoUpTableRead read, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_watch is { } kept && kept.TableId == read.Table.Id)
            {
                return kept;
            }
        }

        Unwatch();
        var autoReady = await _services.Database.BoundedAsync(token => _services.Store.ReadAutoReadyAsync(PlayerId, token), stop);
        var watch = new CoUpWatch(_socket, read.Table.Id, PlayerId, autoReady);
        lock (_lock)
        {
            _watch = watch;
        }

        _services.Narrator.Watch(watch);
        return watch;
    }

    private void Unwatch()
    {
        CoUpWatch? watch;
        lock (_lock)
        {
            watch = _watch;
            _watch = null;
        }

        if (watch is not null)
        {
            _services.Narrator.Unwatch(watch);
        }
    }

    private CoUpWatch? CurrentWatch()
    {
        lock (_lock)
        {
            return _watch;
        }
    }

    /// <summary>The lobby's room for this player and its wallet.</summary>
    private async Task<(JsonObject Room, long Wallet)> RoomAsync(CancellationToken stop)
    {
        var groups = await _services.Database.BoundedAsync(token => _services.Store.ReadGroupsAsync(token), stop);
        var autoReady = await _services.Database.BoundedAsync(token => _services.Store.ReadAutoReadyAsync(PlayerId, token), stop);
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        var wallet = _socket.Own(balances)?.Gold ?? 0;
        return (CoUpFrames.Room(CoUpLobby.Rows(groups), autoReady), wallet);
    }

    private static long? Number(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<long>(out var whole) => whole,
        JsonValue value when value.TryGetValue<double>(out var real) && real == Math.Floor(real) && Math.Abs(real) < 9e15 => (long)real,
        JsonValue value when value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static bool Flag(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
        JsonValue value when value.TryGetValue<long>(out var number) => number != 0,
        _ => false,
    };

    private static string? Text(JsonObject data, string key) => Cc30Session.Text(data, key);

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Co Up request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
