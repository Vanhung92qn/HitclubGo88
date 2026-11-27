using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.Poker.Aof;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Poker;
using Platform.Protocol.Cc30;
using Platform.Protocol.Poker.Aof;

namespace Platform.GameHost.Games.Poker.Aof;

/// <summary>What every Poker AOF seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record PokerAofServices(PokerTableStore Store, ILedgerAccounts Ledger, DatabaseWork Database, PokerAofNarrator Narrator, TimeProvider Time);

/// <summary>Poker AOF on the host's cc30 socket (<see cref="ICc30Game"/>, service "7985").</summary>
internal sealed class PokerAofGame(PokerAofServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<PokerAofSession>();

    public string ServiceId => PokerAofWire.ServiceId;

    /// <inheritdoc />
    public short GameId => PokerAofHosting.GameId;

    /// <summary>
    /// A place bought in at a table (a group, quick join, a table by id, a sit-down): refused to a person banned from the game (part B2, Q5).
    /// Every other request goes on — a hand's all-in or fold, a cash-out, sitting out or back (between hands the sitting ends).
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        PokerAofWire.JoinTableByGroup,
        PokerAofWire.QuickJoin,
        PokerAofWire.JoinTableWithId,
        PokerAofWire.SitDown,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

    /// <summary>Poker AOF's own "table disabled" (ep, code and c).</summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(Cc30Wire.Error, PokerAofSession.ErrorFrame(PokerAofWire.Errors.TableDisabled, commandId), PokerAofWire.ServiceId);

    public ICc30Seat Seat(Cc30Session socket) => new PokerAofSession(socket, services, _logger);

    /// <summary>The wallet shows through the platform's own <c>wallet-updated</c>; the table shows stacks, not wallets.</summary>
    public void Offer(PlayerBalances balances)
    {
    }
}

/// <summary>
/// Poker AOF's part of one cc30 socket of a logged-in player (docs/HOP-DONG-POKER-AOF.md §4–5): the lobby, the tables (by group, quick
/// play, by id), <c>glt</c>, leaving, a seat's commands. Every command is one transaction of the store, and its answer is sent after its
/// COMMIT through the socket's watch — the frame about it, named as the client waits for it (rule 19).
/// </summary>
internal sealed partial class PokerAofSession : ICc30Seat
{
    /// <summary>A chat line at most this long, and one every <see cref="ChatEvery"/> (as the other cc30 tables).</summary>
    public const int ChatMaxLength = 80;

    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    private readonly Cc30Session _socket;
    private readonly PokerAofServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private PokerAofWatch? _watch;
    private long _lastChatAt;

    public PokerAofSession(Cc30Session socket, PokerAofServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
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

    /// <summary>The socket ended: the narrator forgets it. Its sitting stays until it is swept (its hand plays on, time-outs folding it).</summary>
    public void Released()
    {
        Unwatch();
        _services.Narrator.InLobby(_socket, there: false);
    }

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30Wire.JoinGame => JoinGameAsync(commandId, stop),
        Cc30Wire.LatestState => LatestAsync(commandId, stop),
        PokerAofWire.JoinTableByGroup => JoinGroupAsync(data, commandId, stop),
        PokerAofWire.QuickJoin => QuickJoinAsync(commandId, stop),
        PokerAofWire.JoinTableWithId => JoinByIdAsync(data, commandId, stop),
        Cc30Wire.LeaveTable => LeaveAsync(commandId, stop),
        PokerAofWire.SitDown => SitDownAsync(data, commandId, stop),
        PokerAofWire.StandUp => StandUpAsync(commandId, stop),
        PokerAofWire.ReturnSeat => SeatCommandAsync(commandId, PokerAofWire.ReturnSeatResult, PokerAofTold.Returned, token => _services.Store.ReturnSeatAsync(PlayerId, token), stop),
        PokerAofWire.SitOut => SeatCommandAsync(commandId, PokerAofWire.SitOutResult, PokerAofTold.SatOut, token => _services.Store.SitOutAsync(PlayerId, token), stop),
        PokerAofWire.AllIn => ActAsync(AofMove.AllIn, commandId, PokerAofWire.AllInResult, stop),
        PokerAofWire.Fold => ActAsync(AofMove.Fold, commandId, PokerAofWire.FoldResult, stop),
        PokerAofWire.CashOut => CashOutAsync(data, commandId, stop),
        PokerAofWire.RegisterAutoCashOut => SeatCommandAsync(
            commandId, PokerAofWire.RegisterAutoCashOutResult, PokerAofTold.Commands, token => _services.Store.SetAutoCashOutAsync(PlayerId, Number(data, "amount") ?? 0, token), stop),
        PokerAofWire.UnregisterAutoCashOut => SeatCommandAsync(
            commandId, PokerAofWire.UnregisterAutoCashOutResult, PokerAofTold.Commands, token => _services.Store.SetAutoCashOutAsync(PlayerId, null, token), stop),
        PokerAofWire.PlayerInfo => PlayerInfoAsync(data, commandId, stop),
        Cc30Wire.ReadChat => ReadChatAsync(),
        Cc30Wire.SendChat => ChatAsync(data),
        _ => Ignored(eventName),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>jg</c> (BTGameState.ts:538-569): the lobby — or, the player sits at a table already, straight to it, its whole state beside. The
    /// socket's token is renewed (the client may have come with one near its end).
    /// </summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var room = await _services.Narrator.RoomAsync(stop);
        var extend = Extend(wallet);
        if (await SittingTableAsync(stop) is { } read)
        {
            var watch = WatchAt(read);
            var userId = _socket.UserId;
            watch.TellWhole(read, PokerAofWire.JoinGameResult, (player, table) => new JsonObject
            {
                ["userInfo"] = new JsonObject { ["tableId"] = PokerAofWire.TableId(read.Table.Id) },
                ["extendData"] = extend,
                [userId] = player,
                [PokerAofWire.TableId(read.Table.Id)] = table,
                ["cId"] = commandId ?? string.Empty,
                ["commandId"] = commandId ?? string.Empty,
            });
            await _socket.RenewTokenAsync(stop);
            return;
        }

        _services.Narrator.InLobby(_socket, there: true);
        _socket.SendPrivate(PokerAofWire.JoinGameResult, new JsonObject
        {
            [PokerAofWire.ServiceId] = new JsonObject { ["tg"] = room },
            ["extendData"] = extend,
            ["cId"] = commandId ?? string.Empty,
            ["commandId"] = commandId ?? string.Empty,
        }, PokerAofWire.ServiceId);
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary><c>glt</c> ⇒ <c>msp</c> (BTGameState.ts:981-1024): at its table, the whole state; otherwise the lobby.</summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        if ((await SittingTableAsync(stop) ?? await WatchedTableAsync(stop)) is { } read)
        {
            var watch = WatchAt(read);
            var userId = _socket.UserId;
            watch.TellWhole(read, PokerAofWire.MultiState, (player, table) => new JsonObject
            {
                [userId] = player,
                [PokerAofWire.TableId(read.Table.Id)] = table,
                ["cId"] = commandId ?? string.Empty,
                ["commandId"] = commandId ?? string.Empty,
            });
            await _socket.RenewTokenAsync(stop);
            return;
        }

        Unwatch();
        _services.Narrator.InLobby(_socket, there: true);
        _socket.SendPrivate(PokerAofWire.MultiState, new JsonObject
        {
            [PokerAofWire.ServiceId] = new JsonObject { ["tg"] = await _services.Narrator.RoomAsync(stop) },
            ["cId"] = commandId ?? string.Empty,
            ["commandId"] = commandId ?? string.Empty,
        }, PokerAofWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Tables
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>client-join-table-request {tableGroupId}</c> (BTGameState.ts:1207-1220): a table of the group, and a place there (Q7) ⇒ <c>jt</c>.</summary>
    private async Task JoinGroupAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (!PokerAofWire.TryParseGroupId(Text(data, "tableGroupId"), out var capacity, out var level))
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        await JoinAsync(level, capacity, commandId, PokerAofWire.JoinTableResult, stop);
    }

    /// <summary>
    /// "Chơi ngay" (<c>client-quick-join-table-request</c>, GameState7985.ts:257-268) ⇒ <c>qjt</c>: the highest level the wallet sits at, at a
    /// table of four, else of two.
    /// </summary>
    private async Task QuickJoinAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var levels = await _services.Database.BoundedAsync(token => _services.Store.ReadLevelsAsync(token), stop);
        var best = levels.Where(l => l.MinAmount <= wallet).OrderByDescending(l => l.Level).ThenByDescending(l => l.Capacity).FirstOrDefault();
        if (best is null)
        {
            Refuse(commandId, PokerAofWire.Errors.NotEnoughToJoin);
            return;
        }

        await JoinAsync(best.Level, best.Capacity, commandId, PokerAofWire.QuickJoinResult, stop);
    }

    /// <summary><c>client-join-table-with-id-request {tableId}</c>: that table, and a place if one is free — or a look at it.</summary>
    private async Task JoinByIdAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (!PokerAofWire.TryParseTableId(Text(data, "tableId"), out var tableId))
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        await SitThenTellAsync(tableId, commandId, PokerAofWire.JoinTableResult, stop);
    }

    private async Task JoinAsync(short level, short capacity, string? commandId, string answerName, CancellationToken stop)
    {
        // Two newcomers may meet at one last place: the second asks for a table again.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var table = await _services.Database.BoundedAsync(token => _services.Store.TableForAsync(level, capacity, token), stop);
            if (table is not { } chosen)
            {
                Refuse(commandId, PokerAofWire.Errors.Unexpected);
                return;
            }

            if (await SitThenTellAsync(chosen, commandId, answerName, stop) != PokerRefusal.Full)
            {
                return;
            }
        }

        Refuse(commandId, PokerAofWire.Errors.Unexpected);
    }

    // A place at the table bought in (the level's buy-in), then the table's whole state as answerName. A player who sits elsewhere is
    // taken to that table; one short of the buy-in is told 0001 and stays in the lobby.
    private async Task<PokerRefusal?> SitThenTellAsync(long tableId, string? commandId, string answerName, CancellationToken stop)
    {
        var sitting = await _services.Database.BoundedAsync(token => _services.Store.SitAsync(tableId, PlayerId, 0, machine: false, token), stop);
        var at = sitting.Answer.Refusal switch
        {
            null => tableId,
            PokerRefusal.Elsewhere => sitting.ElsewhereTableId ?? tableId,
            _ => (long?)null,
        };
        if (at is not { } shown)
        {
            if (sitting.Answer.Refusal != PokerRefusal.Full)
            {
                Refuse(commandId, Code(sitting.Answer.Refusal!.Value));
            }

            return sitting.Answer.Refusal;
        }

        _services.Narrator.Wake();
        var read = await _services.Database.BoundedAsync(token => _services.Store.ReadTableSnapshotAsync(shown, token), stop)
            ?? throw new InvalidOperationException($"Poker AOF: table {shown} is gone.");
        var watch = WatchAt(read);
        var userId = _socket.UserId;
        watch.TellWhole(read, answerName, (player, table) => new JsonObject
        {
            ["groupId"] = PokerAofWire.TableId(read.Table.Id),
            [userId] = player,
            [PokerAofWire.TableId(read.Table.Id)] = table,
            ["cId"] = commandId ?? string.Empty,
            ["commandId"] = commandId ?? string.Empty,
        });
        await _socket.RenewTokenAsync(stop);
        return null;
    }

    /// <summary>
    /// <c>client-leave-table-request</c> ⇒ <c>lt</c> with the lobby (BTBonusGameState.ts:144-195): the sitting ends and its stack goes back —
    /// refused while it is dealt into a live hand (<c>0017</c>: the client registers to leave, THIET-KE §7.4; it leaves after the hand).
    /// </summary>
    private async Task LeaveAsync(string? commandId, CancellationToken stop)
    {
        if (await _services.Database.BoundedAsync(token => _services.Store.ReadSittingAsync(PlayerId, token), stop) is { } sitting)
        {
            var answer = await _services.Database.BoundedAsync(token => _services.Store.EndSittingAsync(sitting.Id, PokerLeft.LeftTable, token), stop);
            if (answer.Refusal == PokerRefusal.InHand)
            {
                await _services.Database.BoundedAsync(token => _services.Store.LeaveAfterHandAsync(PlayerId, leave: true, token), stop);
                Refuse(commandId, PokerAofWire.Errors.CannotLeaveWhilePlaying);
                return;
            }
        }

        Unwatch();
        _services.Narrator.Wake();
        _services.Narrator.InLobby(_socket, there: true);
        _socket.SendPrivate(PokerAofWire.LeaveTableResult, new JsonObject
        {
            [PokerAofWire.ServiceId] = new JsonObject { ["tg"] = await _services.Narrator.RoomAsync(stop) },
            ["cId"] = commandId ?? string.Empty,
            ["commandId"] = commandId ?? string.Empty,
        }, PokerAofWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // A seat's commands
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary><c>player-sitdown {seat}</c> ⇒ <c>psd</c>: one who looks at the table takes that place, bought in.</summary>
    private async Task SitDownAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        var seat = (short)Math.Clamp(Number(data, "seat") ?? 0, 0, 9);
        var sitting = await _services.Database.BoundedAsync(token => _services.Store.SitAsync(watch.TableId, PlayerId, seat, machine: false, token), stop);
        if (!sitting.Answer.IsDone)
        {
            Refuse(commandId, Code(sitting.Answer.Refusal!.Value));
            return;
        }

        await AnswerAsync(watch, PokerAofWire.SitDownResult, commandId, PokerAofTold.Sat, stop);
    }

    /// <summary><c>player-standup</c> ⇒ <c>psu</c>: the sitting ends, its stack back to the wallet; the socket stays, looking.</summary>
    private async Task StandUpAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch
            || await _services.Database.BoundedAsync(token => _services.Store.ReadSittingAsync(PlayerId, token), stop) is not { } sitting)
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        var answer = await _services.Database.BoundedAsync(token => _services.Store.EndSittingAsync(sitting.Id, PokerLeft.StoodUp, token), stop);
        if (!answer.IsDone)
        {
            Refuse(commandId, Code(answer.Refusal!.Value));
            return;
        }

        await AnswerAsync(watch, PokerAofWire.StandUpResult, commandId, PokerAofTold.Stood, stop);
    }

    /// <summary><c>player-allin</c> / <c>player-fold</c> ⇒ <c>pai</c> / <c>pf</c>: the seat's move, on its turn (<c>0047</c> otherwise).</summary>
    private async Task ActAsync(AofMove move, string? commandId, string answerName, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, PokerAofWire.Errors.WrongTurn);
            return;
        }

        var answer = await _services.Database.BoundedAsync(token => _services.Store.ActAsync(watch.TableId, PlayerId, commandId, move, token), stop);
        if (!answer.IsDone)
        {
            Refuse(commandId, PokerAofWire.Errors.WrongTurn);
            return;
        }

        await AnswerAsync(watch, answerName, commandId, PokerAofTold.Moved, stop);
    }

    /// <summary><c>player-cash-out {amount}</c> ⇒ <c>co</c>: from the stack to the wallet, at most the stack less 8 big blinds (3001), not in a hand (3002).</summary>
    private async Task CashOutAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null || Number(data, "amount") is not { } amount)
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        var answer = await _services.Database.BoundedAsync(token => _services.Store.CashOutAsync(PlayerId, commandId, amount, token), stop);
        if (!answer.IsDone)
        {
            Refuse(commandId, Code(answer.Refusal!.Value));
            return;
        }

        await AnswerAsync(watch, PokerAofWire.CashOutResult, commandId, PokerAofTold.CashedOut, stop);
    }

    private async Task SeatCommandAsync(string? commandId, string answerName, PokerAofTold told, Func<CancellationToken, Task<PokerAnswer>> command, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, PokerAofWire.Errors.Unexpected);
            return;
        }

        var answer = await _services.Database.BoundedAsync(command, stop);
        if (!answer.IsDone)
        {
            Refuse(commandId, Code(answer.Refusal!.Value));
            return;
        }

        await AnswerAsync(watch, answerName, commandId, told, stop);
    }

    /// <summary>
    /// <c>get-player-info {viewPlayerId}</c> ⇒ <c>pi</c> {nn, sdr, tg, th, wr, ca, av, eId} (GameWriter7985.ts:1141-1169): the player's name,
    /// avatar and wallet, and what it played at these tables.
    /// </summary>
    private async Task PlayerInfoAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var viewed = Number(data, "viewPlayerId") ?? PlayerId;
        var stats = await _services.Database.BoundedAsync(token => _services.Store.ReadPlayerStatsAsync(viewed, token), stop);
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([viewed], token), stop);
        _socket.SendPrivate(PokerAofWire.PlayerInfoResult, new JsonObject
        {
            ["nn"] = PokerAofView.Clean(stats.Name ?? PokerAofView.Eid(viewed)),
            ["sdr"] = Percent(stats.Showdowns, stats.Hands),
            ["tg"] = stats.Sittings,
            ["th"] = stats.Hands,
            ["wr"] = Percent(stats.Won, stats.Hands),
            ["ca"] = balances.Where(b => b.PlayerId == viewed).Select(b => b.Gold).FirstOrDefault(),
            ["av"] = PokerAofView.Avatar(viewed),
            ["eId"] = PokerAofView.Eid(viewed),
            ["cId"] = commandId ?? string.Empty,
            ["commandId"] = commandId ?? string.Empty,
        }, PokerAofWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Chat
    // ---------------------------------------------------------------------------------------------------------------------

    private Task ReadChatAsync()
    {
        if (CurrentWatch() is { } watch)
        {
            _socket.SendPrivate(Cc30Wire.ChatHistory, new JsonObject { ["listMessageChat"] = _services.Narrator.ChatHistory(watch.TableId) }, PokerAofWire.ServiceId);
        }

        return Task.CompletedTask;
    }

    /// <summary><c>chat-message</c> to the table: a seated player's line, under its own id, at most <see cref="ChatMaxLength"/> characters, one every <see cref="ChatEvery"/>.</summary>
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

    /// <summary>After a command committed: the table read again, and the frames since the socket's last, the one about the command named as its answer.</summary>
    private async Task AnswerAsync(PokerAofWatch watch, string answerName, string? commandId, PokerAofTold told, CancellationToken stop)
    {
        _services.Narrator.Wake();
        if (await _services.Database.BoundedAsync(token => _services.Store.ReadTableSnapshotAsync(watch.TableId, token), stop) is { } read)
        {
            watch.Tell(read, (answerName, commandId, told));
        }
    }

    /// <summary><c>ep</c>: the client reads the last element, by <c>code</c> or <c>c</c> depending on the path (GS:360-365; Director7985.ts:138).</summary>
    public static JsonArray ErrorFrame(string code, string? commandId) =>
    [
        new JsonObject { ["code"] = code, ["c"] = code, ["commandId"] = commandId ?? string.Empty, ["cId"] = commandId ?? string.Empty },
    ];

    private void Refuse(string? commandId, string code) =>
        _socket.SendPrivate(Cc30Wire.Error, ErrorFrame(code, commandId), PokerAofWire.ServiceId);

    private static string Code(PokerRefusal refusal) => refusal switch
    {
        PokerRefusal.NotEnoughMoney => PokerAofWire.Errors.NotEnoughToJoin,
        PokerRefusal.SwitchClosed => PokerAofWire.Errors.TableDisabled,
        PokerRefusal.NotYourTurn => PokerAofWire.Errors.WrongTurn,
        PokerRefusal.InHand => PokerAofWire.Errors.NotTheTimeToCashOut,
        PokerRefusal.TooMuch => PokerAofWire.Errors.NotEnoughToCashOut,
        _ => PokerAofWire.Errors.Unexpected,
    };

    private JsonObject Extend(long wallet) => new()
    {
        ["mdu"] = new JsonObject
        {
            ["av"] = PokerAofView.Avatar(PlayerId),
            ["dn"] = _socket.DisplayName,
            ["env"] = 1,
            ["eui"] = _socket.UserId,
            ["mn"] = wallet,
        },
        ["cma"] = 0,
    };

    // The table where the player sits, read whole.
    private async Task<PokerTableRead?> SittingTableAsync(CancellationToken stop) =>
        await _services.Database.BoundedAsync(token => _services.Store.ReadSittingAsync(PlayerId, token), stop) is { } sitting
            ? await _services.Database.BoundedAsync(token => _services.Store.ReadTableSnapshotAsync(sitting.TableId, token), stop)
            : null;

    // The table this socket looks at without a place, read whole.
    private async Task<PokerTableRead?> WatchedTableAsync(CancellationToken stop) =>
        CurrentWatch() is { } watch ? await _services.Database.BoundedAsync(token => _services.Store.ReadTableSnapshotAsync(watch.TableId, token), stop) : null;

    private PokerAofWatch WatchAt(PokerTableRead read)
    {
        lock (_lock)
        {
            if (_watch is { } kept && kept.TableId == read.Table.Id)
            {
                return kept;
            }
        }

        Unwatch();
        var watch = new PokerAofWatch(_socket, read.Table.Id, new PokerAofViewer(PlayerId, _socket.UserId));
        lock (_lock)
        {
            _watch = watch;
        }

        _services.Narrator.Watch(watch);
        return watch;
    }

    private void Unwatch()
    {
        PokerAofWatch? watch;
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

    private PokerAofWatch? CurrentWatch()
    {
        lock (_lock)
        {
            return _watch;
        }
    }

    private async Task<long> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        return _socket.Own(balances)?.Gold ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    private static int Percent(long part, long whole) => whole == 0 ? 0 : (int)Math.Round(100.0 * part / whole, MidpointRounding.AwayFromZero);

    /// <summary>A request's whole number — written as a number, or as its digits — or null.</summary>
    private static long? Number(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<long>(out var whole) => whole,
        JsonValue value when value.TryGetValue<double>(out var real) && real == Math.Floor(real) && Math.Abs(real) < 9e15 => (long)real,
        JsonValue value when value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static string? Text(JsonObject data, string key) => Cc30Session.Text(data, key);

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Poker AOF request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
